using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Rect = System.Windows.Rect;
using Point = System.Drawing.Point;
using Size = System.Windows.Size;
using Button = System.Windows.Controls.Button;
using Media = System.Windows.Media;

namespace HuaZhi
{
    static partial class Checks
    {
        const string Example = "**FIFO 就是先进先出。**\n先提交的文件，打印机会先处理。";

        static void TestCancelRejectsLateCallbacks()
        {
            var owner = new RequestOwner();
            using (var old = owner.Start())
            {
                bool acceptedDuringCancel = true;
                old.Token.Register(() => acceptedDuringCancel = owner.Current(old));
                owner.Stop();
                Equal(false, acceptedDuringCancel);
                using (var next = owner.Start())
                {
                    Equal(false, owner.Finish(old));
                    Equal(true, owner.Current(next));
                    Equal(true, owner.Finish(next));
                    Equal(false, owner.Current(next));
                }
            }
        }

        static void TestDragCancelAndCommitOnce()
        {
            var drag = new Drag(new Rectangle(-500, -200, 1000, 700));
            drag.Begin(new Point(-30, -30));
            drag.Cancel();
            Equal(Rectangle.Empty, drag.End(new Point(50, 50)));
            drag.Begin(new Point(50, 40));
            Equal(new Rectangle(-30, -30, 80, 70), drag.End(new Point(-30, -30)));
            Equal(Rectangle.Empty, drag.End(new Point(50, 50)));
            Equal(false, Selection.Allowed(new Rectangle(0, 0, 28000, 9000)));
            Equal(true, Selection.Allowed(new Rectangle(-3840, 0, 7680, 2160)));
        }

        static void TestOverlayOnlyShadesOutsideAndLeavesSourceClean()
        {
            var selected = new Rectangle(41, 52, 140, 100);
            using (var source = new Bitmap(240, 200))
            using (var target = new Bitmap(240, 200))
            using (var ink = Graphics.FromImage(target))
            {
                using (var g = Graphics.FromImage(source)) g.Clear(Color.White);
                OverlayArt.Draw(ink, source, new Rectangle(0, 0, 240, 200), selected, 1.5f);
                Equal(Color.White.ToArgb(), target.GetPixel(65, 75).ToArgb());
                Equal(true, target.GetPixel(12, 20).R < 220);
                Equal(true, target.GetPixel(97, 52).G > target.GetPixel(97, 52).R);
                Equal(true, target.GetPixel(41, 52).G < 220);
                Equal(Color.White.ToArgb(), source.GetPixel(41, 52).ToArgb());
                Equal(Color.White.ToArgb(), source.GetPixel(12, 20).ToArgb());
            }
        }

        static void TestOverlayKeepsPageLegibleAndBorderFine()
        {
            using (var source = new Bitmap(320, 180))
            using (var result = new Bitmap(320, 180))
            using (var ink = Graphics.FromImage(result))
            {
                using (var g = Graphics.FromImage(source)) g.Clear(Color.White);
                var extent = new Rectangle(0, 0, 320, 180);
                OverlayArt.Draw(ink, source, extent, Rectangle.Empty, 1.5f);
                var paper = result.GetPixel(12, 16);
                Equal(true, paper.R >= 200 && paper.R < 235 && paper.B - paper.R <= 8);
                OverlayArt.Draw(ink, source, extent, new Rectangle(35, 40, 190, 99), 1.5f);
                Equal(paper.ToArgb(), result.GetPixel(120, 37).ToArgb());
                Equal(Color.White.ToArgb(), result.GetPixel(120, 43).ToArgb());
                Equal(true, result.GetPixel(120,40).G > result.GetPixel(120,40).R + 30);
            }
        }

        static void TestDragUpdatesMatchCleanRedrawAfterShrinkingAndReversing()
        {
            var extent = new Rectangle(0,0,360,230);
            using (var source = new Bitmap(extent.Width, extent.Height))
            using (var actual = new Bitmap(extent.Width, extent.Height))
            using (var full = new Bitmap(extent.Width, extent.Height))
            using (var delta = Graphics.FromImage(actual))
            using (var clean = Graphics.FromImage(full))
            {
                using (var bg = Graphics.FromImage(source)) bg.Clear(Color.AliceBlue);
                Rectangle old = Rectangle.Empty;
                OverlayArt.Draw(delta, source, extent, old, 1.5f);
                foreach (var next in new[] { new Rectangle(82,45,264,169), new Rectangle(82,45,164,116),
                    new Rectangle(2,7,80,38), new Rectangle(82,45,8,8), Rectangle.Empty })
                {
                    using (var changed = OverlayArt.Changed(old, next, 1.5f))
                    {
                        if (old.Width == 264) Equal(false, changed.IsVisible(150,100));
                        delta.SetClip(changed, System.Drawing.Drawing2D.CombineMode.Replace);
                        OverlayArt.Draw(delta, source, extent, next, 1.5f);
                    }
                    OverlayArt.Draw(clean, source, extent, next, 1.5f);
                    for (int y = 0; y < extent.Height; y += 2)
                    for (int x = 0; x < extent.Width; x += 2)
                        Equal(full.GetPixel(x,y).ToArgb(), actual.GetPixel(x,y).ToArgb());
                    old = next;
                }
            }
        }

