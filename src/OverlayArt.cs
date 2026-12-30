using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace HuaZhi
{
    static class OverlayArt
    {
        const float Radius = 10f;
        static readonly Color Matte = Color.FromArgb(47, 16, 30, 40);

        // Include the old and new outlines and any pixels whose brightness changes. Skip
        // their shared interior so moving an edge does not invalidate the whole selection.
        public static Region Changed(Rectangle oldArea, Rectangle newArea, float scale)
        {
            var bounds = oldArea.IsEmpty ? newArea : newArea.IsEmpty ? oldArea : Rectangle.Union(oldArea, newArea);
            int pad = (int)Math.Ceiling(2 * scale) + 2;
            bounds.Inflate(pad, pad);
            var dirty = new Region(bounds);
            var shared = Rectangle.Intersect(oldArea, newArea);
            int inset = (int)Math.Ceiling(Radius * scale) + pad;
            shared.Inflate(-inset, -inset);
            if (shared.Width > 0 && shared.Height > 0) dirty.Exclude(shared);
            return dirty;
        }

        // All drawing is local to the display buffer. The original frame is never annotated.
        public static void Draw(Graphics g, Bitmap frame, Rectangle clip, Rectangle area, float scale)
        {
            if (clip.Width <= 0 || clip.Height <= 0) return;
            g.DrawImage(frame, clip, clip, GraphicsUnit.Pixel);
            using (var shade = new SolidBrush(Matte))
            {
                if (area.IsEmpty || !Rectangle.Inflate(area, 8, 8).IntersectsWith(clip))
                {
                    g.FillRectangle(shade, clip);
                    return;
                }

                float unit = Math.Max(1, scale);
                float d = Math.Min(2 * Radius * unit, Math.Min(area.Width, area.Height));
                var state = g.Save();
                g.SetClip(clip, CombineMode.Intersect);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (var outline = new GraphicsPath())
                using (var mask = new GraphicsPath(FillMode.Alternate))
                using (var shadow = new Pen(Color.FromArgb(139, 13, 66, 61), 2.4f * unit))
                using (var edge = new Pen(Color.FromArgb(108, 232, 200), 1.15f * unit))
                using (var corner = new Pen(Color.FromArgb(205, 255, 241), 2.0f * unit))
                {
                    outline.AddArc(area.Left, area.Top, d, d, 180, 90);
                    outline.AddArc(area.Right - d, area.Top, d, d, 270, 90);
                    outline.AddArc(area.Right - d, area.Bottom - d, d, d, 0, 90);
                    outline.AddArc(area.Left, area.Bottom - d, d, d, 90, 90);
                    outline.CloseFigure();
                    // Use the complete outer rectangle so anti-aliasing never draws tile seams.
                    mask.AddRectangle(new Rectangle(-1, -1, frame.Width + 2, frame.Height + 2));
                    mask.AddPath(outline, false);
                    g.FillPath(shade, mask);
                    g.DrawPath(shadow, outline);
                    g.DrawPath(edge, outline);
                    corner.StartCap = corner.EndCap = LineCap.Round;
                    g.DrawArc(corner, area.Left, area.Top, d, d, 180, 90);
                    g.DrawArc(corner, area.Right - d, area.Top, d, d, 270, 90);
                    g.DrawArc(corner, area.Right - d, area.Bottom - d, d, d, 0, 90);
                    g.DrawArc(corner, area.Left, area.Bottom - d, d, d, 90, 90);
                }
                g.Restore(state);
            }
        }
    }
}
