using System;
using System.IO;

namespace HuaZhi
{
    static class ReleaseInfo
    {
        public static readonly Version Current = new Version(typeof(ReleaseInfo).Assembly.GetName().Version.ToString(3));

        // Versions before 1.2 had a protected profile but no version marker. Never rewrite that profile here.
        public static bool RecordVersion(string settingsPath)
        {
            if (!File.Exists(settingsPath)) return false;
            try
            {
                string path = Path.Combine(Path.GetDirectoryName(settingsPath),"last-version.txt");
                var file = new FileInfo(path);
                if (file.Exists)
                {
                    if (file.Length > 64 || (file.Attributes & FileAttributes.ReparsePoint) != 0) return false;
                    Version seen;
                    if (Version.TryParse(File.ReadAllText(path).Trim(),out seen) && seen >= Current) return false;
                }
                File.WriteAllText(path,Current.ToString());
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }
    }

    sealed class WhatsNewWindow : PanelWindow
    {
        public WhatsNewWindow() : base("WhatsNew")
        {
            Get<System.Windows.Controls.TextBlock>("ReleaseTitle").Text = "v" + ReleaseInfo.Current + " 更新说明";
            ButtonNamed("GotIt").Click += delegate { View.Close(); };
        }
    }
}
