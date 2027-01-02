using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Threading;

namespace HuaZhi
{
    static partial class Checks
    {
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll",EntryPoint="SendMessageW")] static extern IntPtr NotifyRect(IntPtr hwnd, int message, IntPtr side, ref Bounds rect);

        // Exercise the HWND hook and actual placements, without moving the physical pointer
        // or starting a system modal loop that would require a person's input to exit.
        static void PanelStep(IntPtr hwnd, Rectangle next, bool resizing=false)
        {
            var rect = new Bounds { Left=next.Left, Top=next.Top, Right=next.Right, Bottom=next.Bottom };
            NotifyRect(hwnd,resizing ? 0x0214 : 0x0216,resizing ? (IntPtr)1 : IntPtr.Zero,ref rect); // WM_SIZING or WM_MOVING
            Equal(true,SetWindowPos(hwnd,IntPtr.Zero,next.X,next.Y,next.Width,next.Height,resizing ? 0x0014u : 0x0015u));
        }

        static Rectangle Translate(Rectangle rect, int dx, int dy)
        {
            rect.Offset(dx,dy);
            return rect;
        }

        static void CheckPanelDrag(PanelWindow panel, Rectangle work)
        {
            var w=panel.View;
            var hwnd=new WindowInteropHelper(w).Handle;
            var start=WindowBounds(w);
            var photo=panel.Preview.Bounds;
            var focus=System.Windows.Input.Keyboard.FocusedElement;
            bool pinned=w.Topmost;

            // Initial/programmatic moves and a border resize must not drag the crop.
            Equal(true,SetWindowPos(hwnd,IntPtr.Zero,start.X+12,start.Y+6,0,0,0x0015));
            Equal(photo,panel.Preview.Bounds);
            Equal(true,SetWindowPos(hwnd,IntPtr.Zero,start.X,start.Y,0,0,0x0015));
            if (panel is AnswerWindow)
            {
                SendMessage(hwnd,0x0231,IntPtr.Zero,IntPtr.Zero); // WM_ENTERSIZEMOVE
                PanelStep(hwnd,new Rectangle(start.X-15,start.Y,start.Width+15,start.Height+12),true);
                Equal(photo,panel.Preview.Bounds);
                SendMessage(hwnd,0x0232,IntPtr.Zero,IntPtr.Zero); // WM_EXITSIZEMOVE
                Equal(true,SetWindowPos(hwnd,IntPtr.Zero,start.X,start.Y,start.Width,start.Height,0x0014));
            }

            SendMessage(hwnd,0x0231,IntPtr.Zero,IntPtr.Zero);
            try
            {
                foreach (var delta in new[]{new Point(18,12),new Point(28,24),new Point(-9,6)})
                {
                    PanelStep(hwnd,Translate(start,delta.X,delta.Y));
                    Equal(Translate(start,delta.X,delta.Y),WindowBounds(w));
                    Equal(Translate(photo,delta.X,delta.Y),panel.Preview.Bounds);
                }
                // Put the panel at the left edge, then reverse the same drag. A temporary
                // avoidance placement must not become the new offset for the rest of the drag.
                var edge=new Rectangle(work.Left+3,start.Y,start.Width,start.Height);
                PanelStep(hwnd,edge);
                Equal(false,edge.IntersectsWith(panel.Preview.Bounds));
                Equal(photo.Size,panel.Preview.Size);
                Equal(true,Screen.FromRectangle(panel.Preview.Bounds).WorkingArea.IntersectsWith(panel.Preview.Bounds));
                PanelStep(hwnd,start);
                Equal(photo,panel.Preview.Bounds);
            }
            finally { SendMessage(hwnd,0x0232,IntPtr.Zero,IntPtr.Zero); }
            Equal(start,WindowBounds(w));
            Equal(focus,System.Windows.Input.Keyboard.FocusedElement);
            Equal(pinned,panel.Preview.TopMost);
            Equal(pinned,w.Topmost);
            Console.WriteLine("Bidirectional drag: {0} offset, edge, resize and focus verified.",panel.GetType().Name);
        }

