using System;
using System.Drawing;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HuaZhi
{
    static partial class Checks
    {
        const string Service = "https://api.example.invalid/v1";
        const string Fake = "test-only-0123456789";

        static Settings Config(string address = Service)
        {
            return new Settings().Edit(address, "demo-vision", "Alt + Q", false, Fake);
        }

        static void TestNewUserMustProvideAllConnectionDetails()
        {
            string path = Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"),"settings.dat");
            var fresh = Settings.Load(path);
            Equal("",fresh.Address);
            Equal("",fresh.Model);
            Equal("",fresh.ResolveKey());
            Equal(false,fresh.Thinking);
            Equal(false,fresh.SmartSearch);
            Equal(false,new TrayState().BeginSelection(fresh));
            Throws<ArgumentException>(() => fresh.Edit("", "vision", "Alt+Q", false, Fake));
            Throws<ArgumentException>(() => fresh.Edit(Service, "", "Alt+Q", false, Fake));
            Throws<ArgumentException>(() => fresh.Edit(Service, "vision", "Alt+Q", false, ""));
            Equal(false,File.Exists(path));
        }

        static void TestOnlyProtectedProfileCanSupplyExistingKeyReference()
        {
            string dir = Path.Combine(Path.GetTempPath(),"HuaZhi-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir,"settings.dat");
            string variable = "TEST_" + Guid.NewGuid().ToString("N") + "_API_KEY";
            try
            {
                Directory.CreateDirectory(dir);
                Environment.SetEnvironmentVariable(variable,Fake);
                Equal("",Settings.Load(path).ResolveKey());
                using (var buf = new MemoryStream())
                using (var w = new BinaryWriter(buf,Encoding.UTF8))
                {
                    w.Write(1); w.Write(Service); w.Write("personal-model"); w.Write("Ctrl + Alt + Q");
                    w.Write(true); w.Write(variable); w.Write(""); w.Flush();
                    File.WriteAllBytes(path,ProtectedData.Protect(buf.ToArray(),null,DataProtectionScope.CurrentUser));
                }
                var loaded = Settings.Load(path);
                Equal(ApiFormat.ChatCompletions,loaded.Format);
                Equal(false,loaded.SmartSearch);
                Equal(Fake,loaded.ResolveKey());
                Equal(Fake,loaded.ListingKey(Service,""));
                Equal(true,loaded.Thinking);
                Equal("personal-model",loaded.Model);
                Equal("Ctrl + Alt + Q",loaded.Hotkey);
                Settings edited=null;
                var window=new SettingsWindow(loaded,s=>edited=s).View;
                RecordKeys(window,System.Windows.Input.Key.LeftCtrl,System.Windows.Input.Key.J);
                Click(window,"Save");
                Equal("Ctrl + J",edited.Hotkey);
                edited.Save(path);
                Equal(Fake,Settings.Load(path).ResolveKey());
                Environment.SetEnvironmentVariable(variable,"rotated");
                Equal("rotated",Settings.Load(path).ResolveKey());
                Throws<ArgumentException>(() => edited.Edit("https://other.invalid/v1", "demo", "Ctrl+J",false,""));
                var replaced = edited.Edit(Service,"demo","Ctrl+J",false,"new-key");
                Equal("new-key",replaced.ResolveKey());
                Environment.SetEnvironmentVariable(variable,null);
                Equal("",edited.ResolveKey());
                var missing=new SettingsWindow(edited,s=>{}).View;
                Equal(System.Windows.Visibility.Visible,Field<System.Windows.Controls.TextBlock>(missing,"KeyHint").Visibility);
                missing.Close();
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable,null);
                if (Directory.Exists(dir)) Directory.Delete(dir,true);
            }
        }

        static void TestFormatRoundTrip()
        {
            string dir = Path.Combine(Path.GetTempPath(),"HuaZhi-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir,"settings.dat");
            try
            {
                Directory.CreateDirectory(dir);
                using (var buf = new MemoryStream())
                using (var w = new BinaryWriter(buf,Encoding.UTF8))
                {
                    w.Write(2); w.Write(Service); w.Write("vision"); w.Write("Ctrl + Alt + Q");
                    w.Write(false); w.Write(""); w.Write(Fake); w.Write(true); w.Flush();
                    File.WriteAllBytes(path,ProtectedData.Protect(buf.ToArray(),null,DataProtectionScope.CurrentUser));
                }
                var loaded = Settings.Load(path);
                Equal(ApiFormat.ChatCompletions,loaded.Format);
                Equal(Service + "/chat/completions",loaded.Endpoint.AbsoluteUri);
                loaded.Edit(Service,loaded.Model,loaded.Hotkey,true,"",format:ApiFormat.Responses).Save(path);
                var saved = Settings.Load(path);
                Equal(ApiFormat.Responses,saved.Format);
                Equal(Service + "/responses",saved.Endpoint.AbsoluteUri);
                Equal(true,saved.SmartSearch);
                Equal(true,saved.Thinking);
                Equal("Ctrl + Alt + Q",saved.Hotkey);
                Equal(Fake,saved.ResolveKey());
                Equal(ApiFormat.Responses,saved.Edit(Service,"other",saved.Hotkey,false,"").Format);
                Equal(Service + "/chat/completions",saved.Edit(Service,"other",saved.Hotkey,false,"",format:ApiFormat.ChatCompletions).Endpoint.AbsoluteUri);
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }

        static void TestModelListingNeedsAddressAndKeyButNoModel()
        {
            var fresh = new Settings();
            Equal(Fake,fresh.ListingKey(Service,Fake));
            Throws<ArgumentException>(() => fresh.ListingKey(Service,""));
            Throws<ArgumentException>(() => fresh.ListingKey("http://host/v1",Fake));
            Throws<ArgumentException>(() => fresh.ListingKey(Service,"a\nb"));
            var previous = Config();
            Equal(Fake,previous.ListingKey("https://API.example.invalid:443/v1/",""));
            Equal("new-key",previous.ListingKey(Service,"new-key"));
            Throws<ArgumentException>(() => previous.ListingKey(Service+"/other",""));
            Throws<ArgumentException>(() => previous.ListingKey("https://other.invalid/v1",""));
        }

        static void TestSmartSearchPreferenceStaysInLocalProfile()
        {
            string dir = Path.Combine(Path.GetTempPath(),"HuaZhi-" + Guid.NewGuid().ToString("N"));
            string path = Path.Combine(dir,"settings.dat");
            try
            {
                var options = Config().Edit(Service,"vision","Ctrl+Alt+Q",true,"",true);
                options.Save(path);
                var saved = Settings.Load(path);
                Equal(true,saved.SmartSearch);
                Equal(true,saved.Thinking);
                Equal(Fake,saved.ResolveKey());
                Equal("Ctrl + Alt + Q",saved.Hotkey);
                Equal(false,Settings.Load(Path.Combine(dir,"unconfigured.dat")).SmartSearch);
                saved.Edit(Service,saved.Model,saved.Hotkey,true,"",false).Save(path);
                Equal(false,Settings.Load(path).SmartSearch);
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir,true); }
        }

        static void TestHotkeyRejectsTypingAndDuplicateModifiers()
        {
            Equal("Alt + Q", Shortcut.Parse("alt+q").ToString());
            Equal(6, Shortcut.Parse("shift + ctrl + A").Modifiers);
            Equal(0x78, Shortcut.Parse("Ctrl + F9").Key);
            Equal(0x31, Shortcut.Parse("Alt+1").Key);
            foreach (var value in new[] { "A", "Shift + Q", "Alt+Alt+Q", "Ctrl+", "Ctrl+A+B", "Ctrl+F25", "Alt+Tab" })
                Throws<ArgumentException>(() => Shortcut.Parse(value));
        }

        static void TestSecretBoundToAddress()
        {
            Settings first = Config();
            Equal(Service + "/chat/completions", first.Endpoint.AbsoluteUri);
            Equal(Fake, first.Edit(Service + "/", "x", "Ctrl+A", true, "").ResolveKey());
            foreach (string url in new[] { "https://other.invalid/v1", Service + "/other", Service + ".example.com" })
                Throws<ArgumentException>(() => first.Edit(url, "x", "Ctrl+A", false, ""));
            foreach (string url in new[] { "http://host/v1", "https://key@host/v1", Service + "?a", Service + "#b", "" })
                Throws<ArgumentException>(() => Config(url));
            Equal("new", first.Edit("https://other.invalid/v1", "x", "Ctrl+A", false, "new").ResolveKey());
        }

        static void TestCanonicalEndpointAndLookalikeHost()
        {
            var edit = Config().Edit("https://API.example.invalid:443/v1/", "demo-vision", "Alt+Q", true, "");
            Equal(Service + "/chat/completions", edit.Endpoint.AbsoluteUri);
            Equal(Fake, edit.ResolveKey());
            Throws<ArgumentException>(() => edit.Edit("https://api.example.invalid.lookalike.invalid/v1", "x", "Alt+Q", false, ""));
        }

        static void TestProtectedAtomicRoundTrip()
        {
            string dir = Path.Combine(Path.GetTempPath(), "HuaZhi-" + Guid.NewGuid().ToString("N"));
            string file = Path.Combine(dir, "settings.dat");
            try
            {
                Config().Save(file);
                Config().Edit(Service, "demo", "ctrl + F3", true, "").Save(file);
                byte[] raw = File.ReadAllBytes(file);
                Equal(false, Encoding.UTF8.GetString(raw).Contains(Fake));
                Settings loaded = Settings.Load(file);
                Equal(Fake, loaded.ResolveKey());
                Equal("Ctrl + F3", loaded.Hotkey);
                Equal(true, loaded.Thinking);
                Equal("demo", loaded.Model);
                Equal(1, Directory.GetFiles(dir).Length);
                raw[raw.Length / 2] ^= 1;
                File.WriteAllBytes(file, raw);
                Throws<CryptographicException>(() => Settings.Load(file));
            }
            finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
        }

        static void TestReverseDragAndBounds()
        {
            var bounds = new Rectangle(-1920, -200, 4480, 1640);
            Equal(new Rectangle(-50, -90, 80, 120), RegionMath.Selection(new Point(30, 30), new Point(-50, -90), bounds));
            Equal(new Rectangle(-1920, -200, 8, 8), RegionMath.Selection(new Point(-2020, -210), new Point(-1912, -192), bounds));
            Equal(Rectangle.Empty, RegionMath.Selection(new Point(0, 0), new Point(7, 400), bounds));
            Equal(Rectangle.Empty, RegionMath.Selection(new Point(4, 3), new Point(4, 3), bounds));
        }

        static void TestNoNeighbourPixelsInDeliveredImage()
        {
            var desktop = new Rectangle(-40, -12, 80, 60);
            using (var snapshot = new Bitmap(80, 60))
            {
                using (var g = Graphics.FromImage(snapshot))
                {
                    g.Clear(Color.Magenta);
                    g.FillRectangle(Brushes.DarkGreen, 34, 14, 20, 12);
                }
                Throws<ArgumentException>(() => RegionMath.Crop(snapshot, desktop, new Rectangle(-42, 0, 12, 12)));
                using (Bitmap cut = RegionMath.Crop(snapshot, desktop, new Rectangle(-6, 2, 20, 12)))
                {
                    snapshot.SetPixel(34, 14, Color.Magenta);
                    string data = RegionMath.Encode(cut);
                    Equal(true, data.StartsWith("data:image/png;base64,"));
                    using (var buffer = new MemoryStream(Convert.FromBase64String(data.Split(',')[1])))
                    using (var result = new Bitmap(buffer))
                    {
                        Equal(new Size(20, 12), result.Size);
                        for (int i = 0; i < 20; i++) for (int j = 0; j < 12; j++)
                            Equal(Color.DarkGreen.ToArgb(), result.GetPixel(i, j).ToArgb());
                    }
                }
            }
        }

        static void TestLargeSelectionScaledProportionally()
        {
            using (var source = new Bitmap(128, 4096))
            using (var buffer = new MemoryStream(Convert.FromBase64String(RegionMath.Encode(source).Split(',')[1])))
            using (var result = new Bitmap(buffer)) Equal(new Size(64, 2048), result.Size);
        }

        static void TestPlaceInsideSmallOrNegativeWorkspace()
        {
            var work = new Rectangle(-1000, -100, 980, 700);
            var selected = new Rectangle(-200, 460, 170, 140);
            var answer = RegionMath.Place(selected, new Size(430, 400), work);
            Equal(true, work.Contains(answer));
            Equal(false, answer.IntersectsWith(selected));
            Equal(true, work.Contains(RegionMath.Place(work, new Size(1240, 900), work)));
        }
    }
}
