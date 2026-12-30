using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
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

        protected void Error(string text)
        {
            var label = Get<TextBlock>("Error");
            label.Text = text;
            label.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        public void BringForward()
        {
            if (View.WindowState == WindowState.Minimized) View.WindowState = WindowState.Normal;
            View.Activate();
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
                var size = new Drawing.Size((int)Math.Ceiling(View.Width * scale), (int)Math.Ceiling(View.Height * scale));
                var rect = RegionMath.Place(area.Value, size, work);
                View.MinWidth = Math.Min(View.MinWidth, work.Width / scale);
                View.MinHeight = Math.Min(View.MinHeight, work.Height / scale);
                SetWindowPos(hwnd, IntPtr.Zero, rect.X, rect.Y, rect.Width, rect.Height, 0x0014);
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
            if (Preview != null) Preview.Attach(new WindowInteropHelper(View).Handle);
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
        readonly TextBox address, model, shortcut;
        readonly PasswordBox password;
        readonly CheckBox think, smartSearch;
        readonly Settings original;
        readonly Action<Settings> apply;

        public SettingsWindow(Settings options, Action<Settings> save, SettingsClient client = null, Action exitForUpdate = null) : base("Settings")
        {
            original = options;
            apply = save;
            address = Get<TextBox>("Address");
            model = Get<TextBox>("Model");
            shortcut = Get<TextBox>("Shortcut");
            think = Get<CheckBox>("Think");
            smartSearch = Get<CheckBox>("SmartSearch");
            password = Get<PasswordBox>("Password");
            shortcut.Text = options.Hotkey;
            think.IsChecked = options.Thinking;
            smartSearch.IsChecked = options.SmartSearch;
            if (options.Configured) ButtonNamed("Save").Content = "保存设置";
            SetupActions(client,exitForUpdate);
            address.TextChanged += delegate {
                InvalidateModels();
                password.Clear();
                model.Clear();
                if (!SameService) think.IsChecked = false;
                Refresh();
            };
            model.TextChanged += delegate { Error(""); Refresh(); };
            password.PasswordChanged += delegate { InvalidateModels(); Refresh(); };
            shortcut.TextChanged += delegate { DrawKeys(); };
            think.Checked += delegate { Refresh(); };
            think.Unchecked += delegate { Refresh(); };
            smartSearch.Checked += delegate { Refresh(); };
            smartSearch.Unchecked += delegate { Refresh(); };
            View.SizeChanged += delegate { FitWorkArea(); };
            View.LocationChanged += delegate { if (Mouse.LeftButton == MouseButtonState.Released) FitWorkArea(); };
            View.DpiChanged += delegate { View.Dispatcher.BeginInvoke(new Action(FitWorkArea)); };
            ButtonNamed("Save").Click += delegate { Save(); };
            DrawKeys();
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
            get { return original.Configured && (string.IsNullOrWhiteSpace(address.Text) || Settings.NormalizeAddress(address.Text) == original.Address); }
        }

        void Refresh()
        {
            bool retain = SameService;
            Hint("AddressHint", address.Text.Length == 0, original.Configured ? "已配置，留空沿用" : "https://api.example.com/v1");
            Hint("ModelHint", model.Text.Length == 0, retain ? "已配置，留空沿用" : "输入或选择支持图片的模型 ID");
            using (var value = password.SecurePassword)
                Hint("KeyHint", value.Length == 0, retain && original.ResolveKey().Length > 0 ? "已配置，留空沿用" : "输入你的 API 密钥");
            Get<TextBlock>("ModeHint").Text = smartSearch.IsChecked == true ?
                (think.IsChecked == true ? "高强度 · 智能联网" : "智能联网") : (think.IsChecked == true ? "高强度" : "默认");
        }

        void Hint(string id, bool visible, string text)
        {
            var hint = Get<TextBlock>(id);
            hint.Text = text;
            hint.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }

        void DrawKeys()
        {
            var row = Get<StackPanel>("Keys");
            row.Children.Clear();
            string text;
            try { text = Shortcut.Parse(shortcut.Text).ToString(); }
            catch (ArgumentException) { text = original.Hotkey; }
            foreach (string key in text.Split('+'))
            {
                if (row.Children.Count > 0) row.Children.Add(new TextBlock { Text = "+", Margin = new Thickness(5,0,5,1),
                    Foreground = (Brush)View.Resources["Sub"], VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1,1,1,2),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(193, 217, 209)), Background = Brushes.White,
                    Padding = new Thickness(8,2,8,3), Child = new TextBlock { Text = key.Trim(), FontFamily = new FontFamily("Segoe UI"),
                        Foreground = (Brush)View.Resources["Green"], FontWeight = FontWeights.SemiBold, FontSize = 14 }});
            }
        }

        public void Warn(string message)
        {
            Get<Expander>("Advanced").IsExpanded = true;
            Error(message);
        }

        void Save()
        {
            if (Installing || models != null || (lookup.Busy && !fetching)) return;
            Settings edited;
            try
            {
                string id = SameService && string.IsNullOrWhiteSpace(model.Text) ? original.Model : model.Text;
                edited = original.Edit(ServiceAddress, id, shortcut.Text, think.IsChecked == true, password.Password,
                    smartSearch.IsChecked == true, (ApiFormat)Get<ComboBox>("Format").SelectedIndex);
            }
            catch (ArgumentException e) { Error(e.Message); return; }
            try { apply(edited); }
            catch (InvalidOperationException) { Warn("快捷键已被占用，请换一个组合键。"); return; }
            catch (Exception) { Error("设置保存失败，请检查当前用户的本地应用数据目录是否可写。"); return; }
            View.Close();
        }
    }
}