        static void CheckPictureRoundTrip(PanelWindow panel, Rectangle work)
        {
            var image=panel.Preview;
            var origin=image.Bounds;
            var w=panel.View;
            var start=WindowBounds(w);
            if (work.Width<2*start.Width+image.Width+120) return;
            // Both sides must fit at the starting position. Otherwise a second avoidance
            // would accidentally restore the correct side even without a drag origin.
            var middle=Translate(origin,work.Left+(work.Width-origin.Width)/2-origin.X,0);
            image.MoveTogether(middle,work);
            var centered=WindowBounds(w);
            Equal(true,centered.Left>=middle.Right);
            var focus=System.Windows.Input.Keyboard.FocusedElement;
            int dx=work.Right-middle.Right-12;
            SendMessage(image.Handle,0x201,(IntPtr)1,(IntPtr)(20*65536+30));
            try
            {
                SendMessage(image.Handle,0x200,(IntPtr)1,(IntPtr)(20*65536+30+dx));
                Equal(true,WindowBounds(w).Right<=image.Left);
                SendMessage(image.Handle,0x200,(IntPtr)1,(IntPtr)((20<<16)|((30-dx)&0xffff)));
                Equal(middle,image.Bounds);
                Console.WriteLine("Image round trip: panel {0} -> {1}",centered,WindowBounds(w));
                Equal(centered,WindowBounds(w));
                Equal(focus,System.Windows.Input.Keyboard.FocusedElement);
            }
            finally { SendMessage(image.Handle,0x202,IntPtr.Zero,(IntPtr)(20*65536+30)); }
            image.MoveTogether(origin,work);
            Equal(start,WindowBounds(w));
            Console.WriteLine("Image drag: {0} returned to its original side in one gesture.",panel.GetType().Name);
        }

        // Additional native check when two work areas are available. No display settings are changed.
        static void CheckAcrossDisplays(PanelWindow panel, Rectangle home)
        {
            var w=panel.View;
            var start=WindowBounds(w);
            var photo=panel.Preview.Bounds;
            var hwnd=new WindowInteropHelper(w).Handle;
            foreach (var screen in Screen.AllScreens)
            {
                var work=screen.WorkingArea;
                if (work==home || work.Width<start.Width+photo.Width+160 || work.Height<start.Height+120) continue;
                SendMessage(hwnd,0x0231,IntPtr.Zero,IntPtr.Zero);
                try
                {
                    if (work.Left==home.Right && Math.Min(work.Bottom,home.Bottom)-Math.Max(work.Top,home.Top)>250)
                    {
                        // The image is still completely readable across the join, even when
                        // the native window has already switched to the second monitor's DPI.
                        var seam=new Rectangle(work.Left+photo.Width/2,Math.Max(work.Top,home.Top)+90,start.Width,start.Height);
                        PanelStep(hwnd,seam);
                        w.Dispatcher.Invoke(delegate {},DispatcherPriority.ApplicationIdle);
                        var placed=WindowBounds(w);
                        var expected=Translate(photo,placed.Left-start.Left,placed.Top-start.Top);
                        if (home.IntersectsWith(expected) && work.IntersectsWith(expected))
                            Equal(expected,panel.Preview.Bounds);
                    }
                    var destination=new Rectangle(work.Left+photo.Width+80,work.Top+60,start.Width,start.Height);
                    PanelStep(hwnd,destination);
                    w.Dispatcher.Invoke(delegate {},DispatcherPriority.ApplicationIdle);
                    var there=WindowBounds(w);
                    Equal(true,work.IntersectsWith(there));
                    Equal(true,work.Contains(panel.Preview.Bounds));
                    Equal(false,there.IntersectsWith(panel.Preview.Bounds));
                    Equal(photo.Size,panel.Preview.Size);
                    var preview=panel.Preview.Bounds;
                    PanelStep(hwnd,Translate(there,12,9));
                    Equal(Translate(preview,12,9),panel.Preview.Bounds);
                    Console.WriteLine("Cross-display: {0}, {1} -> {2}, crop {3}.",panel.GetType().Name,start.Size,there.Size,photo.Size);
                    PanelStep(hwnd,start);
                    w.Dispatcher.Invoke(delegate {},DispatcherPriority.ApplicationIdle);
                    Equal(photo,panel.Preview.Bounds);
                }
                finally { SendMessage(hwnd,0x0232,IntPtr.Zero,IntPtr.Zero); }
                break;
            }
        }