        static void TestRegistrationRollbackOnConflictOrSaveFailure()
        {
            using (var first = new Hotkeys())
            using (var other = new Hotkeys())
            {
                string one = "Ctrl + Alt + Shift + F7", two = "Ctrl + Alt + Shift + F8";
                first.Apply(one, () => {});
                other.Apply(two, () => {});
                Throws<InvalidOperationException>(() => first.Apply(two, () => { throw new Exception(); }));
                Equal(one, first.Active);
                Throws<IOException>(() => first.Apply("Ctrl + Alt + Shift + F9", () => { throw new IOException(); }));
                Equal(one, first.Active);
                other.Apply("Ctrl + Alt + Shift + F9", () => {});
                Throws<InvalidOperationException>(() => other.Apply(one, () => {}));
            }
        }

        static void TestTrayRequiresConfiguredKeyAndRejectsNestedSelection()
        {
            var state = new TrayState();
            Equal(false, state.BeginSelection(new Settings()));
            Equal(true, state.BeginSelection(Config()));
            Equal(false, state.BeginSelection(Config()));
            state.EndSelection();
            Equal(true, state.BeginSelection(Config()));
        }

        static void TestHotkeyAndSecondLaunchAreDistinct()
        {
            using (var target = new Hotkeys())
            {
                int asked = 0, activation = 0;
                target.Triggered += () => asked++;
                target.OpenRequested += () => activation++;
                target.Apply("Ctrl + Alt + Shift + F9", () => {});
                Hotkeys.OpenExisting();
                PumpUntil(() => activation == 1);
                Equal(0, asked);
            }
        }

        static T Field<T>(Window window, string id) where T : class { return (T)window.FindName(id); }

        static void TestPromptBeforeAnyUploadAndCancelReleasesSelection()
        {
            var cut = new Bitmap(20, 40);
            int calls = 0;
            var window = new QuestionWindow(cut, (image, q, kept, web) => calls++).View;
            var root = Layout(window, window.Width, window.Height);
            Equal(true, root.ActualHeight <= 64);
            Equal(null, window.FindName("Output"));
            var input = Field<TextBox>(window, "Input");
            Equal("", input.Text);
            Equal(false, input.AcceptsReturn);
            input.Text = "问题还没写完";
            Equal(0, calls);
            window.Close();
            Equal(0, calls);
            Throws<ArgumentException>(() => cut.GetPixel(0,0));
        }

        static void TestPromptSubmitsOnceBlankOrCustom()
        {
            foreach (string input in new[] { "", "   ", "  举个例子可以吗？  " })
            {
                string submitted = null;
                int count = 0;
                var prompt = new QuestionWindow(new Bitmap(15, 15), (cut, question, kept, web) => {
                    using (cut) Equal(15, cut.Width);
                    count++;
                    submitted = question;
                });
                var field = Field<TextBox>(prompt.View, "Input");
                field.Text = input;
                Equal(0, count);
                var send = Field<Button>(prompt.View, "Submit");
                send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Equal(1, count);
                Equal(input.Trim().Length == 0 ? Conversation.Intro : "举个例子可以吗？", submitted);
            }
        }

