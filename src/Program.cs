using System;
using System.Drawing;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace HuaZhi
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--after-update" && !UpdateInstaller.Resume(args)) return;
            bool first;
            using (var instance = new Mutex(true, @"Local\HuaZhi.323B0785-203C-4C33-90DF-54160C1EF09B", out first))
            {
                if (!first) { Hotkeys.OpenExisting(); return; }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                try
                {
                    using (var tray = new Tray(Settings.PathName,null)) Application.Run(tray);
                }
                catch (Exception)
                {
                    MessageBox.Show("划知无法继续运行。请检查系统组件或重新启动应用。", "划知", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
                finally { instance.ReleaseMutex(); }
            }
        }
    }

    sealed class TrayState
    {
        public bool Selecting { get; private set; }
        public bool BeginSelection(Settings settings)
        {
            if (Selecting || settings.ResolveKey().Length == 0) return false;
            Selecting = true;
            return true;
        }
        public void EndSelection() { Selecting = false; }
    }

    sealed class Tray : ApplicationContext
    {
        readonly TrayState state = new TrayState();
        readonly Hotkeys hotkeys = new Hotkeys();
        readonly ContextMenuStrip menu = new ContextMenuStrip();
        readonly NotifyIcon tray;
        readonly Icon icon;
        readonly ToolStripMenuItem explain;
        readonly string settingsPath;
        readonly HttpMessageHandler updateHandler;
        CancellationTokenSource updateCheck;
        UpdatePackage latest;
        string updateError;
        Settings settings = new Settings();
        SettingsWindow editor;
        WhatsNewWindow notes;
        QuestionWindow prompt;
        AnswerWindow answer;
        Chat chat;
        bool exiting;

        public Tray(string settingsPath, HttpMessageHandler updateHandler)
        {
            this.settingsPath = settingsPath;
            this.updateHandler = updateHandler;
            icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            explain = new ToolStripMenuItem("框选解读");
            menu.Items.Add(explain);
            menu.Items.Add("设置…", null, delegate { ShowSettings(""); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("退出划知", null, delegate { if (editor == null || !editor.Installing) ExitThread(); });
            tray = new NotifyIcon { Icon = icon, Text = "划知", ContextMenuStrip = menu, Visible = true };
            tray.MouseDoubleClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Choose(); };
            tray.BalloonTipClicked += delegate { ShowSettings(""); };
            explain.Click += delegate { menu.BeginInvoke(new Action(Choose)); };
            hotkeys.Triggered += Choose;
            hotkeys.OpenRequested += delegate {
                if (prompt != null) prompt.View.Activate();
                else if (answer != null) answer.View.Activate();
                else ShowSettings("");
            };
            Application.Idle += Start;
        }

        void Start(object sender, EventArgs e)
        {
            Application.Idle -= Start;
            CheckOnLaunch();
            try { settings = Settings.Load(settingsPath); }
            catch (Exception) { ShowSettings("设置文件或密钥不可用，请重新配置。"); return; }
            if (settings.ResolveKey().Length == 0) { ShowSettings(""); return; }
            try { hotkeys.Apply(settings.Hotkey, delegate {}); }
            catch (InvalidOperationException) { ShowSettings("快捷键已被占用，请换一个。也可以双击托盘图标框选。"); return; }
            Updated();
            if (ReleaseInfo.RecordVersion(settingsPath)) ShowNotes();
        }

        async void CheckOnLaunch()
        {
            // One check per process. Never construct a WPF window just to announce a release.
            using (var stop = new CancellationTokenSource())
            {
                updateCheck = stop;
                try
                {
                    latest = await Task.Run(async delegate {
                        using (var client = new SettingsClient(updateHandler))
                            return await client.CheckAsync(stop.Token).ConfigureAwait(false);
                    });
                }
                catch (OperationCanceledException) { return; }
                catch (ChatError e) { updateError = e.Message; }
                catch (Exception) { updateError = "暂时无法检查更新。"; }
                finally { updateCheck = null; }
            }
            if (exiting) return;
            if (editor != null) editor.ShowUpdate(latest,updateError);
            else if (latest != null && latest.CanInstall)
                tray.ShowBalloonTip(5000,"划知 v" + latest.Version + " 可用","点击查看更新，可选择立即更新或稍后再说。",ToolTipIcon.None);
        }

        void ShowNotes()
        {
            notes = new WhatsNewWindow();
            notes.View.Closed += delegate { notes = null; };
            notes.ShowNear(null);
        }

        void Updated()
        {
            explain.ShortcutKeyDisplayString = settings.Hotkey;
            tray.Text = "划知  ·  " + settings.Hotkey + "  框选解读";
        }

        void ShowSettings(string warning)
        {
            if (state.Selecting || exiting) return;
            if (editor != null) { editor.View.Activate(); return; }
            if (notes != null) notes.View.Close();
            if (prompt != null) prompt.View.Close();
            if (answer != null) answer.View.Close();
            editor = new SettingsWindow(settings, changed => {
                hotkeys.Apply(changed.Hotkey, () => changed.Save(settingsPath));
                settings = changed;
                ReleaseInfo.RecordVersion(settingsPath);
                Updated();
                tray.ShowBalloonTip(3000, "划知已就绪", "按 " + settings.Hotkey + " 拖选，回车直接解释，也可以先输入问题。", ToolTipIcon.None);
            },null,ExitThread);
            if (latest != null || updateError != null) editor.ShowUpdate(latest,updateError);
            if (warning.Length != 0) editor.Warn(warning);
            editor.View.Closed += delegate { editor = null; };
            editor.ShowNear(null);
        }

        void Choose()
        {
            if (state.Selecting || exiting) return;
            if (editor != null) { editor.View.Activate(); return; }
            if (!state.BeginSelection(settings)) { ShowSettings(""); return; }
            if (notes != null) notes.View.Close();
            Bitmap cut = null;
            try
            {
                if (prompt != null) prompt.View.Close();
                if (answer != null) answer.View.Close();
                menu.Close();
                Rectangle area;
                cut = Selection.Pick(out area);
                if (cut == null || exiting) return;
                prompt = new QuestionWindow(cut, Explain, settings.SmartSearch);
                cut = null; // The input window owns the crop until submit or cancellation.
                prompt.View.Closed += delegate { prompt = null; };
                prompt.ShowSelection(area);
            }
            catch (Exception)
            {
                if (prompt != null) prompt.View.Close();
                tray.ShowBalloonTip(4000, "划知无法读取选区", "请检查屏幕状态和分辨率，然后重试。", ToolTipIcon.Warning);
            }
            finally
            {
                if (cut != null) cut.Dispose();
                state.EndSelection();
            }
        }

        void Explain(Bitmap cut, string text, SelectionPreview preview, bool smartSearch)
        {
            try
            {
                if (exiting || editor != null) return;
                if (chat == null) chat = new Chat();
                answer = new AnswerWindow(settings, chat, () => ShowSettings(""), Choose, smartSearch);
                answer.View.Closed += delegate { answer = null; };
                answer.ShowNear(preview.Bounds, preview);
                preview = null;
                if (answer == null) return;
                answer.Begin(cut, text);
                cut = null; // Encoding worker now owns the submitted image.
            }
            catch (Exception)
            {
                if (answer != null) answer.View.Close();
                tray.ShowBalloonTip(4000, "划知", "无法打开回答窗，请重新框选。", ToolTipIcon.Warning);
            }
            finally
            {
                if (cut != null) cut.Dispose();
                if (preview != null) preview.Dispose();
            }
        }

        // Keep WPF out of the tray-only shutdown path as well as startup.
        void ClosePanels()
        {
            if (notes != null) notes.View.Close();
            if (prompt != null) prompt.View.Close();
            if (answer != null) answer.View.Close();
            if (editor != null) editor.View.Close();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && !exiting)
            {
                exiting = true;
                if (updateCheck != null) updateCheck.Cancel();
                Application.Idle -= Start;
                hotkeys.Dispose();
                if (notes != null || prompt != null || answer != null || editor != null) ClosePanels();
                if (chat != null) chat.Dispose();
                tray.Visible = false;
                tray.Dispose();
                menu.Dispose();
                icon.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