        static void linkedPanel()
        {
            var work = Screen.PrimaryScreen.WorkingArea;
            var area = new Rectangle(work.Left + 70,work.Top + 50,60,40);
            var http = new EndpointStub();
            using (var chat = new Chat(http))
            using (var cut = new Bitmap(60, 40))
            {
                using (var ink=Graphics.FromImage(cut)) ink.Clear(Color.Teal);
                string original=RegionMath.Encode(cut);
                var answer = new AnswerWindow(Config(), chat, () => {});
                var prompt = new QuestionWindow(cut, (image, text, retained, web) => {
                    answer.ShowNear(retained.Bounds, retained);
                    answer.Begin(image, text);
                });
                try
                {
                    prompt.ShowSelection(area);
                    foreach (var panel in new PanelWindow[] { prompt, answer })
                    {
                        if (panel == answer)
                        {
                            Click(prompt.View,"Submit");
                            WaitForAnswer(answer.View);
                        }
                        var input = Field<System.Windows.Controls.TextBox>(panel.View,panel == prompt ? "Input" : "Question");
                        PumpUntil(()=>input.IsKeyboardFocused);
                        CheckPanelDrag(panel,work);
                        CheckPictureRoundTrip(panel,work);
                        CheckAcrossDisplays(panel,work);
                        Equal(panel == prompt ? 0 : 1,http.Calls);
                        if (panel==answer) Equal(true,http.Request.Contains(original));
                        var before = WindowBounds(panel.View);
                        double minWidth=panel.View.MinWidth, minHeight=panel.View.MinHeight;
                        var narrow = new Rectangle(work.Left,work.Top,before.Width-25,work.Height);
                        var next = panel.Preview.Bounds;
                        next.Offset(8,6);
                        // Simulate the destination work area; never change real monitor settings.
                        panel.Preview.MoveTogether(next,narrow);
                        panel.View.Dispatcher.Invoke(delegate {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        var actual = WindowBounds(panel.View);
                        Console.WriteLine("Linked {0}: width {1} -> {2} inside {3}",panel.GetType().Name,before.Width,actual.Width,narrow.Width);
                        Equal(true,narrow.Contains(actual));
                        Equal(narrow.Width,actual.Width);
                        Equal(false,next.IntersectsWith(actual));
                        Equal(next,panel.Preview.Bounds);
                        Equal(area.Size,panel.Preview.ImageArea.Size);
                        Equal(true,input.IsKeyboardFocused);
                        Equal(panel == prompt ? 0 : 1,http.Calls);
                        if (panel == answer)
                        {
                            double scale=System.Windows.PresentationSource.FromVisual(panel.View).CompositionTarget.TransformToDevice.M11;
                            var tiny=new Rectangle(work.Left,work.Top,(int)(320*scale),(int)(275*scale));
                            panel.Preview.MoveTogether(next,tiny);
                            panel.View.Dispatcher.Invoke(delegate {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                            Equal(tiny,WindowBounds(panel.View));
                            Equal(next,panel.Preview.Bounds);
                            Equal(true,input.IsKeyboardFocused);
                        }
                        // The panel itself leads the return trip. It should fit on release,
                        // without needing an extra picture drag to restore the normal size.
                        var panelHandle = new WindowInteropHelper(panel.View).Handle;
                        SendMessage(panelHandle,0x0231,IntPtr.Zero,IntPtr.Zero);
                        PanelStep(panelHandle,Translate(WindowBounds(panel.View),18,12));
                        SendMessage(panelHandle,0x0232,IntPtr.Zero,IntPtr.Zero);
                        panel.View.Dispatcher.Invoke(delegate {},DispatcherPriority.ApplicationIdle);
                        Console.WriteLine("Panel release: expected {0}, actual {1}",before.Size,WindowBounds(panel.View).Size);
                        Equal(before.Size,WindowBounds(panel.View).Size);
                        Equal(minWidth,panel.View.MinWidth);
                        Equal(minHeight,panel.View.MinHeight);
                        Equal(false,WindowBounds(panel.View).IntersectsWith(panel.Preview.Bounds));
                        panel.Preview.MoveTogether(next,work);
                        panel.View.Dispatcher.Invoke(delegate {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        Equal(before.Size,WindowBounds(panel.View).Size);
                        Equal(minWidth,panel.View.MinWidth);
                        Equal(minHeight,panel.View.MinHeight);
                        Equal(true,input.IsKeyboardFocused);
                        DragPicture(panel.Preview,panel.View,8,6);
                        if (panel==answer)
                        {
                            panel.Preview.MoveTogether(next,narrow);
                            panel.View.Width=392;
                            panel.View.Dispatcher.Invoke(delegate {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                            var manual=WindowBounds(panel.View).Size;
                            Equal(true,manual.Width<narrow.Width);
                            panel.Preview.MoveTogether(next,work);
                            panel.View.Dispatcher.Invoke(delegate {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                            Equal(manual,WindowBounds(panel.View).Size);

                            // Fail both directions once, then retry. Neither failure may change the
                            // visible window or convert a temporary size limit into a user preference.
                            double failScale = System.Windows.PresentationSource.FromVisual(panel.View).CompositionTarget.TransformToDevice.M11;
                            var clipped = new Rectangle(work.Left, work.Top, (int)(320 * failScale), (int)(275 * failScale));
                            foreach (var target in new[]{clipped,work})
                            {
                                var old = WindowBounds(panel.View);
                                var min = new System.Windows.Size(panel.View.MinWidth,panel.View.MinHeight);
                                panel.Preview.MoveTogether(next,target,delegate { return false; });
                                Equal(old,WindowBounds(panel.View));
                                Equal(min.Width,panel.View.MinWidth);
                                Equal(min.Height,panel.View.MinHeight);
                                panel.Preview.MoveTogether(next,target);
                                panel.View.Dispatcher.Invoke(delegate {},System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                                Equal(target==clipped ? clipped.Size : manual,WindowBounds(panel.View).Size);
                                Equal(true,input.IsKeyboardFocused);
                            }
                        }
                    }
                }
                finally
                {
                    answer.View.Close();
                    prompt.View.Close();
                }
            }
        }

        static void TestReverseDragKeepsPhotoSizeAndVisibleEdges()
        {
            var work=new Rectangle(-1600,0,1600,900);
            var screens=new[]{work};
            var panel=new Rectangle(-700,120,560,360);
            var image=new Rectangle(-1000,120,286,140);
            Equal(new Rectangle(-1040,190,286,140),RegionMath.FollowImage(panel,Translate(panel,-40,70),image,work,screens));
            // Pin just the overflowing axis when no overlap is necessary.
            Equal(new Rectangle(-1000,0,286,140),RegionMath.FollowImage(panel,Translate(panel,0,-125),image,work,screens));
            foreach (var size in new[]{new Size(1800,120),new Size(240,1100),new Size(2000,1200)})
            {
                var huge=new Rectangle(-4200,-2600,size.Width,size.Height);
                var target=RegionMath.FollowImage(panel,Translate(panel,14,8),huge,work,screens);
                Equal(size,target.Size);
                var visible=Rectangle.Intersect(work,target);
                Equal(true,visible.Width>=32 && visible.Height>=32);
                if (size.Width<=work.Width) Equal(size.Width,visible.Width);
                if (size.Height<=work.Height) Equal(size.Height,visible.Height);
            }
            var wide=new Rectangle(-1600,120,1900,160);
            var scrolled=RegionMath.FollowImage(panel,panel,wide,work,screens);
            Equal(wide.Size,scrolled.Size);
            Equal(false,scrolled.IntersectsWith(panel));
        }

        static Rectangle DropPanel(PanelWindow panel, Rectangle work)
        {
            var w=panel.View;
            var handle=new WindowInteropHelper(w).Handle;
            var next=WindowBounds(w);
            next.Location=new Point(work.Left+150,work.Top+26);
            SendMessage(handle,0x0231,IntPtr.Zero,IntPtr.Zero);
            try { PanelStep(handle,next); }
            finally { SendMessage(handle,0x0232,IntPtr.Zero,IntPtr.Zero); }
            w.Dispatcher.Invoke(delegate {},DispatcherPriority.ApplicationIdle);
            return WindowBounds(w);
        }

        static double WindowScale(PanelWindow panel)
        {
            return System.Windows.PresentationSource.FromVisual(panel.View).CompositionTarget.TransformToDevice.M11;
        }

        static void panelDisplayFit()
        {
            var home=Screen.PrimaryScreen.WorkingArea;
            foreach (var screen in Screen.AllScreens)
            {
                var other=screen.WorkingArea;
                if (other==home || other.Width<960 || other.Height<680 || home.Width<960 || home.Height<680) continue;
                var area=new Rectangle(home.Left+40,home.Top+48,64,32);
                using (var chat=new Chat(new EndpointStub()))
                using (var image=new Bitmap(area.Width,area.Height))
                {
                    var panel=new AnswerWindow(Config(),chat,()=>{});
                    try
                    {
                        panel.ShowNear(area,new SelectionPreview(image,area));
                        var w=panel.View;
                        var picture=panel.Preview;
                        double a=WindowScale(panel);
                        var initial=WindowBounds(w);
                        // Only height was temporarily limited. The width change is manual.
                        var cramped=new Rectangle(home.Left,home.Top,home.Width,(int)(280*a));
                        picture.MoveTogether(picture.Bounds,cramped);
                        w.Width=392;
                        w.Dispatcher.Invoke(delegate {},DispatcherPriority.ApplicationIdle);
                        Equal(cramped.Height,WindowBounds(w).Height);
                        var there=DropPanel(panel,other);
                        double b=WindowScale(panel);
                        Console.WriteLine("Constrained panel release: {0}x{1} at {2:P0} -> {3} at {4:P0}.",
                            initial.Width,cramped.Height,a,there.Size,b);
                        Equal(true,Math.Abs(there.Width-392*b)<=1 && Math.Abs(there.Height-368*b)<=1);
                        Equal(true,other.Contains(there));
                        Equal(false,there.IntersectsWith(picture.Bounds));
                        Equal(area.Size,picture.ImageArea.Size);
                        var back=DropPanel(panel,home);
                        Equal(true,Math.Abs(back.Width-392*a)<=1 && back.Height==initial.Height);

                        // Make a panel that fits the taller logical desktop only. Moving by
                        // the title bar alone must keep the input reachable on the shorter one.
                        bool homeTaller=home.Height/a>other.Height/b;
                        var taller=homeTaller ? home : other;
                        var smaller=homeTaller ? other : home;
                        double smallScale=homeTaller ? b : a, largeScale=homeTaller ? a : b;
                        double height=Math.Floor(taller.Height/largeScale)-44;
                        if (height*smallScale<smaller.Height+20) return;
                        if (!homeTaller) DropPanel(panel,taller);
                        w.Height=height;
                        w.Dispatcher.Invoke(delegate {},DispatcherPriority.ApplicationIdle);
                        var manual=WindowBounds(w);
                        var limited=DropPanel(panel,smaller);
                        Console.WriteLine("Tall panel: {0} -> {1}, work height {2}.",manual.Height,limited.Height,smaller.Height);
                        Equal(true,smaller.Contains(limited));
                        Equal(smaller.Height,limited.Height);
                        Equal(false,limited.IntersectsWith(picture.Bounds));
                        var restored=DropPanel(panel,taller);
                        Equal(true,Math.Abs(manual.Height-restored.Height)<=1 && Math.Abs(manual.Width-restored.Width)<=1);
                        Equal(area.Size,picture.ImageArea.Size);
                        Equal(false,restored.IntersectsWith(picture.Bounds));
                        Console.WriteLine("Tall panel restored to {0} without a picture drag.",restored.Size);
                    }
                    finally { panel.View.Close(); }
                }
                return;
            }
        }

        static void TestReverseDragKeepsVisibleSeamButAvoidsGapBetweenDisplays()
        {
            var left=new Rectangle(-1600,-100,1600,900);
            var right=new Rectangle(0,0,1920,1000);
            var parent=new Rectangle(-600,180,460,360);
            var image=new Rectangle(-850,180,236,130);
            var next=new Rectangle(120,100,460,360);
            var screens=new[]{left,right};
            Equal(new Rectangle(-130,100,236,130),RegionMath.FollowImage(parent,next,image,right,screens));
            screens[0]=new Rectangle(-1600,200,1600,900);
            var inGap=RegionMath.FollowImage(parent,next,image,right,screens);
            Equal(true,right.Contains(inGap));
            Equal(false,next.IntersectsWith(inGap));
            Equal(image.Size,inGap.Size);
        }

        static void TestKeptSelectionOwnsOnlyItsCroppedDisplayCopy()
        {
            var bounds = new Rectangle(-175, -40, 300, 110);
            using (var image = new Bitmap(bounds.Width,bounds.Height))
            {
                using (var ink = Graphics.FromImage(image)) ink.Clear(Color.White);
                image.SetPixel(85, 53, Color.RoyalBlue);
                string original = RegionMath.Encode(image);
                using (var kept = new SelectionPreview(image,bounds))
                using (var output = new Bitmap(kept.ClientSize.Width,kept.ClientSize.Height))
                {
                    Equal(bounds.Size, kept.ImageArea.Size);
                    Equal(true,kept.ClientSize.Width > image.Width);
                    Equal(true,kept.ClientSize.Height > image.Height);
                    Equal(false,kept.ShowInTaskbar);
                    Equal(FormBorderStyle.None,kept.FormBorderStyle);
                    Equal(original,RegionMath.Encode(image));
                    image.Dispose();
                    kept.DrawToBitmap(output,kept.ClientRectangle);
                    var inset = (output.Width - bounds.Width) / 2;
                    Equal(Color.RoyalBlue.ToArgb(), output.GetPixel(85 + inset,53 + inset).ToArgb());
                    Equal(Color.White.ToArgb(), output.GetPixel(170 + inset,31 + inset).ToArgb());
                    var edge = output.GetPixel(135,1);
                    Equal(true, edge.G > edge.R + 15);
                }
            }
        }

        static void TestLinkedPanelTracksSelectionAndSwitchesSidesAtEdge()
        {
            var work = new Rectangle(-1440,-160,1440,900);
            var photo = new Rectangle(-1300,-100,300,120);
            var panel = new Rectangle(-955,-60,400,250);
            var next = new Rectangle(-1220,12,300,120);
            var moved = RegionMath.Follow(photo,next,panel,work);
            Equal(new Rectangle(-875,52,400,250),moved);
            var edge = new Rectangle(-350,580,300,120);
            var switched = RegionMath.Follow(next,edge,moved,work);
            Equal(true, work.Contains(switched));
            Equal(true, switched.Right < edge.Left);
            var adjacent = new Rectangle(0,0,1920,1080);
            var crossed = RegionMath.Follow(edge,new Rectangle(40,40,300,120),switched,adjacent);
            Equal(true, adjacent.Contains(crossed));
            Equal(true, crossed.Left > 340);
        }

        static void TestKeptSelectionRejectsMismatchedBitmap()
        {
            using (var full = new Bitmap(300,120))
                Throws<ArgumentException>(() => new SelectionPreview(full, new Rectangle(40,50,60,20)));
        }

        static long OverlapArea(Rectangle a, Rectangle b)
        {
            var hit = Rectangle.Intersect(a, b);
            return hit.IsEmpty ? 0L : (long)hit.Width * hit.Height;
        }

        static long MinimumPossibleOverlap(Rectangle area, Size size, Rectangle work)
        {
            int xMin = work.Left, xMax = work.Right - size.Width;
            int yMin = work.Top, yMax = work.Bottom - size.Height;
            int[] xs = { xMin, xMax, area.Left - size.Width, area.Right };
            int[] ys = { yMin, yMax, area.Top - size.Height, area.Bottom };
            long best = long.MaxValue;
            foreach (int rawX in xs)
            {
                int x = Math.Max(xMin, Math.Min(rawX, xMax));
                foreach (int rawY in ys)
                {
                    int y = Math.Max(yMin, Math.Min(rawY, yMax));
                    long overlap = OverlapArea(new Rectangle(x, y, size.Width, size.Height), area);
                    if (overlap < best) best = overlap;
                }
            }
            return best;
        }

        static void TestTightPlacementAvoidsOverlapAcrossEdgesAndDrag()
        {
            var work = new Rectangle(0, 0, 1920, 1040);

            // Reported tight case: 472 >= 464 (left fits with 8px gap), right only has 50px, bottom 150px, top 280px.
            var wide = Rectangle.FromLTRB(472, 280, 1870, 890);
            var wideSize = new Size(464, 368);
            var widePlaced = RegionMath.Place(wide, wideSize, work);
            Equal(true, work.Contains(widePlaced));
            Equal(wideSize, widePlaced.Size);
            Equal(0L, OverlapArea(widePlaced, wide));
            Equal(true, widePlaced.Right <= wide.Left);
            Equal(new Rectangle(0, 280, 464, 368), widePlaced);

            // Default 14px gap preserved on right, left, bottom, top when space allows.
            var rightArea = new Rectangle(100, 100, 300, 200);
            Equal(new Rectangle(414, 100, 400, 300), RegionMath.Place(rightArea, new Size(400, 300), work));

            var leftArea = new Rectangle(1600, 100, 300, 200);
            Equal(new Rectangle(1186, 100, 400, 300), RegionMath.Place(leftArea, new Size(400, 300), work));

            var bottomArea = new Rectangle(300, 100, 1400, 300);
            Equal(new Rectangle(300, 414, 400, 300), RegionMath.Place(bottomArea, new Size(400, 300), work));

            var topArea = new Rectangle(300, 600, 1400, 300);
            Equal(new Rectangle(300, 286, 400, 300), RegionMath.Place(topArea, new Size(400, 300), work));

            // Tight 0px and 1px gaps on all four sides (exact fit without overlap).
            var tightRight0 = Rectangle.FromLTRB(200, 100, 1520, 800);
            var placedR0 = RegionMath.Place(tightRight0, new Size(400, 300), work);
            Equal(new Rectangle(1520, 100, 400, 300), placedR0);
            Equal(0L, OverlapArea(placedR0, tightRight0));

            var tightRight1 = Rectangle.FromLTRB(200, 100, 1519, 800);
            var placedR1 = RegionMath.Place(tightRight1, new Size(400, 300), work);
            Equal(new Rectangle(1520, 100, 400, 300), placedR1);
            Equal(0L, OverlapArea(placedR1, tightRight1));

            var tightLeft0 = Rectangle.FromLTRB(400, 100, 1800, 800);
            var placedL0 = RegionMath.Place(tightLeft0, new Size(400, 300), work);
            Equal(new Rectangle(0, 100, 400, 300), placedL0);
            Equal(0L, OverlapArea(placedL0, tightLeft0));

            var tightLeft1 = Rectangle.FromLTRB(401, 100, 1800, 800);
            var placedL1 = RegionMath.Place(tightLeft1, new Size(400, 300), work);
            Equal(new Rectangle(0, 100, 400, 300), placedL1);
            Equal(0L, OverlapArea(placedL1, tightLeft1));

            var tightBottom0 = Rectangle.FromLTRB(300, 200, 1700, 740);
            var placedB0 = RegionMath.Place(tightBottom0, new Size(400, 300), work);
            Equal(new Rectangle(300, 740, 400, 300), placedB0);
            Equal(0L, OverlapArea(placedB0, tightBottom0));

            var tightBottom1 = Rectangle.FromLTRB(300, 200, 1700, 739);
            var placedB1 = RegionMath.Place(tightBottom1, new Size(400, 300), work);
            Equal(new Rectangle(300, 740, 400, 300), placedB1);
            Equal(0L, OverlapArea(placedB1, tightBottom1));

            var tightTop0 = Rectangle.FromLTRB(300, 300, 1700, 900);
            var placedT0 = RegionMath.Place(tightTop0, new Size(400, 300), work);
            Equal(new Rectangle(300, 0, 400, 300), placedT0);
            Equal(0L, OverlapArea(placedT0, tightTop0));

            var tightTop1 = Rectangle.FromLTRB(300, 301, 1700, 900);
            var placedT1 = RegionMath.Place(tightTop1, new Size(400, 300), work);
            Equal(new Rectangle(300, 0, 400, 300), placedT1);
            Equal(0L, OverlapArea(placedT1, tightTop1));

            // Negative-origin monitor: tight 0px flush fit avoids overlap.
            var negWork = new Rectangle(-1920, -1080, 1920, 1040);
            var negTight = Rectangle.FromLTRB(-1920 + 464, -800, -50, -190);
            var negPlaced = RegionMath.Place(negTight, new Size(464, 368), negWork);
            Equal(true, negWork.Contains(negPlaced));
            Equal(0L, OverlapArea(negPlaced, negTight));
            Equal(new Rectangle(-1920, -800, 464, 368), negPlaced);

            // Oversized panel larger than work area is clamped cleanly to work bounds.
            var huge = RegionMath.Place(new Rectangle(-1600, -700, 400, 300), new Size(2600, 1800), negWork);
            Equal(negWork, huge);

            // Selection partially outside work area: tight fit still uses the visible edge cleanly.
            var partialRight = Rectangle.FromLTRB(1600, 200, 2100, 900);
            var partialPlaced = RegionMath.Place(partialRight, new Size(400, 300), work);
            Equal(true, work.Contains(partialPlaced));
            Equal(0L, OverlapArea(partialPlaced, partialRight));
            Equal(new Rectangle(1186, 200, 400, 300), partialPlaced);

            var partialBoth = Rectangle.FromLTRB(-200, 100, 1520, 1200);
            var partialBothPlaced = RegionMath.Place(partialBoth, new Size(400, 300), work);
            Equal(true, work.Contains(partialBothPlaced));
            Equal(0L, OverlapArea(partialBothPlaced, partialBoth));
            Equal(new Rectangle(1520, 100, 400, 300), partialBothPlaced);

            // Completely off-screen selections stay clamped inside work on all four sides.
            var offRight = RegionMath.Place(new Rectangle(2100, 200, 200, 200), new Size(400, 300), work);
            Equal(true, work.Contains(offRight));
            Equal(0L, OverlapArea(offRight, new Rectangle(2100, 200, 200, 200)));

            var offLeft = RegionMath.Place(new Rectangle(-400, 200, 200, 200), new Size(400, 300), work);
            Equal(true, work.Contains(offLeft));
            Equal(0L, OverlapArea(offLeft, new Rectangle(-400, 200, 200, 200)));

            var offTop = RegionMath.Place(new Rectangle(200, -400, 200, 200), new Size(400, 300), work);
            Equal(true, work.Contains(offTop));
            Equal(0L, OverlapArea(offTop, new Rectangle(200, -400, 200, 200)));

            var offBottom = RegionMath.Place(new Rectangle(200, 1200, 200, 200), new Size(400, 300), work);
            Equal(true, work.Contains(offBottom));
            Equal(0L, OverlapArea(offBottom, new Rectangle(200, 1200, 200, 200)));

            // Unavoidable overlap: pick minimum intersection area inside work, deterministically.
            // Right leaves 400px, top leaves 100px, bottom leaves 200px;
            // corner (1456, 672) has overlap 64*168 = 10752, strictly smaller than (1456, 0) = 64*268 = 17152.
            var crowded = Rectangle.FromLTRB(300, 100, 1520, 840);
            var crowdedSize = new Size(464, 368);
            var crowdedPlaced = RegionMath.Place(crowded, crowdedSize, work);
            Equal(true, work.Contains(crowdedPlaced));
            Equal(crowdedSize, crowdedPlaced.Size);
            Equal(MinimumPossibleOverlap(crowded, crowdedSize, work), OverlapArea(crowdedPlaced, crowded));
            Equal(new Rectangle(1456, 672, 464, 368), crowdedPlaced);
            // Calling twice with the same inputs produces the exact same position.
            Equal(crowdedPlaced, RegionMath.Place(crowded, crowdedSize, work));

            // When bottom overlap is strictly smaller than all other sides and corners, pick minimum corner.
            // Bottom edge (100, 740) overlap = 400*40 = 16000; corners (0, 740) and (1520, 740) = 300*40 = 12000;
            // fixed order (right-bottom before left-bottom) picks (1520, 740).
            var tallCrowded = Rectangle.FromLTRB(100, 200, 1820, 780);
            var tallPlaced = RegionMath.Place(tallCrowded, new Size(400, 300), work);
            Equal(true, work.Contains(tallPlaced));
            Equal(MinimumPossibleOverlap(tallCrowded, new Size(400, 300), work), OverlapArea(tallPlaced, tallCrowded));
            Equal(new Rectangle(1520, 740, 400, 300), tallPlaced);

            // When full panel height stays inside area.Top..area.Bottom, tie stays aligned at area.Top.
            var bandCrowded = Rectangle.FromLTRB(300, 0, 1520, 1040);
            var bandPlaced = RegionMath.Place(bandCrowded, crowdedSize, work);
            Equal(true, work.Contains(bandPlaced));
            Equal(MinimumPossibleOverlap(bandCrowded, crowdedSize, work), OverlapArea(bandPlaced, bandCrowded));
            Equal(new Rectangle(1456, 0, 464, 368), bandPlaced);

            // Follow keeps relative offset when still valid, and tight-fits without overlap when dragged near edge.
            var startBase = Rectangle.FromLTRB(500, 280, 1898, 890);
            var attached = new Rectangle(22, 280, 464, 368);
            var smallMove = Rectangle.FromLTRB(490, 280, 1888, 890);
            Equal(new Rectangle(12, 280, 464, 368), RegionMath.Follow(startBase, smallMove, attached, work));
            // Dragging 18px further left leaves 472px on the left; relative offset would go off-screen (x = -6),
            // so Follow re-places cleanly at x = 0 with zero overlap.
            var edgeMove = Rectangle.FromLTRB(472, 280, 1870, 890);
            var tightFollow = RegionMath.Follow(smallMove, edgeMove, new Rectangle(12, 280, 464, 368), work);
            Equal(true, work.Contains(tightFollow));
            Equal(0L, OverlapArea(tightFollow, edgeMove));
            Equal(new Rectangle(0, 280, 464, 368), tightFollow);
            // Dragging further left into unavoidable overlap picks minimum overlap inside work.
            var overlapMove = Rectangle.FromLTRB(400, 280, 1798, 890);
            var overlapFollow = RegionMath.Follow(edgeMove, overlapMove, tightFollow, work);
            Equal(true, work.Contains(overlapFollow));
            Equal(MinimumPossibleOverlap(overlapMove, new Size(464, 368), work), OverlapArea(overlapFollow, overlapMove));
            Equal(new Rectangle(0, 0, 464, 368), overlapFollow);

            // Center-aligned tie when all four corners tie for minimal overlap:
            // Left=400, Right=400, Top=300, Bottom=300; panel=464x368; all four corners = 64*68 = 4352.
            // Fixed order (right-top first among corners) picks (1456, 0).
            var symmetric = Rectangle.FromLTRB(400, 300, 1520, 740);
            var symPlaced = RegionMath.Place(symmetric, new Size(464, 368), work);
            Equal(true, work.Contains(symPlaced));
            Equal(MinimumPossibleOverlap(symmetric, new Size(464, 368), work), OverlapArea(symPlaced, symmetric));
            Equal(new Rectangle(1456, 0, 464, 368), symPlaced);

            // Negative-origin unavoidable overlap also hits global minimum inside work.
            var negCrowded = Rectangle.FromLTRB(-1520, -780, -400, -340);
            var negCrowdedPlaced = RegionMath.Place(negCrowded, new Size(464, 368), negWork);
            Equal(true, negWork.Contains(negCrowdedPlaced));
            Equal(MinimumPossibleOverlap(negCrowded, new Size(464, 368), negWork), OverlapArea(negCrowdedPlaced, negCrowded));

            // Panel completely covers work? Clamped inside work with zero invalid coordinates.
            var smallWork = new Rectangle(10, 20, 300, 200);
            Equal(smallWork, RegionMath.Place(new Rectangle(50, 50, 100, 100), new Size(500, 400), smallWork));
        }
    }
}
