using System;
using System.Text;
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
                else if (deferred != null)
                    view.Dispatcher.BeginInvoke(DispatcherPriority.Background,new Action(FormatWhenReady));
            };
        }

        public void Begin(string heading, ContextMenu previousSources, bool quoted)
        {
            ClearSelection();
            FormatWhenReady();
            CloseMenu();
            using (view.DeclareChangeBlock())
            {
                // Retry replaces an interrupted attempt; successful turns never need to be rendered again.
                if (current != null && !completed) view.Document.Blocks.Remove(current);
                else if (previousSources != null) KeepSources(previousSources);

                bool hasHistory = view.Document.Blocks.Count != 0;
                current = new Section();
                if (!string.IsNullOrEmpty(heading))
                {
                    var title = new Paragraph {
                        FontSize=13, LineHeight=21, Foreground=accent, FontWeight=FontWeights.Medium,
                        BorderThickness=new Thickness(3,0,0,0), BorderBrush=new SolidColorBrush(Color.FromRgb(139,210,192)),
                        Margin=new Thickness(0,hasHistory ? 12 : 0,0,10), Padding=new Thickness(9,1,0,1)
                    };
                    if (quoted && heading.IndexOf('$')>=0) AnswerText.AddInlines(title.Inlines,heading,title.FontSize);
                    else title.Inlines.Add(new Run(heading));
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

        void FormatWhenReady()
        {
            if (deferred == null || !view.Selection.IsEmpty) return;
            var text = deferred;
            deferred = null;
            using (view.DeclareChangeBlock())
            {
                stream = null;
                AnswerText.Render(body.Blocks,text);
            }
            FollowResponse();
        }

        void ClearSelection()
        {
            if (!view.Selection.IsEmpty) view.Selection.Select(view.Selection.End,view.Selection.End);
        }

        // Plain text loses the difference between n_i^2 and ni2. Restore source notation only
        // for a formula that is completely selected, without expanding a partial selection.
        public string SelectedText(int limit)
        {
            var selection = view.Selection;
            string plain = selection.Text.Trim();
            if (plain.Length == 0 || plain.Length > limit) return plain;
            StringBuilder result = null;
            TextPointer cursor = selection.Start;
            for (var p = cursor; p != null && p.CompareTo(selection.End) < 0; p = p.GetNextContextPosition(LogicalDirection.Forward))
            {
                if (p.GetPointerContext(LogicalDirection.Forward) != TextPointerContext.Text) continue;
                var element = p.Parent as Inline;
                while (element != null && !(element is Span && element.Tag is string)) element = element.Parent as Inline;
                if (element == null) continue;
                if (selection.Start.CompareTo(element.ContentStart) > 0 &&
                    new TextRange(element.ContentStart,selection.Start).Text.Length != 0) continue;
                if (selection.End.CompareTo(element.ContentEnd) < 0 &&
                    new TextRange(selection.End,element.ContentEnd).Text.Length != 0) continue;
                if (result == null) result = new StringBuilder();
                if (cursor.CompareTo(element.ContentStart) < 0) result.Append(new TextRange(cursor,element.ContentStart).Text);
                result.Append('$').Append((string)element.Tag).Append('$');
                cursor = p = element.ContentEnd;
            }
            if (result == null) return plain;
            if (cursor.CompareTo(selection.End) < 0) result.Append(new TextRange(cursor,selection.End).Text);
            return result.ToString().Trim();
        }

        void OnScroll(object sender, ScrollChangedEventArgs e)
        {
            double remaining = e.ExtentHeight - e.ViewportHeight - e.VerticalOffset;
            if (e.VerticalChange < -0.5 && Math.Abs(e.ExtentHeightChange) < 0.5) follow = Follow.None;
            else if (follow == Follow.None && remaining < 2 && e.VerticalChange > 0 && view.Selection.IsEmpty) follow = Follow.End;
            latest.Visibility = remaining > 26 ? Visibility.Visible : Visibility.Collapsed;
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
                var start = current.ContentStart.GetInsertionPosition(LogicalDirection.Forward);
                var rect = start.GetCharacterRect(LogicalDirection.Forward);
                if (rect.IsEmpty) return;
                if (rect.Top > 5) view.ScrollToVerticalOffset(view.VerticalOffset + rect.Top - 4);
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
