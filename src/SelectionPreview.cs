using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Interop;

namespace HuaZhi
{
    // One passive window per selection. Its bitmap is independent of the encoder's copy.
    sealed class SelectionPreview : Form
    {
        readonly Bitmap display;
        readonly int inset;
        readonly Rectangle initial;
        IntPtr companion;
        internal delegate Size FitCompanion(Rectangle work, Size actual, double previousScale, double scale, out Action<bool> finish);
        FitCompanion fitPanel;
        const uint KeepOrder = 0x0214; // NOZORDER | NOACTIVATE | NOOWNERZORDER
        const uint NoSize = 0x0001, MoveOnly = KeepOrder | NoSize;
        Rectangle fittedWork;
        Point grab;
        bool dragging, positioning;
        Rectangle grabbedImage, grabbedPanel;
        HwndSource panelSource;
        Rectangle panelOrigin, imageOrigin, lastPanel;
        double panelScale;
        Rectangle[] dragDisplays;
        bool sizing, moving;

        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect { public int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out NativeRect rect);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] static extern IntPtr BeginDeferWindowPos(int count);
        [DllImport("user32.dll")] static extern IntPtr DeferWindowPos(IntPtr batch, IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern bool EndDeferWindowPos(IntPtr batch);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        public Rectangle ImageArea { get { return Rectangle.Inflate(Bounds, -inset, -inset); } }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000 | 0x00000080; // WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW
                return cp;
            }
        }

        public SelectionPreview(Bitmap cut, Rectangle area)
        {
            if (cut.Size != area.Size) throw new ArgumentException("预览只接受已裁剪的选区。");
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Cursor = Cursors.SizeAll;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
            uint dpi, dpiY;
            var center = new Point(area.Left + area.Width / 2, area.Top + area.Height / 2);
            float scale = GetDpiForMonitor(MonitorFromPoint(center, 2), 0, out dpi, out dpiY) == 0 ? dpi / 96f : 1f;
            inset = Math.Max(3, (int)Math.Ceiling(2.6 * scale));
            initial = Rectangle.Inflate(area, inset, inset);
            Bounds = initial;
            using (var outline = Outline(initial.Size, inset)) Region = new Region(outline);
            display = new Bitmap(initial.Width, initial.Height, PixelFormat.Format32bppRgb);
            try
            {
                using (var g = Graphics.FromImage(display)) DrawImage(g, cut, inset);
            }
            catch { display.Dispose(); throw; }
        }

        static GraphicsPath Outline(Size size, int margin)
        {
            float d = Math.Min(7 * margin, Math.Min(size.Width, size.Height) * 0.7f);
            var p = new GraphicsPath();
            p.AddArc(0, 0, d, d, 180, 90);
            p.AddArc(size.Width - d, 0, d, d, 270, 90);
            p.AddArc(size.Width - d, size.Height - d, d, d, 0, 90);
            p.AddArc(0, size.Height - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        internal static void DrawImage(Graphics g, Bitmap cut, int margin)
        {
            var size = new Size(cut.Width + margin * 2, cut.Height + margin * 2);
            var state = g.Save();
            using (var outline = Outline(size, margin))
            using (var edge = new Pen(Color.FromArgb(40, 191, 157), 1.35f * margin))
            using (var outer = new Pen(Color.FromArgb(13, 104, 91), 1.5f))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.FillPath(Brushes.White, outline);
                g.SetClip(outline, CombineMode.Intersect);
                g.DrawImageUnscaled(cut, margin, margin);
                g.DrawPath(edge, outline);
                g.DrawPath(outer, outline);
            }
            g.Restore(state);
        }

        protected override void OnLoad(EventArgs e)
        {
            SetWindowPos(Handle,IntPtr.Zero,initial.X,initial.Y,initial.Width,initial.Height,0x0014);
            base.OnLoad(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            if (display != null) e.Graphics.DrawImageUnscaled(display, 0, 0);
        }

        public void Attach(IntPtr panel, FitCompanion fit = null)
        {
            if (panelSource!=null && !panelSource.IsDisposed) panelSource.RemoveHook(PanelMessage);
            panelOrigin = Rectangle.Empty;
            dragDisplays = null;
            moving = sizing = false;
            if (dragging) { dragging=false; Capture=false; }
            companion = panel;
            fitPanel = fit;
            fittedWork = panel == IntPtr.Zero ? Rectangle.Empty : Screen.FromHandle(panel).WorkingArea;
            panelSource = panel == IntPtr.Zero ? null : HwndSource.FromHwnd(panel);
            if (panelSource!=null) panelSource.AddHook(PanelMessage);
        }

        Rectangle PanelBounds()
        {
            NativeRect r;
            return companion!=IntPtr.Zero && GetWindowRect(companion,out r) ?
                Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom) : Rectangle.Empty;
        }

        // DragMove runs a native move/size loop. Follow the actual physical position, never the
        // WPF logical coordinates, and keep the two starting rectangles for the entire gesture.
        IntPtr PanelMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (hwnd!=companion || IsDisposed) return IntPtr.Zero;
            switch (msg)
            {
                case 0x0112: // WM_SYSCOMMAND
                    long command = wParam.ToInt64() & 0xfff0;
                    sizing = command==0xf000; // SC_SIZE, even at a minimum-size limit
                    moving = command==0xf010; // SC_MOVE
                    break;
                case 0x0231: // WM_ENTERSIZEMOVE
                    panelOrigin = lastPanel = PanelBounds();
                    panelScale=GetDpiForWindow(hwnd)/96.0;
                    imageOrigin = Bounds;
                    dragDisplays = Array.ConvertAll(Screen.AllScreens,screen=>screen.WorkingArea);
                    break;
                case 0x0214: sizing=true; moving=false; break; // WM_SIZING
                case 0x0216: sizing=false; moving=true; break; // WM_MOVING
                case 0x0047: // WM_WINDOWPOSCHANGED; also emitted for programmatic moves
                    if (!panelOrigin.IsEmpty && !sizing && !positioning) FollowPanel();
                    break;
                case 0x001f: // WM_CANCELMODE
                case 0x0232: // WM_EXITSIZEMOVE
                    if (msg==0x0232 && moving && !sizing && !panelOrigin.IsEmpty) FitOnRelease();
                    panelOrigin = Rectangle.Empty;
                    dragDisplays = null;
                    moving = sizing = false;
                    break;
            }
            return IntPtr.Zero;
        }

        void FollowPanel()
        {
            var next = PanelBounds();
            if (next.IsEmpty || next==lastPanel || (!moving && next.Size!=lastPanel.Size)) return;
            var work = Screen.FromRectangle(next).WorkingArea;
            var target = RegionMath.FollowImage(panelOrigin,next,imageOrigin,work,dragDisplays);
            positioning = true;
            try
            {
                if (target.Location!=Location && !SetWindowPos(Handle,IntPtr.Zero,target.X,target.Y,0,0,MoveOnly)) return;
                lastPanel = next;
                // Leave the panel under native control until the move loop exits.
                if (work!=fittedWork) fittedWork=Rectangle.Empty;
            }
            finally { positioning=false; }
        }

        void FitOnRelease()
        {
            if (positioning || fitPanel==null) return;
            var panel=PanelBounds();
            if (panel.IsEmpty) return;
            var work=Screen.FromRectangle(panel).WorkingArea;
            if (work==fittedWork && panel.Width<=work.Width && panel.Height<=work.Height) return;
            positioning=true;
            Action<bool> finish=null;
            bool applied=false;
            try
            {
                var size=fitPanel(work,panelOrigin.Size,panelScale,GetDpiForWindow(companion)/96.0,out finish);
                var target=new Rectangle(panel.Location,size);
                if (!RegionMath.VisibleAcross(target,dragDisplays))
                {
                    target.X=Math.Max(work.Left,Math.Min(target.X,work.Right-size.Width));
                    target.Y=Math.Max(work.Top,Math.Min(target.Y,work.Bottom-size.Height));
                }
                applied=target==panel || SetWindowPos(companion,IntPtr.Zero,target.X,target.Y,size.Width,size.Height,KeepOrder);
                if (applied) fittedWork=work;
            }
            finally
            {
                if (finish!=null) finish(applied);
                positioning=false;
            }
            if (applied) FollowPanel();
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            grab = e.Location;
            grabbedImage=Bounds;
            grabbedPanel=PanelBounds();
            dragging = true;
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging || !Capture) return;
            var next = Bounds;
            next.Offset(e.X - grab.X, e.Y - grab.Y);
            if (next == Bounds) return;
            var work = Screen.FromPoint(PointToScreen(e.Location)).WorkingArea;
            int grip = Math.Min(32, Math.Min(next.Width, next.Height));
            next.X = Math.Max(work.Left + grip - next.Width, Math.Min(next.X, work.Right - grip));
            next.Y = Math.Max(work.Top + grip - next.Height, Math.Min(next.Y, work.Bottom - grip));
            MoveTogether(next, work);
        }

        internal void MoveTogether(Rectangle next, Rectangle work, Func<Rectangle,Rectangle,uint,bool> position = null)
        {
            var panel = PanelBounds();
            if (panel.IsEmpty || positioning) return;
            Size actual = panel.Size;
            Action<bool> finish = null;
            if (fitPanel != null && (fittedWork != work || actual.Width>work.Width || actual.Height>work.Height))
            {
                var center = new Point(work.Left + work.Width / 2,work.Top + work.Height / 2);
                uint dpi, dpiY;
                double scale = GetDpiForMonitor(MonitorFromPoint(center,2),0,out dpi,out dpiY)==0 ? dpi / 96.0 : 1.0;
                panel.Size = fitPanel(work,actual,GetDpiForWindow(companion)/96.0,scale,out finish);
            }
            // The opposite side may fit better near an edge. That temporary placement
            // must not replace the offset the user started this gesture with.
            bool anchored=dragging && !grabbedPanel.IsEmpty;
            if (anchored) panel.Location=grabbedPanel.Location;
            var linked = RegionMath.Follow(anchored ? grabbedImage : Bounds, next, panel, work);
            // Submit both moves in a single update. Leave keyboard focus and Z order intact.
            uint panelFlags = linked.Size == actual ? MoveOnly : KeepOrder;
            bool moved = false;
            positioning = true;
            try
            {
                moved = position == null ? ApplyMove(next,linked,panelFlags) : position(next,linked,panelFlags);
                if (moved) fittedWork = work;
            }
            finally
            {
                positioning = false;
                if (finish != null) finish(moved);
            }
        }

        bool ApplyMove(Rectangle next, Rectangle linked, uint panelFlags)
        {
            IntPtr batch = BeginDeferWindowPos(2);
            if (batch != IntPtr.Zero) batch = DeferWindowPos(batch, Handle, IntPtr.Zero, next.X, next.Y, 0, 0, MoveOnly);
            if (batch != IntPtr.Zero) batch = DeferWindowPos(batch, companion, IntPtr.Zero, linked.X, linked.Y, linked.Width, linked.Height, panelFlags);
            if (batch != IntPtr.Zero && EndDeferWindowPos(batch)) return true;
            var previous = Bounds;
            if (!SetWindowPos(Handle, IntPtr.Zero, next.X, next.Y, 0, 0, MoveOnly)) return false;
            if (SetWindowPos(companion, IntPtr.Zero, linked.X, linked.Y, linked.Width, linked.Height, panelFlags)) return true;
            SetWindowPos(Handle,IntPtr.Zero,previous.X,previous.Y,0,0,MoveOnly);
            return false;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) { dragging = false; Capture = false; }
            base.OnMouseUp(e);
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            if (!Capture) dragging = false;
            base.OnMouseCaptureChanged(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x0021) { m.Result = (IntPtr)3; return; } // MA_NOACTIVATE
            if (m.Msg == 0x02E0) { m.Result = IntPtr.Zero; return; } // keep the crop at 1:1 physical pixels
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                Attach(IntPtr.Zero);
                if (display != null) display.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
