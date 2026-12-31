using System;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;

namespace HuaZhi
{
    // Only the UI thread decides which attempt owns the window, including at delivery time.
    sealed class RequestOwner
    {
        CancellationTokenSource active;
        public bool Busy { get { return active != null; } }
        public CancellationTokenSource Start()
        {
            Stop();
            active = new CancellationTokenSource();
            return active;
        }
        public bool Current(CancellationTokenSource attempt) { return active == attempt && attempt != null; }
        public bool Finish(CancellationTokenSource attempt)
        {
            if (!Current(attempt)) return false;
            active = null;
            return true;
        }
        public void Stop()
        {
            var old = active;
            active = null;
            if (old != null) old.Cancel();
        }
    }

    sealed class AnswerWindow : PanelWindow
    {
        readonly Chat chat;
        readonly Settings settings;
        readonly RequestOwner owner = new RequestOwner();
        readonly RichTextBox output;
        readonly AnswerTranscript transcript;
        readonly TextBox question;
        readonly TextBlock status, waiting;
        readonly Button copy, action, send, reselect, sources, detailed, example;
        readonly CheckBox web;
        readonly FrameworkElement reading;
        readonly StringBuilder response = new StringBuilder();
        AnswerStream delivery;
        Conversation conversation;
        string pending = Conversation.Intro;
        string heading;
        AnswerQuote quote;
        bool selectionError, selectionActions, copied;

