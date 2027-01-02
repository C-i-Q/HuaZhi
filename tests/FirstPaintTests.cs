using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Reflection;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace HuaZhi
{
    static partial class Checks
    {
        [DllImport("gdi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateEnhMetaFile(IntPtr reference, string path, IntPtr bounds, string description);
        [DllImport("gdi32.dll")] static extern IntPtr CloseEnhMetaFile(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteEnhMetaFile(IntPtr file);
        [DllImport("gdi32.dll")] static extern uint GetEnhMetaFileBits(IntPtr file, uint size, byte[] data);

        static void LoadHidden(Selection form)
        {
            Equal(true, form.Handle != IntPtr.Zero);
            var load = typeof(Selection).GetMethod("OnLoad", BindingFlags.NonPublic | BindingFlags.Instance);
            load.Invoke(form, new object[] { EventArgs.Empty });
            Equal(false, form.Visible);
        }

        static void TestDragRepaintsMovingEdgesOnly()
        {
            var box = Rectangle.FromLTRB(-1600,-400,400,800);
            foreach (var next in new[] {
                Rectangle.FromLTRB(-1600,-400,403,800), Rectangle.FromLTRB(-1600,-400,400,795),
                Rectangle.FromLTRB(-1600,-400,398,804), Rectangle.FromLTRB(-1599,-403,400,800) })
            using (var dirty = OverlayArt.Changed(box,next,1.5f))
            {
                Equal(box.Left!=next.Left,dirty.IsVisible(box.Left,200));
                Equal(box.Right!=next.Right,dirty.IsVisible(box.Right,200));
                Equal(box.Top!=next.Top,dirty.IsVisible(-600,box.Top));
                Equal(box.Bottom!=next.Bottom,dirty.IsVisible(-600,box.Bottom));
                Equal(false,dirty.IsVisible(-600,200));
            }
        }

        static int[] Pixels(Bitmap bitmap)
        {
            var bits=bitmap.LockBits(new Rectangle(Point.Empty,bitmap.Size),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try
            {
                var data=new int[bitmap.Width*bitmap.Height];
                Marshal.Copy(bits.Scan0,data,0,data.Length);
                return data;
            }
            finally { bitmap.UnlockBits(bits); }
        }

        static void TestDragDirtyRegionCoversEveryChangedPixelAcrossScales()
        {
            var bounds = new Rectangle(0,0,320,222);
            using (var source = new Bitmap(bounds.Width,bounds.Height))
            using (var target = new Bitmap(bounds.Width,bounds.Height))
            {
                using (var g = Graphics.FromImage(source)) g.Clear(Color.AliceBlue);
                foreach (float scale in new[]{1f,1.25f,1.5f,1.75f,2.25f,3f,5f})
                {
                    var old = Rectangle.Empty;
                    int[] before = null;
                    foreach (var next in new[] { Rectangle.Empty, new Rectangle(18,26,262,164),
                        new Rectangle(18,26,258,164), new Rectangle(18,26,258,176), new Rectangle(18,26,263,167),
                        new Rectangle(21,18,260,175), new Rectangle(0,0,281,193), new Rectangle(0,0,20,193),
                        new Rectangle(0,0,18,193), new Rectangle(0,0,18,8), new Rectangle(10,0,8,8),
                        new Rectangle(18,8,67,51), new Rectangle(2,8,16,51), Rectangle.Empty })
                    {
                        using (var g=Graphics.FromImage(target)) OverlayArt.Draw(g,source,bounds,next,scale);
                        var after = Pixels(target);
                        if (before!=null)
                        using (var dirty=OverlayArt.Changed(old,next,scale))
                            for (int i=0; i<after.Length; i++)
                                if (before[i]!=after[i] && !dirty.IsVisible(i%bounds.Width,i/bounds.Width))
                                    throw new Exception("Missed pixel at " + i%bounds.Width + "," + i/bounds.Width + " scale " + scale);
                        old=next;
                        before=after;
                    }
                }
            }
        }

        static void TestNarrowDragTileCopiesUnscaledPixelsAtLargeOffsets()
        {
            // A long, thin repaint is far from the backing bitmap's origin. A solid page
            // hides interpolation errors; give adjacent pixels completely different values.
            using (var page=new Bitmap(2560,1440,PixelFormat.Format32bppRgb))
            using (var output=new Bitmap(32,160))
            {
                using (var g=Graphics.FromImage(page))
                using (var brush=new System.Drawing.Drawing2D.HatchBrush(System.Drawing.Drawing2D.HatchStyle.SmallCheckerBoard,Color.Blue,Color.Yellow))
                    g.FillRectangle(brush,0,0,page.Width,page.Height);
                foreach (var clip in new[]{new Rectangle(2339,1142,27,147),new Rectangle(2332,118,28,154)})
                {
                    using (var g=Graphics.FromImage(output))
                    {
                        g.TranslateTransform(-clip.X,-clip.Y);
                        OverlayArt.Draw(g,page,clip,new Rectangle(2,2,2530,1420),1.5f);
                    }
                    for (int y=0;y<clip.Height;y++)
                    for (int x=0;x<clip.Width;x++)
                        Equal(page.GetPixel(clip.Left+x,clip.Top+y).ToArgb(),output.GetPixel(x,y).ToArgb());
                }
            }
        }

        static void TestOverlayIsComposedBeforeItBecomesVisible()
        {
            var bounds = new Rectangle(-200, 0, 1366, 768);
            using (var page = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb))
            using (var output = new Bitmap(bounds.Width, bounds.Height))
            using (var form = new Selection(page, bounds))
            {
                using (var g = Graphics.FromImage(page)) g.Clear(Color.White);
                LoadHidden(form);
                // A canary changed after Load must not turn up in the already prepared frame.
                page.SetPixel(1360, 760, Color.Magenta);
                page.SetPixel(1314, 720, Color.Coral);
                form.DrawToBitmap(output, form.ClientRectangle);
                var top = output.GetPixel(4, 4);
                Equal(true, top.R > 195 && top.R < 235);
                Equal(top.ToArgb(), output.GetPixel(1360, 760).ToArgb());
                Equal(top.ToArgb(), output.GetPixel(1314, 720).ToArgb());
                Equal(Color.White.ToArgb(), page.GetPixel(4,4).ToArgb());
                // Subsequent paints must not keep presenting the initial buffer over the selection.
                var chosen = new Rectangle(bounds.Left + 1080, bounds.Top + 550, 285, 217);
                typeof(Selection).GetField("box", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(form,chosen);
                form.DrawToBitmap(output, form.ClientRectangle);
                // The extreme corner intersects the antialiased outline at 150% scaling.
                // Check an untouched interior pixel in the same bottom-right tile instead.
                Equal(Color.Coral.ToArgb(), output.GetPixel(1314,720).ToArgb());
            }
        }

        // A memory-only enhanced metafile records the actual GDI writes to the output. The
        // final pixels alone cannot distinguish an atomic update from a top-to-bottom sweep.
        static void TestFullOverlayPaintUsesOnePresentation()
        {
            var bounds = new Rectangle(0, 0, 2560, 1600);
            using (var page = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format32bppRgb))
            using (var form = new Selection(page, bounds))
            {
                using (var g = Graphics.FromImage(page)) g.Clear(Color.White);
                // Run the real pre-show stage on a hidden form, with only the synthetic page.
                LoadHidden(form);
                var paint = typeof(Selection).GetMethod("OnPaint", BindingFlags.NonPublic | BindingFlags.Instance);
                var dc = CreateEnhMetaFile(IntPtr.Zero, null, IntPtr.Zero, null);
                if (dc == IntPtr.Zero) throw new System.ComponentModel.Win32Exception();
                IntPtr recording = IntPtr.Zero;
                try
                {
                    try
                    {
                        using (var target = Graphics.FromHdc(dc))
                        using (var args = new Forms.PaintEventArgs(target, bounds)) paint.Invoke(form, new object[] {args});
                    }
                    finally { recording = CloseEnhMetaFile(dc); }
                    var data = new byte[GetEnhMetaFileBits(recording, 0, null)];
                    Equal((uint)data.Length, GetEnhMetaFileBits(recording, (uint)data.Length, data));
                    int copies = 0, width = 0, height = 0;
                    for (int offset = 0; offset < data.Length; )
                    {
                        int type = BitConverter.ToInt32(data, offset);
                        int length = BitConverter.ToInt32(data, offset + 4);
                        if (length < 8 || length > data.Length - offset) throw new InvalidOperationException();
                        // EMR_BITBLT / STRETCHBLT / SETDIBITSTODEVICE / STRETCHDIBITS
                        if (type == 76 || type == 77 || type == 80 || type == 81)
                        {
                            copies++;
                            width = BitConverter.ToInt32(data, offset + (type == 81 ? 72 : 32));
                            height = BitConverter.ToInt32(data, offset + (type == 81 ? 76 : 36));
                        }
                        offset += length;
                    }
                    Console.WriteLine("2560x1600 overlay: {0} GDI output copies, last {1}x{2}", copies, width, height);
                    Equal(1, copies);
                    Equal(bounds.Width, width);
                    Equal(bounds.Height, height);
                }
                finally { if (recording != IntPtr.Zero) DeleteEnhMetaFile(recording); }
            }
        }
    }
}
