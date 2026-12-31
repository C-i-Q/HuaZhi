using System;
using System.Drawing;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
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
        readonly TextBox question;
        readonly TextBlock status, waiting;
        readonly Button copy, action, send, reselect, sources, detailed, example;
        readonly CheckBox web;
        readonly FrameworkElement reading;
        readonly StringBuilder response = new StringBuilder();
        Conversation conversation;
        string pending = Conversation.Intro;

        public AnswerWindow(Settings options, Chat client, Action openSettings, Action selectAgain = null,
                            bool? smartSearch = null) : base("Answer")
        {
            settings = options;
            chat = client;
            output = Get<RichTextBox>("Output");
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
            detailed.Click += delegate { Ask("请结合原选区详细解释刚才的回答。分步说明关键依据和中间过程，着重讲清容易卡住的地方。", "详细解释"); };
            example.Click += delegate { Ask("请围绕刚才的回答举一个具体的例子。把例子里的每一步和选区中的关键点对应起来，说明最后的结果。", "举个例子"); };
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
                owner.Stop();
                ClearSources();
                conversation = null;
                response.Clear();
                output.Document.Blocks.Clear();
                question.Clear();
            };
            copy.Click += delegate {
                try {
                    Clipboard.SetText(response.ToString());
                    Get<TextBlock>("CopyText").Text = "已复制";
                    Get<TextBlock>("CopyIcon").Text = "\uE73E";
                    copy.ToolTip = "已复制";
                }
                catch (Exception) { Error("剪贴板正忙，请再试一次。"); }
            };
            action.Click += delegate {
                if (owner.Busy) { owner.Stop(); End("已停止", "", false); }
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
            if (pending != Conversation.Intro) ShowQuestion();
            Run(cut);
        }

        void RefreshInput()
        {
            send.IsEnabled = !owner.Busy && conversation != null && conversation.HasAnswer && !string.IsNullOrWhiteSpace(question.Text);
            var hint = Get<TextBlock>("Placeholder");
            hint.Text = owner.Busy ? "可先写下追问…" : "继续追问…";
            hint.Visibility = question.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void Ask(string preset = null, string title = null)
        {
            if (owner.Busy || conversation == null || !conversation.HasAnswer) return;
            if (preset == null ? !send.IsEnabled : detailed.Visibility != Visibility.Visible) return;
            pending = preset ?? question.Text.Trim();
            if (preset == null) question.Clear();
            ShowQuestion(title);
            Run(null);
        }

        void ShowQuestion(string title = null)
        {
            var topic = Get<TextBlock>("Topic");
            topic.Text = title ?? pending;
            topic.ToolTip = pending;
            Get<FrameworkElement>("TopicBox").Visibility = Visibility.Visible;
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

        // Keep token delivery and completion in FIFO order on the same Dispatcher priority.
        static void Post(Dispatcher ui, Action callback) { ui.BeginInvoke(callback); }

        void Run(Bitmap cut)
        {
            var attempt = owner.Start();
            var token = attempt.Token;
            ClearSources();
            web.IsEnabled = false;
            Conversation context = conversation;
            string prompt = pending;
            status.Text = settings.Thinking ? "正在思考…" : "正在解读…";
            waiting.Text = context != null && context.HasAnswer ? "正在回答追问…" : "正在读图…";
            reading.Visibility = Visibility.Visible;
            detailed.Visibility = example.Visibility = Visibility.Collapsed;
            reselect.Visibility = Visibility.Collapsed;
            action.Content = "停止";
            action.Visibility = Visibility.Visible;
            copy.IsEnabled = false;
            question.IsEnabled = true;
            if (View.IsActive && !question.IsKeyboardFocused) question.Focus();
            Get<TextBlock>("CopyText").Text = "复制回答";
            Get<TextBlock>("CopyIcon").Text = "\uE8C8";
            copy.ToolTip = "复制回答";
            response.Clear();
            output.Document.Blocks.Clear();
            RefreshInput();
            Error("");
            Dispatcher ui = View.Dispatcher;
            var turn = new SearchTurn(web.IsChecked == true, phase => Post(ui, () => {
                if (owner.Current(attempt)) status.Text = waiting.Text = phase;
            }));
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
                    answer = await chat.SendAsync(settings, context, prompt, part => {
                        Post(ui, () => { if (owner.Current(attempt)) Append(part); });
                    }, token, turn).ConfigureAwait(false);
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
                            if (answer != null) context.Remember(prompt, answer);
                            bool searched = answer != null && turn.Sources.Count > 0;
                            if (searched) ShowSources(turn);
                            End(searched ? "已联网" : answer != null ? "已回答" : "解读中断", error, answer != null);
                        }
                    });
                }
            });
        }

        void Append(string part)
        {
            reading.Visibility = Visibility.Collapsed;
            status.Text = "正在回答…";
            response.Append(part);
            output.AppendText(part);
            copy.IsEnabled = true;
        }

        void End(string label, string error, bool success)
        {
            web.IsEnabled = true;
            status.Text = label;
            waiting.Text = conversation == null ? "请按 " + settings.Hotkey + " 重新框选。" : "可以重试，或按 " + settings.Hotkey + " 重新框选。";
            reading.Visibility = response.Length > 0 ? Visibility.Collapsed : Visibility.Visible;
            reselect.Visibility = Visibility.Visible;
            action.Content = "重试";
            action.Visibility = success || conversation == null ? Visibility.Collapsed : Visibility.Visible;
            if (response.Length > 0) AnswerText.Render(output.Document, response.ToString());
            detailed.Visibility = example.Visibility = success ? Visibility.Visible : Visibility.Collapsed;
            question.IsEnabled = conversation != null && conversation.HasAnswer;
            RefreshInput();
            if (question.IsEnabled && !question.IsKeyboardFocused && View.IsActive && output.Selection.IsEmpty) question.Focus();
            Error(error);
        }
    }
}
