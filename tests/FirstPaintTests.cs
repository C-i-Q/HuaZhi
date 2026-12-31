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
