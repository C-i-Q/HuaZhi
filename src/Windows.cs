using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms.Integration;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using Drawing = System.Drawing;
using Forms = System.Windows.Forms;

namespace HuaZhi
{
    abstract class PanelWindow
    {
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr hwnd);

        public readonly Window View;
        public SelectionPreview Preview { get; protected set; }
        Size preferred, minimum;
        Drawing.Size placed;
        protected T Get<T>(string name) where T : class { return (T)View.FindName(name); }
        protected Button ButtonNamed(string name) { return Get<Button>(name); }

        static string Markup(string name)
        {
            using (var reader = new StreamReader(Assembly.GetExecutingAssembly().GetManifestResourceStream(name + ".xaml")))
                return reader.ReadToEnd();
        }

        protected PanelWindow(string page)
        {
            // XAML is exclusively embedded at build time; never parse model output as markup.
            View = (Window)XamlReader.Parse(Markup(page).Replace("<!--theme-->", Markup("Theme")));
            if (page == "Answer") WindowChrome.SetWindowChrome(View, new WindowChrome {
                CaptionHeight = 0, GlassFrameThickness = new Thickness(0), CornerRadius = new CornerRadius(24),
                ResizeBorderThickness = new Thickness(10), UseAeroCaptionButtons = false
            });
            Get<FrameworkElement>("DragBar").MouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e) {
                if (e.LeftButton == MouseButtonState.Pressed) View.DragMove();
            };
            View.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key == Key.Escape) { e.Handled = true; View.Close(); }
            };
            ButtonNamed("Close").Click += delegate { View.Close(); };
            View.Closed += delegate {
                if (Preview != null) Preview.Dispose();
                Preview = null;
            };
        }

        protected void Error(string text, bool guidance=false)
        {
            var label = Get<TextBlock>("Error");
            label.Tag = guidance ? "Guide" : null;
            label.Text = text;
            label.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        public void BringForward()
        {
            if (View.WindowState == WindowState.Minimized) View.WindowState = WindowState.Normal;
            View.Activate();
        }

        Drawing.Size FitPanel(Drawing.Rectangle work, Drawing.Size actual, double previousScale, double scale, out Action<bool> finish)
        {
            // Compare at the beginning of the move. A subsequent DPI change can resize
            // the HWND automatically and must not turn a temporary limit into a preference.
            Size nextPreferred = preferred;
            if (!actual.IsEmpty)
            {
                if (actual.Width != placed.Width) nextPreferred.Width = actual.Width / previousScale;
                if (actual.Height != placed.Height) nextPreferred.Height = actual.Height / previousScale;
            }
            var nextMin = new Size(Math.Min(minimum.Width, work.Width / scale),
                Math.Min(minimum.Height, work.Height / scale));
            var nextPlaced = new Drawing.Size(Math.Min(work.Width, (int)Math.Ceiling(Math.Max(nextMin.Width,nextPreferred.Width) * scale)),
                Math.Min(work.Height, (int)Math.Ceiling(Math.Max(nextMin.Height,nextPreferred.Height) * scale)));

            // WPF enforces minimums during the move. Only raise them after the native move
            // succeeds, or WPF may enlarge the panel even when the move itself fails.
            var savedMin = new Size(View.MinWidth,View.MinHeight);
            if (nextMin.Width < savedMin.Width) View.MinWidth = nextMin.Width;
            if (nextMin.Height < savedMin.Height) View.MinHeight = nextMin.Height;
            finish = applied => {
                if (applied) { preferred = nextPreferred; placed = nextPlaced; }
                var constraint = applied ? nextMin : savedMin;
                if (View.MinWidth != constraint.Width) View.MinWidth = constraint.Width;
                if (View.MinHeight != constraint.Height) View.MinHeight = constraint.Height;
            };
            return nextPlaced;
        }

        public void ShowNear(Drawing.Rectangle? area, SelectionPreview preview = null)
        {
            Preview = preview;
            if (preview != null)
            {
                preview.TopMost = View.Topmost;
                if (!preview.Visible) preview.Show();
                // An owned panel stays above the image even if there is little screen space.
                new WindowInteropHelper(View).Owner = preview.Handle;
                area = preview.Bounds;
            }
            ElementHost.EnableModelessKeyboardInterop(View);
            if (area.HasValue)
            {
                var work = Forms.Screen.FromRectangle(area.Value).WorkingArea;
                IntPtr hwnd = new WindowInteropHelper(View).EnsureHandle();
                // Move the hidden HWND onto the right monitor before converting DIPs to physical pixels.
                SetWindowPos(hwnd, IntPtr.Zero, work.Left, work.Top, 0, 0, 0x0015);
                double scale = GetDpiForWindow(hwnd) / 96.0;
                preferred = new Size(View.Width,View.Height);
                minimum = new Size(View.MinWidth,View.MinHeight);
                Action<bool> finish;
                var size = FitPanel(work,Drawing.Size.Empty,scale,scale,out finish);
                var rect = RegionMath.Place(area.Value, size, work);
                bool positioned = SetWindowPos(hwnd, IntPtr.Zero, rect.X, rect.Y, rect.Width, rect.Height, 0x0014);
                finish(positioned);
            }
            else
            {
                var monitor = Forms.Screen.FromPoint(Forms.Cursor.Position);
                var work = monitor.WorkingArea;
                View.WindowStartupLocation = WindowStartupLocation.Manual;
                IntPtr hwnd = new WindowInteropHelper(View).EnsureHandle();
                SetWindowPos(hwnd, IntPtr.Zero, work.Left, work.Top, 0, 0, 0x0015);
                double scale = GetDpiForWindow(hwnd) / 96.0;
                View.MaxHeight = Math.Max(1, work.Height / scale - 16);
                View.Width = Math.Min(464, work.Width / scale);
                View.UpdateLayout();
                var root = (FrameworkElement)View.Content;
                root.Measure(new Size(View.Width, View.MaxHeight));
                int width = (int)Math.Ceiling(View.Width * scale);
                int height = (int)Math.Ceiling(root.DesiredSize.Height * scale);
                SetWindowPos(hwnd, IntPtr.Zero, work.X + (work.Width - width) / 2, work.Y + (work.Height - height) / 2, width, height, 0x0014);
            }
            if (SystemParameters.ClientAreaAnimation)
                ((FrameworkElement)View.Content).BeginAnimation(UIElement.OpacityProperty,
                    new DoubleAnimation(0.62, 1, TimeSpan.FromMilliseconds(115)) { FillBehavior = FillBehavior.Stop });
            View.Show();
            View.Activate();
            if (Preview != null) Preview.Attach(new WindowInteropHelper(View).Handle,FitPanel);
        }
    }

    // Own the cropped pixels locally until the user explicitly submits. No client or conversation is created here.
    sealed class QuestionWindow : PanelWindow
    {
        Drawing.Bitmap selection;
        readonly TextBox input;
        readonly Action<Drawing.Bitmap, string, SelectionPreview, bool> submit;
        readonly CheckBox web;

        public QuestionWindow(Drawing.Bitmap cut, Action<Drawing.Bitmap, string, SelectionPreview, bool> onSubmit,
                              bool smartSearch = false) : base("Question")
        {
            selection = cut;
            submit = onSubmit;
            input = Get<TextBox>("Input");
            web = Get<CheckBox>("Web");
            web.IsChecked = smartSearch;
            web.Click += delegate { input.Focus(); };
            input.TextChanged += delegate { Get<TextBlock>("Hint").Visibility = input.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; };
            // A previous window may have closed on Enter before seeing KeyUp. WPF's IsRepeat
            // can then mark the next fresh Enter as a repeat. Only block a key held at activation.
            bool held = false;
            View.Activated += delegate { held = Keyboard.IsKeyDown(Key.Enter); input.Focus(); };
            View.Loaded += delegate { Keyboard.Focus(input); };
            View.PreviewKeyUp += delegate(object sender, KeyEventArgs e) { if (e.Key == Key.Enter) held = false; };
            input.KeyDown += delegate(object sender, KeyEventArgs e) {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                if (!held) Submit();
            };
            ButtonNamed("Submit").Click += delegate { Submit(); };
            View.Closed += delegate {
                if (selection != null) selection.Dispose();
                selection = null;
                input.Clear();
            };
        }

        public void ShowSelection(Drawing.Rectangle area)
        {
            ShowNear(area, new SelectionPreview(selection, area));
        }

        void Submit()
        {
            if (selection == null) return;
            var image = selection;
            selection = null;
            var kept = Preview;
            Preview = null; // Transfer the same window without a hide/show or a position reset.
            if (kept != null) kept.Attach(IntPtr.Zero);
            string text = input.Text.Trim();
            bool enabled = web.IsChecked == true;
            View.Close();
            submit(image, text.Length == 0 ? Conversation.Intro : text, kept, enabled);
        }
    }

    sealed partial class SettingsWindow : PanelWindow
    {
        readonly TextBox address, model;
        readonly PasswordBox password;
        readonly TextBlock keyMask;
        readonly CheckBox think, smartSearch;
        readonly Settings original;
        readonly Action<Settings> apply;
        bool keyEdited, restoreModel;
        readonly Dictionary<string,string> queriedKeys = new Dictionary<string,string>();

        public SettingsWindow(Settings options, Action<Settings> save, SettingsClient client = null, Action exitForUpdate = null) : base("Settings")
        {
            original = options;
            apply = save;
            address = Get<TextBox>("Address");
            model = Get<TextBox>("Model");
            think = Get<CheckBox>("Think");
            smartSearch = Get<CheckBox>("SmartSearch");
            password = Get<PasswordBox>("Password");
            keyMask = Get<TextBlock>("KeyMask");
            // Populate the stored base URL before wiring up endpoint detection.
            address.Text = options.Address;
            model.Text = options.Model;
            think.IsChecked = options.Thinking;
            smartSearch.IsChecked = options.SmartSearch;
            if (options.Configured) ButtonNamed("Save").Content = "保存设置";
            SetupActions(client,exitForUpdate);
            model.TextChanged += delegate { restoreModel = false; Error(""); Refresh(); };
            password.PasswordChanged += delegate { EditKey(); };
            password.PreviewKeyDown += (s,e) => {
                if ((e.Key == Key.Back || e.Key == Key.Delete) && SavedKeyLength > 0)
                {
                    e.Handled = true;
                    EditKey();
                }
            };
            think.Checked += delegate { Refresh(); };
            think.Unchecked += delegate { Refresh(); };
            smartSearch.Checked += delegate { Refresh(); };
            smartSearch.Unchecked += delegate { Refresh(); };
            View.SizeChanged += delegate { FitWorkArea(); };
            View.LocationChanged += delegate { if (Mouse.LeftButton == MouseButtonState.Released) FitWorkArea(); };
            View.DpiChanged += delegate { View.Dispatcher.BeginInvoke(new Action(FitWorkArea)); };
            ButtonNamed("Save").Click += delegate { Save(); };
            SetupShortcut();
            Refresh();
        }

        void FitWorkArea()
        {
            if (!View.IsVisible || !View.IsLoaded) return;
            var source = PresentationSource.FromVisual(View);
            if (source == null) return;
            var work = Forms.Screen.FromHandle(new WindowInteropHelper(View).Handle).WorkingArea;
            double scale = source.CompositionTarget.TransformToDevice.M22;
            View.MaxHeight = Math.Max(1, work.Height / scale - 16);
            View.Width = Math.Min(464, work.Width / scale);
            var corner = View.PointToScreen(new Point(0,0));
            double x = Math.Max(work.Left, Math.Min(corner.X, work.Right - Math.Ceiling(View.ActualWidth * scale)));
            double y = Math.Max(work.Top, Math.Min(corner.Y, work.Bottom - Math.Ceiling(View.ActualHeight * scale)));
            if (Math.Abs(corner.Y - y) >= 1) View.Top += (y - corner.Y) / scale;
            if (Math.Abs(corner.X - x) >= 1) View.Left += (x - corner.X) / scale;
        }

        bool SameService
        {
            get { return original.Configured && serviceAddress == original.Address; }
        }

        // Saved credentials stay out of the editable control, including environment bindings.
        int SavedKeyLength
        {
            get { return !keyEdited && SameService ? original.ResolveKey().Length : 0; }
        }

        void EditKey()
        {
            keyEdited = true;
            InvalidateModels();
            Refresh();
        }

        // Remember which service received a draft, without retaining copies of its plaintext.
        static string KeyTag(string key)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(key);
            try
            {
                using (var sha = SHA256.Create()) return Convert.ToBase64String(sha.ComputeHash(bytes));
            }
            finally { Array.Clear(bytes,0,bytes.Length); }
        }

        string KeyInput()
        {
            if (!keyEdited) return "";
            string input = password.Password.Trim();
            if (input.Length == 0) throw new ArgumentException("请填写此接口的 API 密钥。");
            string service;
            if (queriedKeys.Count > 0 && queriedKeys.TryGetValue(KeyTag(input),out service) && service != serviceAddress)
            {
                password.Focus();
                password.SelectAll();
                throw new ArgumentException("此密钥已用于其他地址，请填写当前服务的 API 密钥。");
            }
            return input;
        }

        void Refresh()
        {
            Hint("AddressHint", address.Text.Length == 0, "https://api.example.com/v1");
            Hint("ModelHint", model.Text.Length == 0, "输入或选择支持图片的模型 ID");
            int savedLength = SavedKeyLength;
            bool masked = savedLength > 0;
            if (keyMask.Text.Length != savedLength || (masked && keyMask.Text[0] != password.PasswordChar))
                keyMask.Text = new string(password.PasswordChar,savedLength);
            keyMask.Visibility = masked ? Visibility.Visible : Visibility.Collapsed;
            System.Windows.Automation.AutomationProperties.SetHelpText(password,masked ? "已保存密钥，输入即可替换。" : "");
            using (var value = password.SecurePassword)
                Hint("KeyHint", !masked && value.Length == 0, "输入你的 API 密钥");
            Get<TextBlock>("ModeHint").Text = smartSearch.IsChecked == true ?
                (think.IsChecked == true ? "高强度 · 智能联网" : "智能联网") : (think.IsChecked == true ? "高强度" : "默认");
        }

        void Hint(string id, bool visible, string text)
        {
            var hint = Get<TextBlock>(id);
            hint.Text = text;
            hint.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        public void Warn(string message)
        {
            Get<ScrollViewer>("Scroller").ScrollToTop();
            Error(message);
        }

        void Save()
        {
            if (recording || Installing || models != null || (lookup.Busy && !fetching)) return;
            Settings edited;
            try
            {
                edited = original.Edit(serviceAddress, model.Text, shortcut, think.IsChecked == true, KeyInput(),
                    smartSearch.IsChecked == true, (ApiFormat)Get<ComboBox>("Format").SelectedIndex);
            }
            catch (ArgumentException e) { Error(e.Message); return; }
            try { apply(edited); }
            catch (InvalidOperationException) { Warn("快捷键已被占用，请点上方键帽换一个组合键。"); ButtonNamed("RecordShortcut").Focus(); return; }
            catch (Exception) { Error("设置保存失败，请检查当前用户的本地应用数据目录是否可写。"); return; }
            View.Close();
        }
    }
}
