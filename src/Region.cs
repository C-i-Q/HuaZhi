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

        public static bool VisibleAcross(Rectangle rect, Rectangle[] displays)
        {
            // Adjacent work areas don't overlap. Preserve a fully visible placement
            // straddling the seam, but exclude taskbars and gaps between displays.
            long visible=0;
            foreach (var area in displays) visible+=OverlapArea(rect.X,rect.Y,rect.Width,rect.Height,area);
            return visible==(long)rect.Width*rect.Height;
        }

        public static Rectangle FollowImage(Rectangle previous, Rectangle next, Rectangle image,
                                            Rectangle work, Rectangle[] displays)
        {
            image.Offset(next.X-previous.X,next.Y-previous.Y);
            if (!image.IntersectsWith(next))
            {
                if (work.Contains(image) || VisibleAcross(image,displays)) return image;
            }
            // Keep the original physical size, even with a crop larger than the destination.
            // Try sliding it along one edge before switching to a different side of the panel.
            image.X = KeepImageAxis(image.X,image.Width,work.Left,work.Right);
            image.Y = KeepImageAxis(image.Y,image.Height,work.Top,work.Bottom);
            if (!image.IntersectsWith(next)) return image;
            var placement = Place(next,image.Size,work);
            if (image.Width <= work.Width) image.X = placement.X;
            if (image.Height <= work.Height) image.Y = placement.Y;
            return image;
        }

        static int KeepImageAxis(int position, int length, int first, int last)
        {
            if (length <= last-first) return Clamp(position,first,last-length);
            int grip = Math.Min(32,last-first);
            return Clamp(position,first+grip-length,last-grip);
        }

        public static Rectangle Place(Rectangle area, Size desired, Rectangle work)
        {
            int w = Math.Min(desired.Width, work.Width), h = Math.Min(desired.Height, work.Height);
            const int gap = 14;
            int minX = work.Left, maxX = work.Right - w;
            int minY = work.Top, maxY = work.Bottom - h;
            int clampedX = Clamp(area.Left, minX, maxX);
            int clampedY = Clamp(area.Top, minY, maxY);

            // Preserve preferred side order (right, left, bottom, top) with the 14px breathing room first.
            if ((long)area.Right + gap + w <= work.Right) return new Rectangle(Clamp(area.Right + gap, minX, maxX), clampedY, w, h);
            if ((long)area.Left - gap - w >= work.Left) return new Rectangle(Clamp(area.Left - gap - w, minX, maxX), clampedY, w, h);
            if ((long)area.Bottom + gap + h <= work.Bottom) return new Rectangle(clampedX, Clamp(area.Bottom + gap, minY, maxY), w, h);
            if ((long)area.Top - gap - h >= work.Top) return new Rectangle(clampedX, Clamp(area.Top - gap - h, minY, maxY), w, h);

            // Tighten the gap down to 0 before accepting any overlap.
            if ((long)area.Right + w <= work.Right) return new Rectangle(maxX, clampedY, w, h);
            if ((long)area.Left - w >= work.Left) return new Rectangle(minX, clampedY, w, h);
            if ((long)area.Bottom + h <= work.Bottom) return new Rectangle(clampedX, maxY, w, h);
            if ((long)area.Top - h >= work.Top) return new Rectangle(clampedX, minY, w, h);

            // No gap-free placement exists inside work: pick the candidate with minimum overlap area.
            // Edge-aligned candidates precede corners so ties stay aligned; fixed order (right, left, bottom, top)
            // allocates nothing on drag hot paths. Corners follow right-top, right-bottom, left-top, left-bottom.
            int bestX = maxX, bestY = clampedY;
            long bestOverlap = OverlapArea(bestX, bestY, w, h, area);
            Consider(minX, clampedY, w, h, area, ref bestX, ref bestY, ref bestOverlap);
            Consider(clampedX, maxY, w, h, area, ref bestX, ref bestY, ref bestOverlap);
            Consider(clampedX, minY, w, h, area, ref bestX, ref bestY, ref bestOverlap);
            Consider(maxX, minY, w, h, area, ref bestX, ref bestY, ref bestOverlap);
            Consider(maxX, maxY, w, h, area, ref bestX, ref bestY, ref bestOverlap);
            Consider(minX, minY, w, h, area, ref bestX, ref bestY, ref bestOverlap);
            Consider(minX, maxY, w, h, area, ref bestX, ref bestY, ref bestOverlap);
            return new Rectangle(bestX, bestY, w, h);
        }

        static int Clamp(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        static void Consider(int x, int y, int w, int h, Rectangle area, ref int bestX, ref int bestY, ref long bestOverlap)
        {
            long overlap = OverlapArea(x, y, w, h, area);
            if (overlap < bestOverlap)
            {
                bestOverlap = overlap;
                bestX = x;
                bestY = y;
            }
        }

        static long OverlapArea(int x, int y, int w, int h, Rectangle area)
        {
            long left = Math.Max((long)x, area.Left);
            long top = Math.Max((long)y, area.Top);
            long right = Math.Min((long)x + w, area.Right);
            long bottom = Math.Min((long)y + h, area.Bottom);
            if (right <= left || bottom <= top) return 0L;
            return (right - left) * (bottom - top);
        }
    }
}
