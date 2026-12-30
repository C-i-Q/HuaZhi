using System;
using System.Drawing;
using System.Windows.Forms;

namespace HuaZhi
{
    static partial class Checks
    {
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
    }
}
