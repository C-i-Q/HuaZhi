using System;
using System.Drawing;
using System.Windows.Forms;

namespace HuaZhi
{
    static partial class Checks
    {
        static void linkedPanel()
        {
            var work = Screen.PrimaryScreen.WorkingArea;
            var area = new Rectangle(work.Left + 70,work.Top + 50,60,40);
            var http = new EndpointStub();
            using (var chat = new Chat(http))
            using (var cut = new Bitmap(60, 40))
            {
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
