using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HuaZhi
{
    // A native cursor follows the pointer independently of the overlay's paint cycle.
    sealed class AimCursor : IDisposable
    {
        [StructLayout(LayoutKind.Sequential)]
        struct IconInfo
        {
            public int IsIcon, X, Y;
            public IntPtr Mask, ColorBitmap;
        }

        [DllImport("user32.dll")] static extern bool GetIconInfo(IntPtr handle, out IconInfo info);
        [DllImport("user32.dll")] static extern IntPtr CreateIconIndirect(ref IconInfo info);
        [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);
        [DllImport("user32.dll")] static extern bool DestroyCursor(IntPtr handle);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr handle);

        IntPtr native;
        public Cursor Pointer { get; private set; }

        public AimCursor(float scale)
        {
            Pointer = Cursors.Cross;
            // Match the system's native cursor canvas. Scaling an odd-size custom icon can
            // move the drawn center away from the pixel Windows uses as its hot spot.
            Size size = Cursors.Cross.Size;
            int x = size.Width / 2, y = size.Height / 2;
            using (var image = new Bitmap(size.Width, size.Height))
            {
                using (var g = Graphics.FromImage(image)) Draw(g, x, y, Math.Min(scale, Math.Min(x,y) / 12f));
                IntPtr icon = image.GetHicon();
                try
                {
                    IconInfo info;
                    if (!GetIconInfo(icon, out info)) return;
                    try
                    {
                        info.IsIcon = 0;
                        info.X = x;
                        info.Y = y;
                        native = CreateIconIndirect(ref info);
                    }
                    finally
                    {
                        if (info.Mask != IntPtr.Zero) DeleteObject(info.Mask);
                        if (info.ColorBitmap != IntPtr.Zero) DeleteObject(info.ColorBitmap);
                    }
                }
                finally { DestroyIcon(icon); }
            }
            if (native != IntPtr.Zero) Pointer = new Cursor(native);
        }

        public static void Draw(Graphics g, int x, int y, float scale)
        {
            var state = g.Save();
            g.TranslateTransform(x, y);
            g.ScaleTransform(scale, scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var cross = new GraphicsPath())
            using (var dark = new Pen(Color.FromArgb(215, 14, 47, 48), 3.2f))
            using (var light = new Pen(Color.White, 1.35f))
            using (var center = new SolidBrush(Color.FromArgb(85, 235, 193)))
            {
                foreach (int side in new[] { -1, 1 })
                {
                    cross.StartFigure(); cross.AddLine(0, 4 * side, 0, 10 * side);
                    cross.StartFigure(); cross.AddLine(4 * side, 0, 10 * side, 0);
                }
                dark.StartCap = dark.EndCap = light.StartCap = light.EndCap = LineCap.Round;
                g.DrawPath(dark, cross);
                g.DrawPath(light, cross);
                g.FillEllipse(Brushes.DarkSlateGray, -2, -2, 4, 4);
                g.FillEllipse(center, -1.25f, -1.25f, 2.5f, 2.5f);
            }
            g.Restore(state);
        }

        public void Dispose()
        {
            if (native == IntPtr.Zero) return;
            Pointer.Dispose(); // Cursor(IntPtr) borrows its handle.
            DestroyCursor(native);
            native = IntPtr.Zero;
        }
    }
}
