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
        string serviceAddress;
        ApiFormat? detectedFormat;

        void AddressGuide()
        {
            var format=(ApiFormat)Get<ComboBox>("Format").SelectedIndex;
            string suffix=Settings.ApiPath(format);
            bool empty=string.IsNullOrWhiteSpace(address.Text);
            string text=empty ? "填服务商提供的 Base URL，也可粘贴完整对话接口地址。" :
                serviceAddress.Length==0 ? "请用 HTTPS 地址，去掉账号、查询参数和锚点。" :
                detectedFormat==format ? "已识别 " + suffix + "，不会重复添加。" :
                detectedFormat.HasValue ? "将按所选格式改用 " + suffix + "。" :
                "发送时会附加 " + suffix + "，不会自动添加 /v1。";
            Hint("AddressGuide",address.IsKeyboardFocused || (!empty && address.Text != original.Address),text);
            address.ToolTip=text;
            System.Windows.Automation.AutomationProperties.SetHelpText(address,text);
        }

        void SetupActions(SettingsClient transport, Action exitForUpdate)
        {
            client = transport;
            filter = Get<TextBox>("Filter");
            list = Get<ListBox>("ModelList");
            picker = Get<Grid>("Picker");
            Get<Grid>("Body").SizeChanged += (s,e) => {
                if (!e.WidthChanged) return;
                Get<StackPanel>("ContextLabel").Visibility = e.NewSize.Width < 370 ? Visibility.Collapsed : Visibility.Visible;
                FitShortcut();
            };
            var format = Get<ComboBox>("Format");
            serviceAddress = original.Address;
            ApiFormat manualFormat = original.Format;
            bool detecting = false;
            address.IsKeyboardFocusWithinChanged += delegate { AddressGuide(); };
            address.TextChanged += delegate {
                string previous = serviceAddress;
                var previousFormat = detectedFormat;
                serviceAddress = original.ReadAddressInput(address.Text,out detectedFormat);
                // Formatting changes such as a trailing slash do not replace a manual choice or a draft.
                if (serviceAddress.Length > 0 && serviceAddress == previous && previousFormat == detectedFormat)
                {
                    AddressGuide();
                    Refresh();
                    return;
                }
                InvalidateModels();
                detecting = true;
                try { format.SelectedIndex = (int)(detectedFormat ?? manualFormat); }
                finally { detecting = false; }
                if (serviceAddress != previous)
                {
                    // Restore only a model we cleared ourselves, never a user's deletion.
                    if (SameService && restoreModel) model.Text = original.Model;
                    else if (original.Configured && previous == original.Address && model.Text == original.Model)
                    {
                        model.Clear();
                        restoreModel = true;
                    }
                    if (!SameService) think.IsChecked = false;
                }
                AddressGuide();
                Refresh();
            };
            format.SelectionChanged += delegate {
                InvalidateModels();
                bool responses = format.SelectedIndex == (int)ApiFormat.Responses;
                if (!detecting) manualFormat = (ApiFormat)format.SelectedIndex;
                AddressGuide();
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
            var fetch = ButtonNamed("FetchModels");
            fetch.PreviewKeyDown += (s,e) => { if (e.Key == Key.Enter && e.IsRepeat) e.Handled = true; };
            fetch.Click += delegate { FetchModels(); };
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
            // Closing the picker restores the default Save button and moves focus to
            // the model field. Keep repeats of that same key from acting on this page.
            bool enterHeld=false, cancelHeld=false;
            View.Deactivated += delegate { enterHeld=cancelHeld=false; };
            View.PreviewKeyUp += (s,e) => {
                if (e.Key==Key.Enter) enterHeld=false;
                if (e.Key==Key.Escape) cancelHeld=false;
            };
            View.PreviewKeyDown += (s,e) => {
                if ((e.Key==Key.Enter && enterHeld) || (e.Key==Key.Escape && cancelHeld)) { e.Handled=true; return; }
                if (picker.Visibility != Visibility.Visible) return;
                if (e.Key==Key.Enter) enterHeld=true;
                if (e.Key == Key.Escape) { cancelHeld=true; e.Handled = true; HidePicker(); }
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
                queriedKeys.Clear();
                password.Clear();
            };
        }

        void SetBusy(bool busy)
        {
            var fetch=ButtonNamed("FetchModels");
            bool canCancel=busy && fetching;
            fetch.IsEnabled = !busy || canCancel;
            fetch.ToolTip = canCancel ? "取消获取，保留当前输入" : "按当前地址和密钥获取模型列表";
            System.Windows.Automation.AutomationProperties.SetName(fetch,canCancel ? "取消获取模型" : "获取模型 ID");
            Get<TextBlock>("FetchLabel").Text = canCancel ? "取消获取" : "获取模型";
            Get<TextBlock>("FetchGlyph").Text = canCancel ? "\uE711" : "\uEA37";
            ButtonNamed("CheckUpdate").IsEnabled = !busy;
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
            if (lookup.Busy) { if (fetching) InvalidateModels(); return; }
            var service = serviceAddress;
            string key;
            try { key = original.ListingKey(service,KeyInput()); }
            catch (ArgumentException e) { Error(e.Message); return; }
            // An unsubmitted draft can be entered first. Once sent, it belongs to that service.
            if (keyEdited) queriedKeys[KeyTag(key)] = service;
            if (RequestingModels != null) RequestingModels();
            Error("");
            RunLookup(true,ct => client.ModelsAsync(service,key,ct),(ids,error) => {
                if (ids == null) { Error(error); return; }
                CancelShortcut();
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
            if (recording) return false;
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
            Get<StackPanel>("Connection").IsEnabled = Get<Expander>("Advanced").IsEnabled = Get<StackPanel>("HeroText").IsEnabled =
                ButtonNamed("Save").IsEnabled = ButtonNamed("Version").IsEnabled = !locked;
            ButtonNamed("DismissUpdate").Content = locked ? "取消" : "稍后";
            ButtonNamed("Release").Visibility = locked ? Visibility.Collapsed : Visibility.Visible;
        }

        bool Unsaved()
        {
            return address.Text != original.Address || model.Text != original.Model || keyEdited ||
                shortcut != original.Hotkey || think.IsChecked != original.Thinking ||
                smartSearch.IsChecked != original.SmartSearch || Get<ComboBox>("Format").SelectedIndex != (int)original.Format;
        }

        void DownloadUpdate(Action exitForUpdate)
        {
            if (recording || update == null || !update.CanInstall || lookup.Busy || Installing) return;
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
