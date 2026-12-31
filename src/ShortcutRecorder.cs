using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace HuaZhi
{
    sealed partial class SettingsWindow
    {
        const string ShortcutHelp = "Ctrl 或 Alt 搭配字母、数字或 F1–F11，可加 Shift。";
        string shortcut;
        bool recording, escapeHeld;
        ModifierKeys held;

        void SetupShortcut()
        {
            shortcut = original.Hotkey;
            var record = ButtonNamed("RecordShortcut");
            var reset = ButtonNamed("ResetShortcut");
            record.Click += delegate {
                if (recording) { CancelShortcut(); return; }
                if (!record.IsEnabled || models != null || Installing) return;
                record.Focus();
                held = View.IsActive ? Keyboard.Modifiers : ModifierKeys.None;
                recording = true;
                ButtonNamed("Save").IsEnabled = false;
                DrawShortcut();
            };
            reset.Click += delegate { AcceptShortcut(Shortcut.Default); record.Focus(); };
            View.PreviewKeyDown += ShortcutDown;
            View.PreviewKeyUp += ShortcutUp;
            View.PreviewMouseDown += delegate {
                if (!record.IsMouseOver && !reset.IsMouseOver) CancelShortcut();
            };
            Get<StackPanel>("HeroText").IsKeyboardFocusWithinChanged += (s,e) => {
                if (!(bool)e.NewValue) CancelShortcut();
            };
            View.Deactivated += delegate { escapeHeld = false; CancelShortcut(); };
            DrawShortcut();
        }

        // Windows delivers our own registered combination to the tray instead of the focused button.
        public bool RecordActiveShortcut(string active)
        {
            if (!recording) return false;
            AcceptShortcut(active);
            return true;
        }

        void CancelShortcut()
        {
            if (!recording) return;
            recording = false;
            ButtonNamed("Save").IsEnabled = true;
            DrawShortcut();
        }

        void AcceptShortcut(string value)
        {
            shortcut = value;
            Error("");
            if (recording) CancelShortcut();
            else DrawShortcut();
        }

        static ModifierKeys Modifier(Key key)
        {
            switch (key)
            {
                case Key.LeftCtrl: case Key.RightCtrl: return ModifierKeys.Control;
                case Key.LeftAlt: case Key.RightAlt: return ModifierKeys.Alt;
                case Key.LeftShift: case Key.RightShift: return ModifierKeys.Shift;
                case Key.LWin: case Key.RWin: return ModifierKeys.Windows;
                default: return ModifierKeys.None;
            }
        }

        static string Prefix(ModifierKeys keys)
        {
            return ((keys & ModifierKeys.Control) != 0 ? "Ctrl + " : "") +
                   ((keys & ModifierKeys.Alt) != 0 ? "Alt + " : "") +
                   ((keys & ModifierKeys.Shift) != 0 ? "Shift + " : "");
        }

        void ShortcutDown(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape && escapeHeld) { e.Handled = true; return; }
            if (!recording) return;
            if (key == Key.Tab) { CancelShortcut(); return; }
            e.Handled = true;
            if (key == Key.Escape) { escapeHeld = true; CancelShortcut(); return; }
            if (e.IsRepeat) return;
            var modifier = Modifier(key);
            held |= modifier;
            if ((held & ModifierKeys.Windows) != 0) { DrawShortcut("请用 Ctrl 或 Alt 代替 Windows 键。"); return; }
            if (modifier != ModifierKeys.None) { DrawShortcut(); return; }
            string label = key >= Key.D0 && key <= Key.D9 ? (key - Key.D0).ToString() : key.ToString();
            try { AcceptShortcut(Shortcut.Parse(Prefix(held) + label).ToString()); }
            catch (ArgumentException)
            {
                DrawShortcut(key == Key.F4 && held == ModifierKeys.Alt ? "Alt + F4 用于关闭窗口，请换一个组合键。" :
                    (held & (ModifierKeys.Control | ModifierKeys.Alt)) == 0 ? "请先按住 Ctrl 或 Alt，再按另一个键。" :
                    "请选择字母、主键盘数字或 F1–F11。");
            }
        }

        void ShortcutUp(object sender, KeyEventArgs e)
        {
            var key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.Escape && escapeHeld) { escapeHeld = false; e.Handled = true; return; }
            if (!recording) return;
            e.Handled = true;
            var modifier = Modifier(key);
            if (modifier == ModifierKeys.None) return;
            held &= ~modifier;
            if (View.IsActive) held |= Keyboard.Modifiers;
            // Leave the explanation visible after releasing an invalid combination.
            DrawCaps();
        }

        void FitShortcut()
        {
            bool compact = Get<Grid>("Body").ActualWidth < 390;
            bool wide = recording || compact || shortcut != Shortcut.Default;
            Get<TextBlock>("ShortcutTitle").FontSize = compact ? 18 : 21;
            Get<ContentControl>("HeroArt").Visibility = wide ? Visibility.Collapsed : Visibility.Visible;
            Grid.SetColumnSpan(Get<StackPanel>("HeroText"),wide ? 2 : 1);
            ButtonNamed("ResetShortcut").Visibility = recording || shortcut != Shortcut.Default
                ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("ShortcutAction").Text = recording ? "Esc 取消" : compact ? "修改" : "修改快捷键";
        }

        void DrawShortcut(string warning = null)
        {
            var record = ButtonNamed("RecordShortcut");
            var hint = Get<TextBlock>("ShortcutHint");
            Get<TextBlock>("ShortcutTitle").Text = recording ? "按下新的快捷键" : "框选想看懂的内容";
            hint.Text = recording ? warning ?? ShortcutHelp : shortcut != original.Hotkey ? "保存后生效" : "";
            hint.Foreground = (Brush)View.Resources[warning == null ? "Sub" : "Red"];
            hint.Visibility = hint.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            record.ToolTip = recording ? "按 Esc 或点击取消录入" : "修改框选快捷键";
            AutomationProperties.SetName(record,recording ? "正在录入快捷键，按 Esc 取消" : "修改框选快捷键，当前为 " + shortcut);
            AutomationProperties.SetHelpText(record,hint.Text);
            Get<FrameworkElement>("EditGlyph").Visibility = recording ? Visibility.Collapsed : Visibility.Visible;
            FitShortcut();
            DrawCaps();
        }

        void DrawCaps()
        {
            string keys = recording ? Prefix(held) + "…" : shortcut;
            var row = Get<StackPanel>("Keys");
            row.Children.Clear();
            foreach (string key in keys.Split('+'))
            {
                if (row.Children.Count > 0) row.Children.Add(new TextBlock { Text = "+", Margin = new Thickness(4,0,4,1),
                    Foreground = (Brush)View.Resources["Sub"], VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new Border { CornerRadius = new CornerRadius(10), BorderThickness = new Thickness(1,1,1,2),
                    BorderBrush = new SolidColorBrush(Color.FromRgb(193,217,209)), Background = Brushes.White,
                    Padding = new Thickness(8,2,8,3), Child = new TextBlock { Text = key.Trim(), FontFamily = new FontFamily("Segoe UI"),
                        Foreground = (Brush)View.Resources["Green"], FontWeight = FontWeights.SemiBold, FontSize = 14 }});
            }
        }
    }
}
