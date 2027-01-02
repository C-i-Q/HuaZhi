using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Threading;

namespace HuaZhi
{
    // Display state belongs to one window. Conversation independently limits what goes over the wire.
    sealed class AnswerTranscript
    {
        readonly RichTextBox view;
        readonly Button latest;
        readonly Brush accent;
        Section current, body;
        Run stream;
        string deferred;
        ContextMenu openMenu;
        enum Follow { None, Question, End }
        Follow follow;
        bool completed, scrollQueued;

        public AnswerTranscript(RichTextBox output, Button jump, Brush green)
        {
            view = output;
            latest = jump;
            accent = green;
            view.Document.Blocks.Clear();
            view.AddHandler(ScrollViewer.ScrollChangedEvent, new ScrollChangedEventHandler(OnScroll));
            latest.Click += delegate {
                ClearSelection();
                follow = Follow.End;
                FollowResponse();
            };
            view.SelectionChanged += delegate {
                if (!view.Selection.IsEmpty) follow = Follow.None;
                if (deferred != null && !SelectingBody())
                    view.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(FormatWhenReady));
            };
        }

        public void Begin(string heading, ContextMenu previousSources, AnswerQuote quote, bool separateQuote=false, bool fresh=false)
        {
            // A stopped turn is about to be removed. Releasing its selection must not
            // synchronously lay out a long answer that no one will see again.
            if (!completed) deferred=null;
            ClearSelection();
            FormatWhenReady();
            CloseMenu();
            using (view.DeclareChangeBlock())
            {
                // Retry replaces an interrupted attempt; successful turns never need to be rendered again.
                if (current != null && !completed) view.Document.Blocks.Remove(current);
                else if (previousSources != null) KeepSources(previousSources);

                bool hasHistory = view.Document.Blocks.FirstBlock != null;
                current = new Section();
                if (!string.IsNullOrEmpty(heading))
                {
                    var title = new Paragraph {
                        FontSize=13, LineHeight=21, Foreground=accent, FontWeight=FontWeights.Medium,
                        BorderThickness=new Thickness(3,0,0,0), BorderBrush=new SolidColorBrush(Color.FromRgb(139,210,192)),
                        Margin=new Thickness(0,hasHistory ? 12 : 0,0,10), Padding=new Thickness(9,1,0,1)
                    };
                    if (fresh)
                    {
                        title.Inlines.Add(new Run("同图新对话") { FontSize=12, FontWeight=FontWeights.SemiBold });
                        title.Inlines.Add(new LineBreak());
                    }
                    if (quote != null && separateQuote)
                    {
                        // Distinguish the words being discussed from the reader's own question.
                        var excerpt = new Span { FontSize=12, Foreground=new SolidColorBrush(Color.FromRgb(81,105,104)) };
                        excerpt.Inlines.Add(new Run("“"));
                        quote.AddPreview(excerpt.Inlines,excerpt.FontSize);
                        excerpt.Inlines.Add(new Run("”"));
                        title.Inlines.Add(excerpt);
                        title.Inlines.Add(new LineBreak());
                    }
                    title.Inlines.Add(new Run(heading));
                    if (quote != null && !separateQuote) quote.AddCaption(title);
                    current.Blocks.Add(title);
                }
                stream = new Run();
                body = new Section(new Paragraph(stream) { Margin=new Thickness(0) });
                current.Blocks.Add(body);
                view.Document.Blocks.Add(current);
                completed = false;
                follow = hasHistory ? Follow.Question : Follow.None;
            }
            FollowResponse();
        }

        public void Append(string part)
        {
            var end = stream.ContentEnd;
            var selection = view.Selection;
            if (!selection.IsEmpty && selection.Start.CompareTo(end)<0 && selection.End.CompareTo(end)>=0)
            {
                // A forward WPF selection endpoint follows inserts. Pin it just before the new text,
                // including when Select All also covers the paragraph end.
                var boundary = end.GetPositionAtOffset(0,LogicalDirection.Backward);
                bool reversed = view.CaretPosition.CompareTo(selection.Start)==0;
                end.InsertTextInRun(part);
                if (reversed) selection.Select(boundary,selection.Start);
                else selection.Select(selection.Start,boundary);
            }
            else end.InsertTextInRun(part);
            FollowResponse();
        }

        public void Finish(string text, bool success)
        {
            completed = success;
            if (text.Length == 0) return;
            // Replacing the live run while someone is selecting it would destroy the selection.
            deferred = text;
            FormatWhenReady();
        }

        public bool CanQuoteSelection
        {
            get
            {
                return current!=null && !view.Selection.IsEmpty &&
                    (completed || view.Selection.End.CompareTo(current.ElementStart)<=0);
            }
        }

        bool SelectingBody()
        {
            return !view.Selection.IsEmpty && view.Selection.End.CompareTo(body.ContentStart)>0;
        }

