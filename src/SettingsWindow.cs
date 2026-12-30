using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace HuaZhi
{
    sealed partial class SettingsWindow
    {
        readonly RequestOwner lookup = new RequestOwner();
        SettingsClient client;
        bool fetching;
        string[] models;
        TextBox filter;
        ListBox list;
        Grid picker;
        UpdatePackage update;
        public event Action RetryUpdate;
        public event Action RequestingModels;
        public bool Installing { get; private set; }
        string ServiceAddress { get { return string.IsNullOrWhiteSpace(address.Text) ? original.Address : address.Text; } }

        void SetupActions(SettingsClient transport, Action exitForUpdate)
        {
            client = transport;
            filter = Get<TextBox>("Filter");
            list = Get<ListBox>("ModelList");
            picker = Get<Grid>("Picker");
            Get<Grid>("Body").SizeChanged += (s,e) => {
                if (!e.WidthChanged) return;
                bool narrow = e.NewSize.Width < 370;
                Get<StackPanel>("ContextLabel").Visibility = Get<ContentControl>("HeroArt").Visibility =
                    narrow ? Visibility.Collapsed : Visibility.Visible;
                Grid.SetColumnSpan(Get<StackPanel>("HeroText"),narrow ? 2 : 1);
            };
            var format = Get<ComboBox>("Format");
            format.SelectionChanged += delegate {
                InvalidateModels();
                bool responses = format.SelectedIndex == (int)ApiFormat.Responses;
                address.ToolTip = "OpenAI 兼容基础地址，发送时会附加 " + (responses ? "/responses" : "/chat/completions");
                think.ToolTip = responses ? "仅在模型支持 reasoning.effort 时开启" : "仅在接口支持 thinking 和 reasoning_effort 时开启";
            };
            format.SelectedIndex = (int)original.Format;
            ButtonNamed("Version").Content = "v" + ReleaseInfo.Current;
            ButtonNamed("Version").Click += delegate {
                if (View.OwnedWindows.Count > 0) { View.OwnedWindows[0].Activate(); return; }
                var notes = new WhatsNewWindow();
                notes.View.Owner = View;
                notes.ShowNear(null);
            };
            ButtonNamed("FetchModels").Click += delegate { FetchModels(); };
            ButtonNamed("CheckUpdate").Click += delegate {
                if (Get<TextBlock>("UpdateStatus").Text.Length == 0) return;
                if (update == null && RetryUpdate != null) { RetryUpdate(); return; }
                var notice = Get<Border>("UpdateNotice");
                notice.Visibility = Visibility.Visible;
                notice.BringIntoView();
            };
            ButtonNamed("DismissUpdate").Click += delegate {
                if (lookup.Busy && !fetching)
                {
                    lookup.Stop();
                    SetBusy(false);
                    LockForUpdate(false);
                    ShowUpdate(update,"");
                    return;
                }
                Get<Border>("UpdateNotice").Visibility = Visibility.Collapsed;
            };
            ButtonNamed("Release").Click += delegate { DownloadUpdate(exitForUpdate); };
            View.Closing += (s,e) => { if (Installing) e.Cancel=true; };
            ButtonNamed("Back").Click += delegate { HidePicker(); };
            ButtonNamed("Pick").Click += delegate { PickModel(); };
            filter.TextChanged += delegate { FilterModels(); };
            list.SelectionChanged += delegate { ButtonNamed("Pick").IsEnabled = list.SelectedItem != null; };
            list.PreviewMouseLeftButtonUp += (s,e) => {
                var row = ItemsControl.ContainerFromElement(list,e.OriginalSource as DependencyObject) as ListBoxItem;
                if (row != null && row.IsSelected) { e.Handled = true; PickModel(); }
            };
            View.PreviewKeyDown += (s,e) => {
                if (picker.Visibility != Visibility.Visible) return;
                if (e.Key == Key.Escape) { e.Handled = true; HidePicker(); }
                else if (e.Key == Key.Enter && (filter.IsKeyboardFocused || list.IsKeyboardFocusWithin))
                {
                    e.Handled = true;
                    if (!e.IsRepeat) PickModel();
                }
                else if (e.Key == Key.Down && filter.IsKeyboardFocused && list.SelectedIndex >= 0)
                {
                    e.Handled = true;
                    list.Focus();
                    var item = list.ItemContainerGenerator.ContainerFromIndex(list.SelectedIndex) as ListBoxItem;
                    if (item != null) item.Focus();
                }
            };
            View.Closed += delegate {
                lookup.Stop();
                if (client != null) client.Dispose();
                models = null;
                list.ItemsSource = null;
                password.Clear();
            };
        }

        void SetBusy(bool busy)
        {
            ButtonNamed("FetchModels").IsEnabled = ButtonNamed("CheckUpdate").IsEnabled = !busy;
            Get<TextBlock>("FetchLabel").Text = busy && fetching ? "获取中…" : "获取模型";
            ButtonNamed("Release").IsEnabled = !busy;
        }

        void RunLookup<T>(bool isModelList, Func<CancellationToken,Task<T>> query, Action<T,string> finish)
        {
            if (lookup.Busy) return;
            if (client == null) client = new SettingsClient();
            var attempt = lookup.Start();
            fetching = isModelList;
            SetBusy(true);
            var ui = View.Dispatcher;
            Task.Run(async delegate {
                T result = default(T);
                string error = "";
                try { result = await query(attempt.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { }
                catch (ChatError e) { error = e.Message; }
                catch (Exception) { error = "请求失败，请稍后重试。"; }
                await ui.InvokeAsync(delegate {
                    using (attempt)
                    {
                        if (!lookup.Finish(attempt)) return;
                        SetBusy(false);
                        finish(result,error);
                    }
                });
            });
        }

        void InvalidateModels()
        {
            if (fetching && lookup.Busy) { lookup.Stop(); SetBusy(false); }
            if (models != null) HidePicker();
            Error("");
        }

        void FetchModels()
        {
            var service = ServiceAddress;
            string key;
            try { key = original.ListingKey(service,password.Password); }
            catch (ArgumentException e) { Error(e.Message); return; }
            if (RequestingModels != null) RequestingModels();
            Error("");
            RunLookup(true,ct => client.ModelsAsync(service,key,ct),(ids,error) => {
                if (ids == null) { Error(error); return; }
                models = ids;
                ButtonNamed("CheckUpdate").IsEnabled = false;
                ButtonNamed("Save").IsEnabled = ButtonNamed("Save").IsDefault = false;
                Get<ScrollViewer>("Scroller").Visibility = Get<StackPanel>("Footer").Visibility = Visibility.Hidden;
                picker.Visibility = Visibility.Visible;
                FilterModels();
                filter.Focus();
            });
        }

        void FilterModels()
        {
            if (models == null) return;
            string query = filter.Text.Trim();
            string[] matches = query == "" ? models : models.Where(id => id.IndexOf(query,StringComparison.OrdinalIgnoreCase) >= 0).ToArray();
            list.ItemsSource = matches;
            list.SelectedIndex = matches.Length == 0 ? -1 : 0;
            if (list.SelectedItem != null) list.ScrollIntoView(list.SelectedItem);
            Get<TextBlock>("FilterHint").Visibility = filter.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Get<TextBlock>("ModelCount").Text = matches.Length + " 个模型";
            Get<TextBlock>("NoMatch").Visibility = matches.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        void PickModel()
        {
            if (list.SelectedItem == null) return;
            model.Text = (string)list.SelectedItem;
            HidePicker();
        }

        void HidePicker()
        {
            models = null;
            list.ItemsSource = null;
            filter.Clear();
            picker.Visibility = Visibility.Collapsed;
            Get<ScrollViewer>("Scroller").Visibility = Get<StackPanel>("Footer").Visibility = Visibility.Visible;
            ButtonNamed("CheckUpdate").IsEnabled = ButtonNamed("Save").IsEnabled = ButtonNamed("Save").IsDefault = true;
            model.Focus();
        }

        public bool CloseForSelection()
        {
            if (Installing || lookup.Busy || models != null || original.ResolveKey().Length==0 || Unsaved())
            {
                if (!Installing && !lookup.Busy && models==null && Unsaved()) Error("有未保存的改动。请先保存设置，再框选。");
                BringForward();
                return false;
            }
            View.Close();
            return true;
        }

        public void CheckingUpdate()
        {
            Get<Border>("UpdateNotice").Visibility = Visibility.Collapsed;
            Get<TextBlock>("UpdateStatus").Text = "";
            Get<TextBlock>("UpdateGlyph").Text = "\uE72C";
            Get<TextBlock>("CheckLabel").Text = "检查中…";
            ButtonNamed("CheckUpdate").ToolTip = "正在检查更新";
        }

        public void ShowUpdate(UpdatePackage latest, string error)
        {
            update = latest;
            bool newer = latest != null && latest.Version > ReleaseInfo.Current;
            bool available = newer && latest.CanInstall;
            string detail = latest == null ? error : newer ? "发现新版本 v" + latest.Version : "当前已是最新版本";
            if (newer && !available) detail += "，暂无可验证的安装包。";
            Get<TextBlock>("CheckLabel").Text = latest == null ? "重新检查" : newer ? "有新版本" : "已是最新";
            Get<TextBlock>("UpdateGlyph").Text = latest == null ? "\uE72C" : newer ? "\uE896" : "\uE73E";
            ButtonNamed("CheckUpdate").ToolTip = detail;
            Get<TextBlock>("UpdateStatus").Text = detail;
            ButtonNamed("Release").Visibility = available ? Visibility.Visible : Visibility.Collapsed;
            ButtonNamed("Release").Content = "立即更新";
            ButtonNamed("Release").ToolTip = "自动下载安装，随后重启划知";
            ButtonNamed("DismissUpdate").Content = available ? "稍后" : "关闭";
            Get<Border>("UpdateNotice").Visibility = available ? Visibility.Visible : Visibility.Collapsed;
        }

        void LockForUpdate(bool locked)
        {
            Get<StackPanel>("Connection").IsEnabled = Get<Expander>("Advanced").IsEnabled =
                ButtonNamed("Save").IsEnabled = ButtonNamed("Version").IsEnabled = !locked;
            ButtonNamed("DismissUpdate").Content = locked ? "取消" : "稍后";
            ButtonNamed("Release").Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
        }

        bool Unsaved()
        {
            using (var value = password.SecurePassword)
                return address.Text.Length > 0 || model.Text.Length > 0 || value.Length > 0 ||
                    shortcut.Text != original.Hotkey || think.IsChecked != original.Thinking ||
                    smartSearch.IsChecked != original.SmartSearch || Get<ComboBox>("Format").SelectedIndex != (int)original.Format;
        }

        void DownloadUpdate(Action exitForUpdate)
        {
            if (update == null || !update.CanInstall || lookup.Busy || Installing) return;
            var status = Get<TextBlock>("UpdateStatus");
            if (Unsaved()) { status.Text = "请先保存改动，再重新打开设置更新。"; return; }
            var package = update;
            LockForUpdate(true);
            status.Text = "正在下载 v" + package.Version + "…";
            var ui = View.Dispatcher;
            RunLookup(false,ct => client.DownloadAsync(package,ct,n => {
                ui.BeginInvoke(new Action(delegate {
                    if (!ct.IsCancellationRequested && lookup.Busy && !fetching)
                        status.Text = n == 100 ? "正在校验更新包…" : "正在下载更新  " + n + "%";
                }));
            }),(bytes,error) => {
                if (bytes == null) { LockForUpdate(false); status.Text = error; return; }
                Install(bytes,package.Version,exitForUpdate);
            });
        }

        async void Install(byte[] bytes, Version version, Action exitForUpdate)
        {
            Installing = true;
            View.IsEnabled = false;
            var status = Get<TextBlock>("UpdateStatus");
            status.Text = "正在安装，即将重启划知…";
            ButtonNamed("DismissUpdate").Visibility = Visibility.Collapsed;
            try
            {
                await Task.Run(()=>UpdateInstaller.Install(bytes,version));
            }
            catch (Exception)
            {
                Installing = false;
                View.IsEnabled = true;
                LockForUpdate(false);
                ButtonNamed("DismissUpdate").Visibility = Visibility.Visible;
                status.Text = "未能安装，请检查程序目录是否可写或被占用。";
                return;
            }
            Installing = false;
            if (exitForUpdate != null) exitForUpdate();
        }
    }
}
