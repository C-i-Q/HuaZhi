using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HuaZhi
{
    sealed class Drag
    {
        readonly Rectangle desktop;
        Point start;
        public bool Active { get; private set; }
        public Drag(Rectangle bounds) { desktop = bounds; }
        public void Begin(Point p) { Active = true; start = p; }
        public Rectangle Preview(Point p) { return Active ? RegionMath.Selection(start, p, desktop) : Rectangle.Empty; }
        public void Cancel() { Active = false; }
        public Rectangle End(Point p) { Rectangle result = Preview(p); Cancel(); return result; }
    }

    sealed class Selection : Form
    {
        readonly Bitmap frame;
        readonly Rectangle desktop;
        readonly Drag drag;
        readonly float scale;
        readonly AimCursor aim;
        readonly BufferedGraphicsContext paintBuffer = new BufferedGraphicsContext();
        const int TileWidth = 1024, TileHeight = 512;
        BufferedGraphics firstFrame;
        Rectangle box;
        bool ready, complete;

        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr hwnd, IntPtr dc);
        [DllImport("gdi32.dll", SetLastError = true)] static extern bool BitBlt(IntPtr dst, int dx, int dy, int w, int h, IntPtr src, int sx, int sy, uint rop);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("dwmapi.dll")] static extern int DwmFlush();
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
        [DllImport("user32.dll")] static extern int GetSystemMetrics(int index);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromPoint(Point p, uint flags);
        [DllImport("shcore.dll")] static extern int GetDpiForMonitor(IntPtr monitor, int type, out uint x, out uint y);

        public static bool Allowed(Rectangle area)
        {
            return area.Width > 0 && area.Height > 0 && area.Width < 32768 && area.Height < 32768 &&
                (long)area.Width * area.Height <= 40000000;
        }

        public static Bitmap Pick(out Rectangle area)
        {
            area = Rectangle.Empty;
            var desktop = new Rectangle(GetSystemMetrics(76), GetSystemMetrics(77), GetSystemMetrics(78), GetSystemMetrics(79));
            if (!Allowed(desktop)) throw new InvalidOperationException("桌面尺寸超出内存限制，请减少显示器或调整分辨率。");
            DwmFlush();
            using (var snapshot = new Bitmap(desktop.Width, desktop.Height, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(snapshot))
                {
                    IntPtr src = GetDC(IntPtr.Zero);
                    if (src == IntPtr.Zero) throw new Win32Exception();
                    try
                    {
                        IntPtr dst = g.GetHdc();
                        try
                        {
                            if (!BitBlt(dst, 0, 0, desktop.Width, desktop.Height, src, desktop.X, desktop.Y, 0x40CC0020))
                                throw new Win32Exception(Marshal.GetLastWin32Error());
                        }
                        finally { g.ReleaseHdc(dst); }
                    }
                    finally { ReleaseDC(IntPtr.Zero, src); }
                }
                // Keep the snapshot local to this scope. The overlay is created after the single read.
                using (var form = new Selection(snapshot, desktop))
                {
                    if (form.ShowDialog() != DialogResult.OK) return null;
                    area = form.box;
                    if (area.IsEmpty) return null;
                    return RegionMath.Crop(snapshot, desktop, area);
                }
            }
        }

        internal Selection(Bitmap snapshot, Rectangle bounds)
        {
            frame = snapshot;
            desktop = bounds;
            drag = new Drag(desktop);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            TopMost = true;
            KeyPreview = true;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.Opaque, true);
            Bounds = desktop;
            Point pointer = Cursor.Position;
            uint dpi, dpiY;
            scale = GetDpiForMonitor(MonitorFromPoint(pointer, 2), 0, out dpi, out dpiY) == 0 ? dpi / 96f : 1f;
            aim = new AimCursor(scale);
            Cursor = aim.Pointer;
            paintBuffer.MaximumBuffer = new Size(TileWidth, TileHeight);
        }

        protected override void OnLoad(EventArgs e)
        {
            // Position and compose while hidden. Do not expose a partially tinted desktop.
            const int DWMWA_TRANSITIONS_FORCEDISABLED = 3;
            int disable = 1;
            DwmSetWindowAttribute(Handle, DWMWA_TRANSITIONS_FORCEDISABLED, ref disable, sizeof(int));
            SetWindowPos(Handle, new IntPtr(-1), desktop.X, desktop.Y, desktop.Width, desktop.Height, 0x0010); // SWP_NOACTIVATE
            using (var target = CreateGraphics()) firstFrame = ComposeBackdrop(target, new Rectangle(Point.Empty, frame.Size));
            base.OnLoad(e);
        }

        BufferedGraphics ComposeBackdrop(Graphics target, Rectangle bounds)
        {
            // Buffers larger than MaximumBuffer use a temporary context, freed after presentation.
            var buffer = paintBuffer.Allocate(target, bounds);
            try
            {
                OverlayArt.Draw(buffer.Graphics, frame, bounds, Rectangle.Empty, scale);
                return buffer;
            }
            catch { buffer.Dispose(); throw; }
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (complete) return;
            Activate();
            if (RectangleToScreen(ClientRectangle) != desktop || !ContainsFocus)
            {
                Finish(Rectangle.Empty);
                return;
            }
            Update();
            ready = true;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Rectangle clip = Rectangle.Intersect(e.ClipRectangle, ClientRectangle);
            if (clip.Width <= 0 || clip.Height <= 0) return;
            // A single blit for initial display and any full idle repaint. Never show the
            // desktop one row of tiles at a time. Mouse drags still use the small buffer.
            if (firstFrame != null || (box.IsEmpty && clip == ClientRectangle))
            {
                using (var layer = firstFrame ?? ComposeBackdrop(e.Graphics, clip))
                {
                    firstFrame = null;
                    layer.Render(e.Graphics);
                }
                return;
            }
            Rectangle local = box;
            if (!local.IsEmpty) local.Offset(-desktop.Left, -desktop.Top);
            // While dragging, limit the reusable scratch surface to 2 MiB.
            for (int y = clip.Top; y < clip.Bottom; y += TileHeight)
            for (int x = clip.Left; x < clip.Right; x += TileWidth)
            {
                var tile = new Rectangle(x, y, Math.Min(TileWidth, clip.Right - x), Math.Min(TileHeight, clip.Bottom - y));
                if (!e.Graphics.IsVisible(tile)) continue;
                using (var layer = paintBuffer.Allocate(e.Graphics, tile))
                {
                    OverlayArt.Draw(layer.Graphics, frame, tile, local, scale);
                    layer.Render(e.Graphics);
                }
            }
        }

        // PMv2 keeps this borderless client's pixels aligned with the frozen desktop. Use the
        // event position; the physical pointer can be somewhere else by the time we handle it.
        Point EventPoint(MouseEventArgs e) { return new Point(desktop.Left + e.X, desktop.Top + e.Y); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (!ready || complete) return;
            if (e.Button == MouseButtons.Right) { Finish(Rectangle.Empty); return; }
            if (e.Button != MouseButtons.Left) return;
            drag.Begin(EventPoint(e));
            Capture = true;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!drag.Active || complete) return;
            Rectangle next = drag.Preview(EventPoint(e));
            if (next == box) return;
            using (var dirty = OverlayArt.Changed(box, next, scale))
            {
                dirty.Translate(-desktop.Left, -desktop.Top);
                box = next;
                Invalidate(dirty, false);
            }
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!drag.Active || complete || e.Button != MouseButtons.Left) return;
            Finish(drag.End(EventPoint(e)));
        }

        protected override void OnMouseCaptureChanged(EventArgs e)
        {
            base.OnMouseCaptureChanged(e);
            if (!Capture && drag.Active && !complete) Finish(Rectangle.Empty);
        }

        void Finish(Rectangle chosen)
        {
            if (complete) return;
            complete = true;
            drag.Cancel();
            box = chosen;
            Capture = false;
            DialogResult = box.IsEmpty ? DialogResult.Cancel : DialogResult.OK;
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if ((keyData & Keys.KeyCode) == Keys.Escape) { Finish(Rectangle.Empty); return true; }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            if (ready) Finish(Rectangle.Empty);
            base.OnDeactivate(e);
        }

        protected override void WndProc(ref Message m)
        {
            if (ready && (m.Msg == 0x007E || m.Msg == 0x02E0 || m.Msg == 0x001F)) Finish(Rectangle.Empty);
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !IsDisposed)
            {
                Cursor = Cursors.Default;
                if (aim != null) aim.Dispose();
                if (firstFrame != null) firstFrame.Dispose();
                paintBuffer.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