        int ReadingOffset(out double top)
        {
            top = 0;
            if (follow != Follow.None || view.VerticalOffset <= 1 || view.ViewportHeight <= 0 || !view.Selection.IsEmpty) return -1;
            // Do not move a reader looking at an earlier turn or at the question heading.
            var point = view.GetPositionFromPoint(new Point(2,Math.Min(12,view.ViewportHeight/2)),true);
            if (point == null || point.Parent != stream) return -1;
            var before = point.GetCharacterRect(LogicalDirection.Forward);
            if (before.IsEmpty) return -1;
            // If the first line is clipped, keep the first fully readable line in place.
            if (before.Top < -1)
            {
                var next = point.GetLineStartPosition(1);
                if (next != null && next.Parent == stream)
                {
                    var bounds = next.GetCharacterRect(LogicalDirection.Forward);
                    if (!bounds.IsEmpty && bounds.Top < view.ViewportHeight) { point=next; before=bounds; }
                }
            }
            top = before.Top;
            return stream.ContentStart.GetOffsetToPosition(point);
        }

        void FormatWhenReady()
        {
            if (deferred == null || SelectingBody()) return;
            var text = deferred;
            deferred = null;
            double top;
            int offset = ReadingOffset(out top);
            TextPointer target;
            using (view.DeclareChangeBlock())
            {
                stream = null;
                target = AnswerText.Render(body.Blocks,text,offset);
            }
            if (target != null)
            {
                // A pixel offset alone would refer to different words after paragraph spacing,
                // list indentation, code fonts and the shorter typeset expressions take effect.
                view.UpdateLayout();
                var after = target.GetCharacterRect(LogicalDirection.Forward);
                if (!after.IsEmpty && Math.Abs(after.Top-top) > 0.5)
                    view.ScrollToVerticalOffset(view.VerticalOffset+after.Top-top);
            }
            FollowResponse();
        }

        void ClearSelection()
        {
            if (!view.Selection.IsEmpty) view.Selection.Select(view.Selection.End,view.Selection.End);
        }

        void OnScroll(object sender, ScrollChangedEventArgs e)
        {
            double remaining = e.ExtentHeight - e.ViewportHeight - e.VerticalOffset;
            if (e.VerticalChange < -0.5 && remaining > 1) follow = Follow.None;
            else if (remaining < 2 && e.VerticalChange > 0 && view.Selection.IsEmpty)
            {
                // A manual scroll past the heading opts into following the tail. Automatic placement
                // that still leaves the heading visible should stop at the start of a long answer.
                if (follow != Follow.Question || QuestionTop() < -1) follow = Follow.End;
            }
            latest.Visibility = remaining > 26 ? Visibility.Visible : Visibility.Collapsed;
        }

        double QuestionTop()
        {
            if (current == null) return 0;
            var start = current.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
            if (start == null) return 0;
            var rect = start.GetCharacterRect(LogicalDirection.Forward);
            return rect.IsEmpty ? 0 : rect.Top;
        }

        // At most one scroll request per layout pass, never one per streamed character.
        void FollowResponse()
        {
            if (follow == Follow.None || scrollQueued || !view.IsLoaded) return;
            scrollQueued = true;
            view.Dispatcher.BeginInvoke(DispatcherPriority.Loaded,new Action(delegate {
                scrollQueued = false;
                if (follow == Follow.None || current == null || !view.IsVisible || !view.Selection.IsEmpty) return;
                if (follow == Follow.End) { view.ScrollToEnd(); return; }
                // Move just far enough to reveal the next turn. Once it fills the viewport,
                // keep its opening lines in place so the conclusion stays readable.
                double top = QuestionTop();
                if (top > 5) view.ScrollToVerticalOffset(view.VerticalOffset + top - 4);
                else follow = Follow.None;
            }));
        }

        void KeepSources(ContextMenu menu)
        {
            // This is an application-created link to the already checked source menu, never model markup.
            var link = new Hyperlink(new Run("来源 " + menu.Items.Count)) {
                Foreground=accent, ToolTip="查看这条回答的网页来源"
            };
            menu.PlacementTarget = view;
            menu.Placement = PlacementMode.Bottom;
            link.Click += delegate {
                CloseMenu();
                menu.PlacementRectangle = link.ContentStart.GetCharacterRect(LogicalDirection.Forward);
                openMenu = menu;
                menu.IsOpen = true;
            };
            current.Blocks.Add(new Paragraph(link) { FontSize=13,LineHeight=20,Margin=new Thickness(0,0,0,4) });
        }

        void CloseMenu()
        {
            if (openMenu != null) openMenu.IsOpen = false;
            openMenu = null;
        }

        public void Clear()
        {
            CloseMenu();
            deferred = null;
            current = body = null;
            stream = null;
            view.Document.Blocks.Clear();
        }
    }
}