        public AnswerWindow(Settings options, Chat client, Action openSettings, Action selectAgain = null,
                            bool? smartSearch = null, Action<string> copyText = null) : base("Answer")
        {
            settings = options;
            chat = client;
            output = Get<RichTextBox>("Output");
            transcript = new AnswerTranscript(output,ButtonNamed("Latest"),(System.Windows.Media.Brush)View.Resources["Green"]);
            question = Get<TextBox>("Question");
            web = Get<CheckBox>("Web");
            web.IsChecked = smartSearch ?? options.SmartSearch;
            web.Click += delegate { if (question.IsEnabled) question.Focus(); };
            sources = ButtonNamed("Sources");
            sources.Click += delegate { if (sources.ContextMenu != null) sources.ContextMenu.IsOpen = true; };
            status = Get<TextBlock>("Status");
            Get<DockPanel>("DragBar").SizeChanged += (s,e) => {
                if (e.WidthChanged) Get<TextBlock>("Brand").Visibility = e.NewSize.Width < 151 ? Visibility.Collapsed : Visibility.Visible;
            };
            waiting = Get<TextBlock>("Waiting");
            reading = Get<FrameworkElement>("Reading");
            copy = ButtonNamed("Copy");
            action = ButtonNamed("Action");
            reselect = ButtonNamed("Reselect");
            reselect.ToolTip = "结束对话，重新框选 (" + settings.Hotkey + ")";
            reselect.Click += delegate { View.Close(); if (selectAgain != null) selectAgain(); };
            send = ButtonNamed("Send");
            detailed = ButtonNamed("Detailed");
            example = ButtonNamed("Example");
            // A fast reply can restore both buttons between the two presses of a double click.
            foreach (var quick in new[] { detailed, example })
                quick.PreviewMouseLeftButtonDown += (s,e) => { if (e.ClickCount > 1) e.Handled = true; };
            detailed.Click += delegate { Ask(detailed); };
            example.Click += delegate { Ask(example); };
            output.SelectionChanged += delegate { UpdateQuickActions(); };
            Get<DockPanel>("Tools").SizeChanged += (s,e) => {
                if (!e.WidthChanged) return;
                Get<TextBlock>("CopyText").Visibility = Get<TextBlock>("ReselectText").Visibility =
                    e.NewSize.Width < 394 ? Visibility.Collapsed : Visibility.Visible;
            };
            copy.IsEnabled = false;
            Button pin = ButtonNamed("Pin");
            pin.Click += delegate {
                View.Topmost = !View.Topmost;
                if (Preview != null) Preview.TopMost = View.Topmost;
                pin.Content = View.Topmost ? "\uE77A" : "\uE718";
                pin.ToolTip = View.Topmost ? "取消置顶" : "窗口置顶";
                if (View.Topmost) pin.Background = (System.Windows.Media.Brush)View.Resources["Soft"];
                else pin.ClearValue(Control.BackgroundProperty);
            };
            ButtonNamed("Settings").Click += delegate { View.Close(); openSettings(); };
            View.Closed += delegate {
                CloseStream(false);
                owner.Stop();
                ClearSources();
                conversation = null;
                quote = null;
                pending = heading = null;
                response.Clear();
                transcript.Clear();
                question.Clear();
            };
            copyText = copyText ?? Clipboard.SetText;
            copy.Click += delegate {
                if (!copy.IsEnabled || response.Length == 0) return;
                try {
                    copyText(response.ToString());
                    copied = true;
                    Get<TextBlock>("CopyText").Text = "已复制";
                    Get<TextBlock>("CopyIcon").Text = "\uE73E";
                    copy.ToolTip = "已复制";
                }
                catch (Exception) { Error("剪贴板正忙，请再试一次。"); }
            };
            action.Click += delegate {
                if (owner.Busy) { CloseStream(true); owner.Stop(); End("已停止", "", false); }
                else if (conversation != null) Run(null);
            };
            send.Click += delegate { Ask(); };
            question.TextChanged += delegate { RefreshInput(); };
            question.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Enter) { e.Handled = true; if (!e.IsRepeat) Ask(); }
            };
        }

        public void Begin(Bitmap cut, string initial = Conversation.Intro)
        {
            pending = initial;
            heading = initial == Conversation.Intro ? null : initial;
            Run(cut);
        }

        void RefreshInput()
        {
            send.IsEnabled = !owner.Busy && conversation != null && conversation.HasAnswer && !string.IsNullOrWhiteSpace(question.Text);
            var hint = Get<TextBlock>("Placeholder");
            hint.Text = owner.Busy ? "可先写下追问…" : "继续追问…";
            hint.Visibility = question.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void UpdateQuickActions()
        {
            if (selectionError) { Error(""); selectionError = false; }
            bool selected = !output.Selection.IsEmpty;
            if (selectionActions == selected) return;
            selectionActions = selected;
            var explain = Get<TextBlock>("DetailedLabel");
            var sample = Get<TextBlock>("ExampleLabel");
            explain.Text = selected ? "解释所选" : "详细解释";
            sample.Text = selected ? "举例说明" : "举个例子";
            AutomationProperties.SetName(detailed,selected ? "解释选中的文字" : explain.Text);
            AutomationProperties.SetName(example,selected ? "围绕选中的文字举例" : sample.Text);
            detailed.ToolTip = selected ? "发送追问，只解释选中的内容" : "分步讲解上一条回答，选中文字可单独解释";
            example.ToolTip = selected ? "发送追问，围绕选中的内容举例" : "为上一条回答举例，选中文字可单独举例";
        }

        void Ask(Button quick = null)
        {
            if (owner.Busy || conversation == null || !conversation.HasAnswer) return;
            if (quick == null ? !send.IsEnabled : quick.Visibility != Visibility.Visible) return;
            AnswerQuote selected = null;
            if (quick != null && !output.Selection.IsEmpty)
            {
                selected = new AnswerQuote(output.Selection,question.MaxLength);
                if (selected.Text.Length == 0 || selected.Text.Length > question.MaxLength)
                {
                    selectionError = true;
                    Error(selected.Text.Length == 0 ? "请选择要追问的文字。" : "请选中不超过 " + question.MaxLength + " 个字符再追问。");
                    return;
                }
            }
            quote = selected;
            if (quick == null)
            {
                heading = pending = question.Text.Trim();
                question.Clear();
            }
            else
            {
                pending = Conversation.QuickQuestion(quick == example,quote == null ? null : quote.Text);
                heading = quick == example ? "举个例子" : quote == null ? "详细解释" : "解释";
            }
            Run(null);
        }

        void ClearSources()
        {
            if (sources.ContextMenu != null) sources.ContextMenu.IsOpen = false;
            sources.ContextMenu = null;
            sources.Visibility = Visibility.Collapsed;
            sources.ToolTip = null;
        }

        void ShowSources(SearchTurn turn)
        {
            var menu = new ContextMenu { PlacementTarget = sources, Placement = System.Windows.Controls.Primitives.PlacementMode.Top,
                FontFamily = View.FontFamily, FontSize = 13, MaxWidth = 430 };
            int index = 0;
            foreach (WebSource source in turn.Sources)
            {
                var link = source.Link;
                var group = new StackPanel { MaxWidth = 340, Margin = new Thickness(1,4,4,4) };
                group.Children.Add(new TextBlock { Text = "[" + (++index) + "]  " + link.IdnHost, FontSize = 12,
                    Foreground = (System.Windows.Media.Brush)View.Resources["Green"] });
                group.Children.Add(new TextBlock { Text = source.Title, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0,3,0,0) });
                var item = new MenuItem { Header = group, ToolTip = link.AbsoluteUri };
                item.Click += delegate {
                    Uri safe;
                    if (!WebSearch.PublicLink(link.AbsoluteUri,out safe)) return;
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(safe.AbsoluteUri) { UseShellExecute = true }); }
                    catch (Exception) { Error("无法打开链接，请检查默认浏览器。"); }
                };
                menu.Items.Add(item);
            }
            sources.Content = "来源 " + index;
            sources.ToolTip = "搜索词：" + turn.Query;
            sources.ContextMenu = menu;
            sources.Visibility = Visibility.Visible;
        }

        void CloseStream(bool keepText)
        {
            if (delivery == null) return;
            delivery.Close(keepText);
            delivery = null;
        }

        // Context, search phases and completion keep their FIFO order. Completion explicitly
        // drains the text buffer because its timer runs below paint and input priority.
        static void Post(Dispatcher ui, Action callback) { ui.BeginInvoke(callback); }

        void Run(Bitmap cut)
        {
            CloseStream(false);
            var attempt = owner.Start();
            var token = attempt.Token;
            var previousSources = sources.ContextMenu;
            ClearSources();
            transcript.Begin(heading,previousSources,quote);
            web.IsEnabled = false;
            Conversation context = conversation;
            string prompt = pending;
            status.Text = settings.Thinking ? "正在思考…" : "正在解读…";
            waiting.Text = context != null && context.HasAnswer ? "正在回答追问…" : "正在读图…";
            reading.Visibility = heading == null ? Visibility.Visible : Visibility.Collapsed;
            detailed.Visibility = example.Visibility = Visibility.Collapsed;
            reselect.Visibility = Visibility.Collapsed;
            action.Content = "停止";
            action.Visibility = Visibility.Visible;
            copy.IsEnabled = false;
            question.IsEnabled = true;
            if (View.IsActive && !question.IsKeyboardFocused) question.Focus();
            ResetCopy();
            response.Clear();
            RefreshInput();
            Error("");
            Dispatcher ui = View.Dispatcher;
            var stream = delivery = new AnswerStream(ui,Append);
            var turn = new SearchTurn(web.IsChecked == true, phase => Post(ui, () => {
                if (owner.Current(attempt)) status.Text = waiting.Text = phase;
            }),quote != null);
            Task.Run(async delegate {
                string answer = null, error = "";
                try
                {
                    if (cut != null)
                    {
                        using (cut) context = new Conversation(RegionMath.Encode(cut));
                        Post(ui, () => { if (owner.Current(attempt)) conversation = context; });
                    }
                    token.ThrowIfCancellationRequested();
                    answer = await chat.SendAsync(settings,context,prompt,stream.Write,token,turn).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                catch (ChatError e) { error = e.Message; }
                catch (Exception) { error = "无法处理选区，请重新框选。"; }
                finally
                {
                    Post(ui, () => {
                        using (attempt)
                        {
                            if (!owner.Finish(attempt)) return;
                            CloseStream(true);
                            if (answer != null) context.Remember(prompt, answer);
                            bool searched = answer != null && turn.Sources.Count > 0;
                            if (searched) ShowSources(turn);
                            End(searched ? "已联网" : answer != null ? "已回答" : "解读中断", error, answer != null);
                        }
                    });
                }
            });
        }

        void ResetCopy()
        {
            copied = false;
            Get<TextBlock>("CopyText").Text = "复制回答";
            Get<TextBlock>("CopyIcon").Text = "\uE8C8";
            copy.ToolTip = "复制本轮回答原文";
        }

        void Append(string part)
        {
            if (response.Length == 0)
            {
                reading.Visibility = Visibility.Collapsed;
                status.Text = "正在回答…";
                copy.IsEnabled = true;
            }
            if (copied) ResetCopy();
            response.Append(part);
            transcript.Append(part);
        }

        void End(string label, string error, bool success)
        {
            web.IsEnabled = true;
            status.Text = label;
            waiting.Text = conversation == null ? "请按 " + settings.Hotkey + " 重新框选。" : "可以重试，或按 " + settings.Hotkey + " 重新框选。";
            reading.Visibility = response.Length == 0 && heading == null ? Visibility.Visible : Visibility.Collapsed;
            reselect.Visibility = Visibility.Visible;
            action.Content = "重试";
            action.Visibility = success || conversation == null ? Visibility.Collapsed : Visibility.Visible;
            transcript.Finish(response.ToString(),success);
            detailed.Visibility = example.Visibility = success ? Visibility.Visible : Visibility.Collapsed;
            UpdateQuickActions();
            question.IsEnabled = conversation != null && conversation.HasAnswer;
            RefreshInput();
            if (question.IsEnabled && !question.IsKeyboardFocused && View.IsActive && !output.IsKeyboardFocusWithin && output.Selection.IsEmpty) question.Focus();
            Error(error);
        }
    }
}