        static void TestTypedQuestionIsFirstPromptAndStaysInContext()
        {
            const string custom = "举个排队的例子";
            var http = new EndpointStub();
            using (var chat = new Chat(http))
            {
                AnswerWindow result = null;
                var prompt = new QuestionWindow(new Bitmap(42, 40), (cut, q, kept, web) => {
                    result = new AnswerWindow(Config(), chat, () => {});
                    result.Begin(cut, q);
                });
                Field<TextBox>(prompt.View, "Input").Text = custom;
                Equal(0, http.Calls);
                Equal(null, result);
                Field<Button>(prompt.View,"Submit").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var followUp = Field<TextBox>(result.View, "Question");
                WaitForAnswer(result.View);
                Equal(true, http.Request.Contains(custom));
                Equal(false, http.Request.Contains(Conversation.Intro));
                Equal(true, TranscriptText(result.View).TrimStart().StartsWith(custom,StringComparison.Ordinal));
                followUp.Text = "再简短一些";
                Field<Button>(result.View,"Send").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForAnswer(result.View);
                Equal(2, http.Request.Split(new[] { custom }, StringSplitOptions.None).Length);
                Equal(true, http.Request.Contains("再简短一些"));
                Equal(false, http.Request.Contains(Conversation.Intro));
                result.View.Close();
            }
        }

