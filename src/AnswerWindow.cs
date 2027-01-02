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
using Media = System.Windows.Media;
using Path = System.Windows.Shapes.Path;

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
        readonly Button copy, action, send, reselect, sources, detailed, example, attach;
        readonly CheckBox web, withoutHistory;
        readonly FrameworkElement reading;
        readonly StringBuilder response = new StringBuilder();
        AnswerStream delivery;
        SearchTurn activeTurn;
        Task<Conversation> conversation;
        string pending = Conversation.Intro;
        string heading;
        AnswerQuote quote, draftQuote;
        bool selectionError, selectionActions, copied, restoredQuestion, quickRequest;
        string turnError="";
        bool canRestart, contextRejected;

        bool HasImage { get { return conversation != null && !conversation.IsFaulted; } }

        public AnswerWindow(Settings options, Chat client, Action openSettings, Action selectAgain = null,
                            bool? smartSearch = null, Action<string> copyText = null) : base("Answer")
        {
            settings = options;
            chat = client;
            output = Get<RichTextBox>("Output");
            transcript = new AnswerTranscript(output,ButtonNamed("Latest"),(Media.Brush)View.Resources["Green"]);
            question = Get<TextBox>("Question");
            web = Get<CheckBox>("Web");
            web.IsChecked = smartSearch ?? options.SmartSearch;
            web.Click += delegate { if (question.IsEnabled) question.Focus(); };
            sources = ButtonNamed("Sources");
            sources.Click += delegate { if (sources.ContextMenu != null) sources.ContextMenu.IsOpen = true; };
            status = Get<TextBlock>("Status");
            Get<DockPanel>("DragBar").SizeChanged += (s,e) => {
                if (e.WidthChanged) FitHeader(e.NewSize.Width);
            };
            waiting = Get<TextBlock>("Waiting");
            reading = Get<FrameworkElement>("Reading");
            copy = ButtonNamed("Copy");
            action = ButtonNamed("Action");
            withoutHistory=Get<CheckBox>("WithoutHistory");
            withoutHistory.Checked += delegate { RefreshRecovery(); };
            withoutHistory.Unchecked += delegate { RefreshRecovery(); };
            reselect = ButtonNamed("Reselect");
            reselect.ToolTip = "结束对话，重新框选 (" + settings.Hotkey + ")";
            reselect.Click += delegate { View.Close(); if (selectAgain != null) selectAgain(); };
            send = ButtonNamed("Send");
            detailed = ButtonNamed("Detailed");
            example = ButtonNamed("Example");
            attach = ButtonNamed("Quote");
            // A double click must not repeat a quick action or turn Stop into Retry.
            foreach (var quick in new[] { detailed, example, action })
            {
                quick.PreviewMouseLeftButtonDown += (s,e) => { if (e.ClickCount > 1) e.Handled = true; };
                quick.PreviewKeyDown += (s,e) => { if (e.IsRepeat && (e.Key==Key.Enter || e.Key==Key.Space)) e.Handled=true; };
            }
            detailed.Click += delegate { Ask(detailed); };
            example.Click += delegate { Ask(example); };
            attach.Click += delegate {
                if (owner.Busy || !HasImage || !transcript.CanQuoteSelection) return;
                var selected = ReadSelection();
                if (selected==null) return;
                SetDraftQuote(selected);
                output.Selection.Select(output.Selection.End,output.Selection.End);
                question.Focus();
            };
            ButtonNamed("RemoveQuote").Click += delegate { SetDraftQuote(null); question.Focus(); };
            output.SelectionChanged += delegate { UpdateQuickActions(); };
            DataObject.AddCopyingHandler(output,(s,e)=>{
                if (e.IsDragDrop || output.Selection.IsEmpty) return;
                string text=AnswerQuote.CopyWithFormulas(output.Selection);
                if (text==null) return;
                e.DataObject.SetData(DataFormats.UnicodeText,text);
                e.DataObject.SetData(DataFormats.Text,text);
            });
            Get<DockPanel>("Tools").SizeChanged += (s,e) => {
                if (e.WidthChanged) FitTools(e.NewSize.Width);
            };
            copy.IsEnabled = false;
            Button pin = ButtonNamed("Pin");
            pin.Click += delegate {
                View.Topmost = !View.Topmost;
                if (Preview != null) Preview.TopMost = View.Topmost;
                var mark = Get<Path>("PinMark");
                mark.RenderTransform = new Media.RotateTransform(View.Topmost ? 0 : 38);
                mark.Fill = View.Topmost ? (Media.Brush)View.Resources["Green"] : Media.Brushes.Transparent;
                pin.ToolTip = View.Topmost ? "取消浮图和回答窗置顶" : "浮图和回答窗一起置顶";
                AutomationProperties.SetName(pin,pin.ToolTip.ToString());
                if (View.Topmost) pin.Background = (Media.Brush)View.Resources["Soft"];
                else pin.ClearValue(Control.BackgroundProperty);
            };
            ButtonNamed("Settings").Click += delegate { View.Close(); openSettings(); };
            View.Closed += delegate {
                CloseStream(false);
                owner.Stop();
                ClearSources();
                activeTurn = null;
                conversation = null;
                quote = null;
                SetDraftQuote(null);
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
                    Get<Path>("CopyIcon").Data = (Media.Geometry)View.Resources["CopiedMark"];
                    copy.ToolTip = "已复制";
                }
                catch (Exception) { Error("剪贴板正忙，请再试一次。"); }
            };
            action.Click += delegate {
                if (action.Visibility != Visibility.Visible || !action.IsEnabled) return;
                if (owner.Busy)
                {
                    CloseStream(true);
                    owner.Stop();
                    End("已停止",response.Length==0 ? "" : "回答不完整。可以重试，也可以换个问题。",false,true);
                }
                else if (HasImage)
                {
                    // Only remove a prefill that the reader has not touched. A custom draft
                    // neither replaces the retried prompt nor gets sent with it.
                    if (restoredQuestion) { question.Clear(); SetDraftQuote(null); }
                    Run();
                }
            };
            send.Click += delegate { Ask(); };
            question.TextChanged += delegate { restoredQuestion=false; RefreshInput(); };
            question.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Enter) { e.Handled = true; if (!e.IsRepeat) Ask(); }
            };
        }

        public void Begin(Bitmap cut, string initial = Conversation.Intro)
        {
            quickRequest = false;
            pending = initial;
            heading = initial == Conversation.Intro ? null : initial;
            // Encoding belongs to this selection, not the first network attempt. An immediate
            // stop and manual retry can share this work without re-reading the screen.
            conversation = Task.Run(() => { using (cut) return new Conversation(RegionMath.Encode(cut)); });
            Run();
        }

        void RefreshInput()
        {
            send.IsEnabled = !owner.Busy && HasImage && !string.IsNullOrWhiteSpace(question.Text);
            var hint = Get<TextBlock>("Placeholder");
            hint.Text = draftQuote!=null ? "针对引用内容提问…" : owner.Busy ? "可先写下追问…" :
                StartFresh ? "用原图提个新问题…" :
                action.Visibility==Visibility.Visible ? "换个问题，或点重试…" : "继续追问…";
            hint.Visibility = question.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        bool StartFresh { get { return canRestart && withoutHistory.IsChecked==true; } }

        void RefreshRecovery()
        {
            if (owner.Busy) return;
            // An unquoted shortcut refers to the preceding answer. Its wording must
            // never be silently changed or sent without that answer.
            bool needsQuestion=StartFresh && quickRequest && quote==null;
            action.IsEnabled=!needsQuestion;
            action.ToolTip=needsQuestion ? "关闭「不带上文」可按原问题重试" : "重新发送原问题，保留输入框里的草稿";
            if (!selectionError)
            {
                if (needsQuestion) Error("请写下新问题再发送。",true);
                else if (StartFresh && contextRejected) Error("将用原图开始新对话。",true);
                else Error(turnError);
            }
            RefreshInput();
        }

        void SetStatus(string text)
        {
            status.Text = text;
            FitHeader(Get<DockPanel>("DragBar").ActualWidth);
        }

        void FitHeader(double width)
        {
            // The source and jump buttons can both appear when a short work area forces
            // the window below its normal minimum width. Preserve the status first.
            double spare = width - (30 + status.Text.Length * status.FontSize);
            Get<ContentControl>("BrandMark").Visibility = spare>=36 ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("Brand").Visibility = spare>=81 ? Visibility.Visible : Visibility.Collapsed;
        }

        void FitTools(double width)
        {
            bool selecting = attach.Visibility==Visibility.Visible;
            Get<TextBlock>("CopyText").Visibility = Get<TextBlock>("ReselectText").Visibility =
                width < (selecting ? 470 : 394) ? Visibility.Collapsed : Visibility.Visible;
            Get<FrameworkElement>("DetailedGlyph").Visibility = Get<FrameworkElement>("ExampleGlyph").Visibility =
                Get<FrameworkElement>("QuoteGlyph").Visibility = selecting && width<346 ? Visibility.Collapsed : Visibility.Visible;
        }

        AnswerQuote ReadSelection()
        {
            var selected = new AnswerQuote(output.Selection,question.MaxLength);
            if (selected.Text.Length>0 && selected.Text.Length<=question.MaxLength) return selected;
            selectionError = true;
            Error(selected.Text.Length == 0 ? "请选择要追问的文字。" : "请选中不超过 " + question.MaxLength + " 个字符再追问。");
            return null;
        }

        // The draft is independent of both the current selection and the snapshot held for Retry.
        void SetDraftQuote(AnswerQuote value)
        {
            if (draftQuote==value) return;
            restoredQuestion = false;
            draftQuote = value;
            var preview = Get<TextBlock>("QuotePreview");
            preview.Inlines.Clear();
            if (value!=null) value.AddPreview(preview.Inlines,preview.FontSize);
            Get<Border>("QuoteDraft").Visibility = value==null ? Visibility.Collapsed : Visibility.Visible;
            RefreshInput();
        }

        void UpdateQuickActions()
        {
            if (selectionError) { selectionError=false; RefreshRecovery(); }
            bool selected = !output.Selection.IsEmpty;
            var visibility = !owner.Busy && HasImage && transcript.CanQuoteSelection ? Visibility.Visible : Visibility.Collapsed;
            if (attach.Visibility!=visibility)
            {
                attach.Visibility=visibility;
                FitTools(Get<DockPanel>("Tools").ActualWidth);
            }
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
            if (owner.Busy || !HasImage) return;
            if (quick == null ? !send.IsEnabled : quick.Visibility != Visibility.Visible) return;
            if (quick == null)
            {
                quote = draftQuote;
                heading = question.Text.Trim();
                pending = quote==null ? heading : Conversation.QuotedQuestion(heading,quote.Text);
                SetDraftQuote(null);
                question.Clear();
            }
            else
            {
                AnswerQuote selected = null;
                if (!output.Selection.IsEmpty && (selected=ReadSelection())==null) return;
                quote = selected;
                pending = Conversation.QuickQuestion(quick == example,quote == null ? null : quote.Text);
                heading = quick == example ? "举个例子" : quote == null ? "详细解释" : "解释";
            }
            quickRequest = quick != null;
            Run();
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
                    Foreground = (Media.Brush)View.Resources["Green"] });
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

        // Search phases and completion keep their FIFO order. Completion explicitly
        // drains the text buffer because its timer runs below paint and input priority.
        static void Post(Dispatcher ui, Action callback) { ui.BeginInvoke(callback); }

        void Run()
        {
            CloseStream(false);
            var attempt = owner.Start();
            turnError="";
            contextRejected=false;
            selectionError=false;
            var token = attempt.Token;
            var previousSources = sources.ContextMenu;
            ClearSources();
            bool fresh=StartFresh;
            withoutHistory.Visibility=Visibility.Collapsed;
            transcript.Begin(heading,previousSources,quote,!quickRequest,fresh);
            web.IsEnabled = false;
            var source = conversation;
            string prompt = pending;
            Get<Border>("StatusBadge").Tag = null;
            SetStatus(settings.Thinking ? "正在思考…" : "正在解读…");
            waiting.Text = heading == null ? "正在读图…" : "正在回答…";
            reading.Visibility = heading == null ? Visibility.Visible : Visibility.Collapsed;
            detailed.Visibility = example.Visibility = attach.Visibility = Visibility.Collapsed;
            reselect.Visibility = Visibility.Collapsed;
            action.Content = "停止";
            action.IsEnabled=true;
            action.ToolTip = "停止生成，保留已收到的内容";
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
            // Check the literal selection as well as the outgoing prompt: JSON escaping
            // can replace whitespace in a name/value pair with a backslash sequence.
            bool allowSearch=web.IsChecked==true && (quote==null || !WebSearch.ContainsPrivateData(quote.Text));
            var turn = activeTurn = new SearchTurn(allowSearch, phase => Post(ui, () => {
                if (owner.Current(attempt)) { waiting.Text=phase; SetStatus(phase); }
            }),quote==null ? null : quickRequest ? "" : heading);
            Task.Run(async delegate {
                string answer = null, error = "";
                Conversation context = null;
                bool contextLimit=false;
                try
                {
                    context = await source.ConfigureAwait(false);
                    token.ThrowIfCancellationRequested();
                    if (fresh) context=context.SameImage();
                    answer = await chat.SendAsync(settings,context,prompt,stream.Write,token,turn).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { }
                catch (ChatError e) { error = e.Message; contextLimit=e.ContextLimit; }
                catch (Exception) { error = "无法处理选区，请重新框选。"; }
                finally
                {
                    Post(ui, () => {
                        using (attempt)
                        {
                            if (!owner.Finish(attempt))
                            {
                                // A stop during encoding can leave the retry controls visible
                                // for an image that later failed to encode. Never affect a new turn.
                                if (source.IsFaulted && source==conversation && !owner.Busy) End("无法读图",error,false);
                                return;
                            }
                            CloseStream(true);
                            if (answer != null)
                            {
                                context.Remember(prompt,answer);
                                // Keep the previous context available until the new turn succeeds.
                                if (fresh) conversation=Task.FromResult(context);
                                canRestart=false;
                                withoutHistory.IsChecked=false;
                            }
                            else if (contextLimit && context.HasHistory)
                            {
                                canRestart=contextRejected=true;
                                error="对话已超出长度限制。";
                            }
                            bool searched = turn.Sources.Count > 0;
                            if (searched && answer==null) error=contextRejected ? "已查到来源，对话过长。" : "已找到来源，未完成汇总。"+error;
                            End(answer==null ? "回答中断" : searched ? "已联网" : "已回答",error,answer!=null);
                        }
                    });
                }
            });
        }

        void ResetCopy(bool partial = false)
        {
            copied = false;
            string label = partial ? "复制片段" : "复制回答";
            Get<TextBlock>("CopyText").Text = label;
            AutomationProperties.SetName(copy,label);
            Get<Path>("CopyIcon").Data = (Media.Geometry)View.Resources["CopyMark"];
            copy.ToolTip = partial ? "仅复制已收到的部分回答" : "复制本轮回答原文";
        }

        void Append(string part)
        {
            if (response.Length == 0)
            {
                reading.Visibility = Visibility.Collapsed;
                SetStatus("正在回答…");
                copy.IsEnabled = true;
            }
            if (copied) ResetCopy();
            response.Append(part);
            transcript.Append(part);
        }

        void End(string label, string error, bool success, bool stopped = false)
        {
            turnError=error;
            if (activeTurn!=null && activeTurn.Sources.Count>0) ShowSources(activeTurn);
            activeTurn = null;
            web.IsEnabled = true;
            Get<Border>("StatusBadge").Tag = success ? "Ready" : stopped ? "Stopped" : "Error";
            SetStatus(label);
            waiting.Text = HasImage ? "已保留选区，可重试或换个问题。" : "请按 " + settings.Hotkey + " 重新框选。";
            reading.Visibility = response.Length == 0 && heading == null ? Visibility.Visible : Visibility.Collapsed;
            reselect.Visibility = Visibility.Visible;
            action.Content = "重试";
            withoutHistory.Visibility=canRestart ? Visibility.Visible : Visibility.Collapsed;
            action.Visibility = success || !HasImage ? Visibility.Collapsed : Visibility.Visible;
            if (!success && response.Length>0) ResetCopy(true);
            transcript.Finish(response.ToString(),success);
            detailed.Visibility = example.Visibility = success ? Visibility.Visible : Visibility.Collapsed;
            UpdateQuickActions();
            question.IsEnabled = HasImage;
            if (!success && HasImage && !quickRequest && question.Text.Length==0 && draftQuote==null && heading!=null)
            {
                question.Text = heading;
                question.CaretIndex = heading.Length;
                SetDraftQuote(quote);
                restoredQuestion = true;
            }
            RefreshRecovery();
            // Finishing a request must not turn an Enter intended for a still-active
            // button (for example Pin) into an unexpected submission of a draft.
            if (question.IsEnabled && View.IsActive && output.Selection.IsEmpty &&
                (!View.IsKeyboardFocusWithin || View.IsKeyboardFocused || action.IsKeyboardFocused)) question.Focus();
        }
    }
}
