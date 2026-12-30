using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;

namespace HuaZhi
{
    static class RegionMath
    {
        // All rectangles in this type use physical desktop pixels, including negative origins.
        public static Rectangle Selection(Point a, Point b, Rectangle bounds)
        {
            var r = Rectangle.FromLTRB(Math.Max(bounds.Left, Math.Min(a.X, b.X)),
                Math.Max(bounds.Top, Math.Min(a.Y, b.Y)), Math.Min(bounds.Right, Math.Max(a.X, b.X)),
                Math.Min(bounds.Bottom, Math.Max(a.Y, b.Y)));
            return r.Width < 8 || r.Height < 8 ? Rectangle.Empty : r;
        }

        public static Bitmap Crop(Bitmap snapshot, Rectangle desktop, Rectangle selection)
        {
            if (!desktop.Contains(selection) || desktop.Size != snapshot.Size || selection.Width < 8 || selection.Height < 8)
                throw new ArgumentException("请重新选择区域。");
            selection.Offset(-desktop.Left, -desktop.Top);
            // Detach the exact pixels before any resizing or encoding. Never sample the full snapshot here.
            return snapshot.Clone(selection, PixelFormat.Format32bppRgb);
        }

        public static string Encode(Bitmap cut)
        {
            int max = Math.Max(cut.Width, cut.Height);
            if (max <= 2048) return DataUri(cut);
            double scale = 2048.0 / max;
            using (var small = new Bitmap(Math.Max(1, (int)Math.Round(cut.Width * scale)),
                Math.Max(1, (int)Math.Round(cut.Height * scale)), PixelFormat.Format24bppRgb))
            {
                using (var g = Graphics.FromImage(small))
                using (var attr = new ImageAttributes())
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    attr.SetWrapMode(WrapMode.TileFlipXY);
                    g.DrawImage(cut, new Rectangle(Point.Empty, small.Size), 0, 0, cut.Width, cut.Height, GraphicsUnit.Pixel, attr);
                }
                return DataUri(small);
            }
        }

        static string DataUri(Bitmap cut)
        {
            using (var buffer = new MemoryStream())
            {
                string mime = "png";
                cut.Save(buffer, ImageFormat.Png);
                if (buffer.Length > 1500000)
                {
                    mime = "jpeg";
                    buffer.SetLength(0);
                    var jpeg = Array.Find(ImageCodecInfo.GetImageEncoders(), c => c.FormatID == ImageFormat.Jpeg.Guid);
                    using (var options = new EncoderParameters(1))
                    {
                        options.Param[0] = new EncoderParameter(Encoder.Quality, 90L);
                        cut.Save(buffer, jpeg, options);
                    }
                }
                return "data:image/" + mime + ";base64," + Convert.ToBase64String(buffer.GetBuffer(), 0, (int)buffer.Length);
            }
        }

        public static Rectangle Follow(Rectangle previous, Rectangle next, Rectangle panel, Rectangle work)
        {
            panel.Offset(next.X - previous.X, next.Y - previous.Y);
            if (work.Contains(panel) && !panel.IntersectsWith(next)) return panel;
            return Place(next, panel.Size, work);
        }

        public static Rectangle Place(Rectangle area, Size desired, Rectangle work)
        {
            int w = Math.Min(desired.Width, work.Width), h = Math.Min(desired.Height, work.Height);
            int x = area.Left, y = area.Top;
            const int gap = 14;
            if (area.Right + gap + w <= work.Right) x = area.Right + gap;
            else if (area.Left - gap - w >= work.Left) x = area.Left - gap - w;
            else if (area.Bottom + gap + h <= work.Bottom) y = area.Bottom + gap;
            else if (area.Top - gap - h >= work.Top) y = area.Top - gap - h;
            else { x = area.Right + gap; y = area.Bottom + gap; }
            return new Rectangle(Math.Max(work.Left, Math.Min(x, work.Right - w)),
                Math.Max(work.Top, Math.Min(y, work.Bottom - h)), w, h);
        }
    }
}