        static void TestSavedKeyMaskOnlyAppliesToOriginalService()
        {
            bool saved = false;
            Window w = new SettingsWindow(Config(), s => saved = true).View;
            Equal("", Field<PasswordBox>(w, "Password").Password);
            var mask = Field<TextBlock>(w,"KeyMask");
            Equal(true,mask != null && mask.Visibility == Visibility.Visible && mask.Text.Length > 0 && mask.Text.Trim('●') == "");
            Field<TextBox>(w, "Address").Text = "https://elsewhere.invalid/v1";
            Equal(Visibility.Collapsed,mask.Visibility);
            Equal(Visibility.Visible,Field<TextBlock>(w,"KeyHint").Visibility);
            Equal("", Field<PasswordBox>(w, "Password").Password);
            Field<TextBox>(w,"Model").Text="new-model";
            Field<Button>(w, "Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Equal(false, saved);
            Equal(true, Field<TextBlock>(w, "Error").Text.Length > 0);
            Field<TextBox>(w,"Address").Text=Service;
            Equal(Visibility.Visible,mask.Visibility);
            Field<PasswordBox>(w,"Password").Password="replacement";
            Equal(Visibility.Collapsed,mask.Visibility);
            w.Close();
        }

        static void TestFreshSetupRequiresManualConnectionFields()
        {
            Settings saved = null;
            var window = new SettingsWindow(new Settings(), value => saved = value).View;
            Equal("", Field<TextBox>(window,"Address").Text);
            Equal("", Field<TextBox>(window,"Model").Text);
            Equal("", Field<PasswordBox>(window,"Password").Password);
            Equal(false, Field<CheckBox>(window,"Think").IsChecked == true);
            Field<Button>(window,"Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Equal(null,saved);
            Field<TextBox>(window,"Address").Text = Service;
            Field<TextBox>(window,"Model").Text = "demo-vision";
            Field<PasswordBox>(window,"Password").Password = Fake;
            Field<Button>(window,"Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Equal(false, saved.Thinking);
            Equal(Service,saved.Address);
            Equal("demo-vision",saved.Model);
            Equal(Fake,saved.ResolveKey());
        }

        static void TestSavedSettingsShowEditableAddressAndModelWithoutExposingKey()
        {
            Settings saved = null;
            var initial = Config().Edit(Service,"private-model","Ctrl+Alt+Q",true,"");
            var w = new SettingsWindow(initial, value => saved = value).View;
            Equal(Service,Field<TextBox>(w,"Address").Text);
            Equal("private-model",Field<TextBox>(w,"Model").Text);
            Equal("",Field<PasswordBox>(w,"Password").Password);
            foreach (string id in new[] { "AddressHint", "ModelHint", "KeyHint" })
                Equal(Visibility.Collapsed,Field<TextBlock>(w,id).Visibility);
            Equal(true, Field<CheckBox>(w,"Think").IsChecked == true);
            Field<Button>(w,"Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Equal(initial.Address,saved.Address);
            Equal(initial.Model,saved.Model);
            Equal(initial.Hotkey,saved.Hotkey);
            Equal(true,saved.Thinking);
            Equal(Fake,saved.ResolveKey());
        }

        static void TestChangedServiceRequiresModelAndKeyAndResetsThinking()
        {
            Settings saved = null;
            var w = new SettingsWindow(Config().Edit(Service,"private-model","Alt+Q",true,""), value => saved = value).View;
            Field<TextBox>(w,"Address").Text = "https://other.invalid/v1";
            Equal(false, Field<CheckBox>(w,"Think").IsChecked == true);
            Field<PasswordBox>(w,"Password").Password = "replacement";
            Field<Button>(w,"Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Equal(null,saved);
            Field<TextBox>(w,"Model").Text = "vision-next";
            Field<Button>(w,"Save").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Equal("vision-next",saved.Model);
            Equal("replacement",saved.ResolveKey());
            Equal("https://other.invalid/v1",saved.Address);
        }

        static void TestShortSettingsErrorStillAllowsEditAndSave()
        {
            var w = new SettingsWindow(Config(), s => { throw new IOException(); }).View;
            Field<Expander>(w, "Advanced").IsExpanded = true;
            var save = Field<Button>(w, "Save");
            save.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var root = Layout(w, 320, 340);
            Equal(Visibility.Visible, Field<TextBlock>(w, "Error").Visibility);
            Equal(true, Field<ScrollViewer>(w, "Scroller").ViewportHeight >= 80);
            Equal(true, save.TranslatePoint(new System.Windows.Point(0,save.ActualHeight), root).Y <= 340);
            w.Close();
        }

        static void TestStopAndRetryDoesNotLeaveStaleStatus()
        {
            var slow = new PendingRead();
            var http = new EndpointStub { Reply = n => n == 1 ? new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK) {
                Content = new System.Net.Http.StreamContent(slow) } : StreamResult(Good) };
            using (var chat = new Chat(http))
            {
                var answer = new AnswerWindow(Config(), chat, () => {});
                var window = answer.View;
                var button = Field<Button>(window, "Action");
                answer.Begin(new Bitmap(45,30));
                PumpUntil(() => slow.Started.IsSet);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Equal("已停止", Field<TextBlock>(window, "Status").Text);
                button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Equal(false, Field<TextBlock>(window, "Status").Text.Contains("停止"));
                WaitForAnswer(window);
                Equal(Visibility.Collapsed, Field<FrameworkElement>(window,"Reading").Visibility);
                Equal(Visibility.Collapsed, Field<TextBlock>(window,"Error").Visibility);
                Equal(2, http.Calls);
                window.Close();
            }
        }

        static void TestAnswerFormatsOnlySafeText()
        {
            var doc = new FlowDocument();
            AnswerText.Render(doc, "## 要点\n**清晰**、`code`\n```csharp\nint x = 3;\n```\n<img src='https://invalid/'>");
            string text = new TextRange(doc.ContentStart, doc.ContentEnd).Text;
            Equal(true, text.Contains("清晰、code"));
            Equal(true, text.Contains("int x = 3;"));
            Equal(true, text.Contains("<img src="));
            Equal(false, text.Contains("**"));
            Equal(false, text.Contains("```"));
            Equal(true, doc.Blocks.OfType<Paragraph>().Any(p => p.FontFamily.Source.Contains("Consolas")));
        }

        static FrameworkElement Layout(Window w, double width, double height)
        {
            FrameworkElement root = (FrameworkElement)w.Content;
            root.Measure(new Size(width, height));
            if (double.IsInfinity(height)) height = Math.Ceiling(root.DesiredSize.Height);
            root.Arrange(new Rect(0, 0, width, height));
            root.UpdateLayout();
            return root;
        }

        static void TestLayoutFitsCompactWindows()
        {
            Window w = new SettingsWindow(new Settings(), s => {}).View;
            Field<Expander>(w, "Advanced").IsExpanded = true;
            var root = Layout(w, 375, 460);
            Equal(true, root.ActualWidth <= 375);
            Equal(true, Field<Button>(w, "Save").ActualHeight >= 30);
            Equal(true, Field<Button>(w, "Save").TranslatePoint(new System.Windows.Point(), root).Y < 430);
            w.Close();
            using (var chat = new Chat(new EndpointStub()))
            {
                Window a = new AnswerWindow(Config(), chat, () => {}).View;
                root = Layout(a, 338, 333);
                Equal(true, root.ActualWidth <= 338);
                Equal(true, Field<RichTextBox>(a, "Output").ActualHeight >= 115);
                a.Close();
            }
        }

        static void TestWindowSilhouettesAreRoundedBeforeCompositing()
        {
            var input = new QuestionWindow(new Bitmap(40, 40), (img, text, kept, web) => img.Dispose());
            var setup = new SettingsWindow(new Settings(), s => {});
            using (var chat = new Chat(new EndpointStub()))
            {
                var answer = new AnswerWindow(Config(), chat, () => {});
                foreach (var view in new[] { input.View, setup.View, answer.View })
                {
                    var root = Layout(view, view.Width, double.IsNaN(view.Height) ? double.PositiveInfinity : view.Height);
                    var pixels = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, Media.PixelFormats.Pbgra32);
                    pixels.Render(root);
                    Equal(true, Alpha(pixels, 9, 9) < 80);
                    Equal(true, Alpha(pixels, pixels.PixelWidth - 10, pixels.PixelHeight - 10) < 80);
                    Equal(true, Alpha(pixels, pixels.PixelWidth / 2, 14) > 245);
                    if (view == input.View) Equal(true, Alpha(pixels, 12, 10) < 80);
                    Equal(true, view.AllowsTransparency);
                    view.Close();
                }
            }
        }

        static byte Alpha(BitmapSource image, int x, int y)
        {
            byte[] sample = new byte[4];
            image.CopyPixels(new Int32Rect(x,y,1,1), sample, 4, 0);
            return sample[3];
        }

        static void TestSettingsKeepHotkeyAndEndpointWithoutExplanationBlock()
        {
            var window = new SettingsWindow(new Settings(), s => {}).View;
            var keys = Field<Panel>(window, "Keys");
            Equal(2, keys.Children.OfType<Border>().Count());
            var root = Layout(window, window.Width, double.PositiveInfinity);
            Equal(null, window.FindName("Privacy"));
            Equal(true, root.ActualHeight < 550);
            RecordKeys(window,System.Windows.Input.Key.LeftCtrl,System.Windows.Input.Key.RightShift,System.Windows.Input.Key.Q);
            Equal(3, keys.Children.OfType<Border>().Count());
            Field<TextBox>(window, "Address").Text = "https://new-api.invalid/v1";
            Equal(true, Field<CheckBox>(window, "Think").IsEnabled);
            Equal(null, window.FindName("EnvSection"));
            Equal(true, Field<PasswordBox>(window, "Password").IsEnabled);
            window.Close();
        }

        static void TestAnswerPinAndReselect()
        {
            bool closed = false, requested = false;
            using (var chat = new Chat(new EndpointStub()))
            {
                var answer = new AnswerWindow(Config(), chat, () => {}, () => { Equal(true, closed); requested = true; });
                Window window = answer.View;
                window.Closed += delegate { closed = true; };
                var pin = Field<Button>(window, "Pin");
                pin.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Equal(true, window.Topmost);
                answer.Begin(new Bitmap(40, 50));
                var next = Field<Button>(window, "Reselect");
                Equal(Visibility.Collapsed, next.Visibility);
                WaitForAnswer(window);
                Equal(Visibility.Visible, next.Visibility);
                next.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Equal(true, requested);
            }
        }

        static void TestSyntheticSelectionToVisibleAnswerAndFollowUp()
        {
            var http = new EndpointStub();
            using (var chat = new Chat(http))
            {
                var answer = new AnswerWindow(Config(), chat, () => {});
                var window = answer.View;
                Layout(window, 450, 430);
                var send = Field<Button>(window, "Send");
                var question = Field<TextBox>(window, "Question");
                answer.Begin(new Bitmap(48, 28));
                WaitForAnswer(window);
                var doc = Field<RichTextBox>(window, "Output").Document;
                Equal(false,Field<TextBlock>(window,"Status").Text.Contains("demo-vision"));
                Equal(true, new TextRange(doc.ContentStart, doc.ContentEnd).Text.Contains("FIFO 指先进先出。"));
                question.Text = "能给个例子吗？";
                Equal(true, send.IsEnabled);
                send.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitForAnswer(window);
                Equal(2, http.Calls);
                Equal(true, http.Request.Contains("能给个例子吗？"));
                window.Close();
            }
        }

        static void PumpUntil(Func<bool> condition)
        {
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(10) };
            DateTime end = DateTime.UtcNow.AddSeconds(4);
            timer.Tick += delegate { if (condition() || DateTime.UtcNow > end) frame.Continue = false; };
            timer.Start();
            Dispatcher.PushFrame(frame);
            timer.Stop();
            Equal(true, condition());
        }

        static void preview(string dir)
        {
            Directory.CreateDirectory(dir);
            var initial = new SettingsWindow(new Settings(), s => {});
            initial.ShowUpdate(new UpdatePackage(ReleaseInfo.Current),"");
            Window settings = initial.View;
            SaveView(settings, dir, "settings", (int)settings.Width, double.PositiveInfinity);
            StartRecording(settings);
            ShortcutKey(settings,System.Windows.Input.Key.LeftCtrl);
            SaveView(settings,dir,"recording",464,double.PositiveInfinity);
            ShortcutKey(settings,System.Windows.Input.Key.LeftShift);
            ShortcutKey(settings,System.Windows.Input.Key.K);
            SaveView(settings,dir,"shortcut-three",320,370);
            RecordKeys(settings,System.Windows.Input.Key.LeftCtrl,System.Windows.Input.Key.LeftAlt,System.Windows.Input.Key.LeftShift,System.Windows.Input.Key.F11);
            SaveView(settings,dir,"shortcut-four",320,370);
            SaveView(settings,dir,"shortcut",464,double.PositiveInfinity);
            Click(settings,"ResetShortcut");
            Field<Expander>(settings, "Advanced").IsExpanded = true;
            SaveView(settings, dir, "advanced", (int)settings.Width, double.PositiveInfinity);
            Field<Expander>(settings,"Advanced").IsExpanded = false;
            Field<TextBox>(settings,"Address").Text="https://api.example.com/v1/responses";
            SaveView(settings,dir,"api-address",464,double.PositiveInfinity);
            SaveView(settings,dir,"api-address-small",320,430);
            settings.Close();
            var configured = new SettingsWindow(Config("https://api.example.com/v1"), s => {});
            configured.ShowUpdate(new UpdatePackage(ReleaseInfo.Current), "");
            var setup = SaveView(configured.View, dir, "settings-configured", (int)configured.View.Width, double.PositiveInfinity);
            SaveView(configured.View, dir, "settings-configured-small", 320, double.PositiveInfinity);
            configured.View.Close();
            var longKey = Config("https://api.example.com/v1").Edit("https://api.example.com/v1","demo-vision","Alt + Q",false,new string('x',100));
            var masked = new SettingsWindow(longKey, s=>{}).View;
            SaveView(masked,dir,"settings-long-mask",320,double.PositiveInfinity);
            Field<PasswordBox>(masked,"Password").Password=new string('y',100);
            SaveView(masked,dir,"settings-long-typing",320,double.PositiveInfinity);
            masked.Close();
            var notes = new WhatsNewWindow().View;
            SaveView(notes,dir,"whats-new",(int)notes.Width,double.PositiveInfinity);
            SaveView(notes,dir,"whats-new-compact",320,340);
            notes.Close();
            var stub = new CatalogStub { Reply=()=>JsonResult(ModelData) };
            var editor = new SettingsWindow(Responses(),s=>{},new SettingsClient(stub));
            editor.ShowUpdate(new UpdatePackage(ReleaseInfo.Current),"");
            var options = editor.View;
            Click(options,"FetchModels");
            PumpUntil(()=>Field<Grid>(options,"Picker").Visibility==Visibility.Visible);
            SaveView(options,dir,"models",(int)options.Width,double.PositiveInfinity);
            Click(options,"Back");
            editor.ShowUpdate(PackageForTests(),"");
            PumpUntil(()=>Field<Border>(options,"UpdateNotice").Visibility==Visibility.Visible);
            SaveView(options,dir,"update",(int)options.Width,double.PositiveInfinity);
            SaveView(options,dir,"settings-compact",320,370);
            options.Close();
            var prompt = new QuestionWindow(new Bitmap(32, 24), (img, text, kept, web) => img.Dispose(),true);
            var entry = SaveView(prompt.View, dir, "input", (int)prompt.View.Width, prompt.View.Height);
            prompt.View.Close();
            using (var chat = new Chat(new EndpointStub { Reply=n=>n==1 ? Chunks(Example) :
                Chunks("不能，得先把报告打完。\n哪怕报告有 10 页、申请表只有 1 页，FIFO 也会按提交顺序打印。") }))
            {
                var result = new AnswerWindow(Config(), chat, () => {}, null, true);
                result.Begin(new Bitmap(48, 28));
                WaitForAnswer(result.View);
                SaveView(result.View,dir,"answer",(int)result.View.Width,result.View.Height);
                SelectWords(result.View,"先进先出");
                SaveView(result.View,dir,"selection-actions",464,368);
                SaveView(result.View,dir,"selection-actions-small",338,333);
                Click(result.View,"Quote");
                Field<TextBox>(result.View,"Question").Text="先交报告，申请表能先打吗？";
                SaveView(result.View,dir,"quote-draft",464,388);
                SaveView(result.View,dir,"quote-draft-small",338,333);
                Click(result.View,"Send");
                WaitForAnswer(result.View);
                var response = SaveView(result.View,dir,"transcript",464,409);
                var pair = new Media.DrawingVisual();
                var menu = TrayMenuExample(dir);
                double leftHeight = setup.Height;
                double rightHeight = 120 + 16 + response.Height;
                double rowHeight = Math.Max(leftHeight, rightHeight);
                double height = Math.Ceiling(rowHeight + 23 + menu.Height + 70);
                using (var canvas = pair.RenderOpen())
                {
                    canvas.DrawRectangle(new Media.SolidColorBrush(Media.Color.FromRgb(228, 237, 235)), null, new Rect(0, 0, 1016, height));
                    double top = 35 + Math.Floor((rowHeight - leftHeight) / 2);
                    ShowWindow(canvas, setup, 35, top, 24);
                    double bottom = 35 + rowHeight + 23;
                    ShowWindow(canvas, entry, 53, bottom + Math.Floor((menu.Height-entry.Height)/2), 25);
                    ShowWindow(canvas, menu, 517 + Math.Floor((response.Width-menu.Width)/2), bottom, 14);
                    var page = new Rect(524, 35 + Math.Floor((rowHeight - rightHeight) / 2), 450, 120);
                    canvas.DrawImage(SelectionExample(dir), page);
                    ShowWindow(canvas, response, 517, page.Bottom + 16, 24);
                }
                var image = new RenderTargetBitmap(2032, (int)(height * 2), 192, 192, Media.PixelFormats.Pbgra32);
                image.Render(pair);
                SavePng(image, Path.Combine(dir, "preview.png"));
                SaveView(result.View,dir,"transcript-small",338,353);
                AnswerText.Render(Field<RichTextBox>(result.View,"Output").Document,
                    "### 先入队的任务先打印\n1. 把报告和申请表依次加入队列 `jobs`，队首就是报告。\n" +
                    "2. `pop(0)` 取出队首，剩下申请表。\n```python\njobs = ['报告', '申请表']\nif jobs:\n    print(jobs.pop(0))\n```\n" +
                    "若第 $i$ 份文件有 $n_i$ 页，总页数为 $n_1 + n_2 = 10 + 1 = 11$。");
                SaveView(result.View,dir,"answer-structured",464,522);
                SaveView(result.View,dir,"answer-structured-small",338,410);
                AnswerText.Render(Field<RichTextBox>(result.View,"Output").Document,
                    "### 两份文件，平均每份多少页？\n报告 10 页，申请表 1 页。令 $n_i$ 表示第 $i$ 份文件的页数。\n"+
                    @"总页数为 $\sum_{i=1}^{2} n_i = 10 + 1 = 11$。" + "\n" +
                    @"平均页数为 $\frac{10+1}{2} = 5.5$。" + "\n" +
                    @"若按页数的平方求平均后再开方，均方根为" + "\n" + @"$$\sqrt{\frac{10^2+1^2}{2}} \approx 7.11$$");
                SaveView(result.View,dir,"formulas",464,468);
                SaveView(result.View,dir,"formulas-small",338,505);
                result.View.Close();
            }
            using (var stream=new PausedAnswerStream(ResponseDelta("打印机会先处理队首的报告。"),ResponseEnd))
            using (var chat=new Chat(new EndpointStub { Reply=n=>StreamReply(stream) }))
            {
                var waiting=new AnswerWindow(Responses(),chat,()=>{});
                waiting.Begin(new Bitmap(48,24));
                PumpUntil(()=>TranscriptText(waiting.View).Contains("队首"));
                SaveView(waiting.View,dir,"streaming",464,368);
                Click(waiting.View,"Action");
                SaveView(waiting.View,dir,"stopped-small",338,319);
                waiting.View.Close();
            }
            using (var chat=new Chat(new EndpointStub { Reply=n=>BrokenReply(ResponseDelta("**先提交的报告先打印。**\n申请表排在报告后面，即使它只有")) }))
            {
                var interrupted=new AnswerWindow(Responses(),chat,()=>{});
                interrupted.Begin(new Bitmap(48,24),"申请表为什么要等？");
                PumpUntil(()=>Field<TextBlock>(interrupted.View,"Error").Visibility==Visibility.Visible);
                SaveView(interrupted.View,dir,"interrupted",464,368);
                SaveView(interrupted.View,dir,"interrupted-small",338,298);
                interrupted.View.Close();
            }
            using (var chat=new Chat(new EndpointStub { Reply=n=>new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.Forbidden) }))
            {
                var blocked=new AnswerWindow(Config(),chat,()=>{});
                blocked.Begin(new Bitmap(28,44));
                PumpUntil(()=>Field<TextBlock>(blocked.View,"Error").Visibility==Visibility.Visible);
                SaveView(blocked.View,dir,"unavailable-small",338,298);
                blocked.View.Close();
            }
            using (var chat=new Chat(new EndpointStub { Reply=n=>n==2 ? JsonResult(ContextError,System.Net.HttpStatusCode.BadRequest) :
                Chunks(n==1 ? Example : "同一个队列里，先提交的报告会先打印。") }))
            {
                var panel=new AnswerWindow(Config(),chat,()=>{});
                var w=panel.View;
                try
                {
                    panel.Begin(new Bitmap(48,24));
                    WaitForAnswer(w);
                    AttachWords(w,"先进先出");
                    Field<TextBox>(w,"Question").Text="报告和申请表谁先打印？";
                    Click(w,"Send");
                    WaitForInterruption(w);
                    SelectWords(w,"先提交的文件");
                    SaveView(w,dir,"context-recovery",464,400);
                    HistoryChoice(w).IsChecked=true;
                    SaveView(w,dir,"context-recovery-small",320,298);
                    Click(w,"Action");
                    WaitForAnswer(w);
                    SaveView(w,dir,"same-image-restart",464,460);
                }
                finally { w.Close(); }
            }
            var http = new EndpointStub { Reply = n => n == 1 ? Chunks("<search>Python release</search>") :
                Chunks("**Python 的官方下载页在 python.org。**\n\n进入 Downloads 页面，按操作系统选择安装包即可。[1]") };
            using (var chat = new Chat(http,new FeedStub()))
            {
                var webResult = new AnswerWindow(Config(), chat, () => {}, null, true);
                webResult.Begin(new Bitmap(60, 30), "Python 在哪里下载？");
                WaitForAnswer(webResult.View);
                SaveView(webResult.View,dir,"web",(int)webResult.View.Width,webResult.View.Height);
                SaveView(webResult.View,dir,"web-small",338,333);
                Field<CheckBox>(webResult.View,"Web").IsChecked=false;
                http.Reply = n=>Chunks("在 Downloads 页面选择 Windows，再按系统架构选择安装包。");
                Field<TextBox>(webResult.View,"Question").Text="Windows 该选哪个？";
                Click(webResult.View,"Send");
                WaitForAnswer(webResult.View);
                SaveView(webResult.View,dir,"web-history",464,489);
                webResult.View.Close();
            }
        }

        static BitmapSource SelectionExample(string dir)
        {
            using (var page = new Bitmap(888,228))
            using (var stage = new Bitmap(900,240))
            using (var text = new Font("Microsoft YaHei UI", 32, GraphicsUnit.Pixel))
            using (var caption = new Font("Microsoft YaHei UI", 24, GraphicsUnit.Pixel))
            using (var ink = new SolidBrush(Color.FromArgb(36, 55, 67)))
            {
                using (var g = Graphics.FromImage(page))
                {
                    g.Clear(Color.White);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    g.DrawString("打印设置    /    任务顺序", caption, Brushes.SlateGray, 44, 40);
                    g.DrawLine(Pens.LightGray, 47, 95, 842, 95);
                    g.DrawString("打印队列按 FIFO 规则处理任务。", text, ink, 43, 127);
                }
                using (var g = Graphics.FromImage(stage))
                {
                    SelectionPreview.DrawImage(g, page, 6);
                }
                string path = Path.Combine(dir,"selection.png");
                stage.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                using (var input = File.OpenRead(path))
                    return BitmapFrame.Create(input, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            }
        }

        static void ShowWindow(Media.DrawingContext canvas, BitmapSource source, double x, double y, double radius)
        {
            var rect = new Rect(x, y, source.Width, source.Height);
            for (int i = 24; i > 0; i--)
            {
                var shade = rect;
                shade.Offset(0, 6);
                shade.Inflate(i - 7, i - 7);
                canvas.DrawRoundedRectangle(new Media.SolidColorBrush(Media.Color.FromArgb((byte)(i > 11 ? 1 : 2), 22, 58, 54)), null, shade, radius + i, radius + i);
            }
            canvas.DrawImage(source, rect);
        }

        static BitmapSource SaveView(Window window, string dir, string label, int width, double height)
        {
            var root = Layout(window, width, height);
            var image = new RenderTargetBitmap(2 * width, 2 * (int)Math.Ceiling(root.ActualHeight), 192, 192, Media.PixelFormats.Pbgra32);
            image.Render(root);
            SavePng(image, Path.Combine(dir, label + ".png"));
            return image;
        }

        static void SavePng(BitmapSource image, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var file = File.Create(path)) encoder.Save(file);
        }
    }
}
