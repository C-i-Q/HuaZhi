using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace HuaZhi
{
    enum ApiFormat { ChatCompletions, Responses }

    sealed class Settings
    {
        public static readonly string PathName = Path.Combine(Environment.GetFolderPath(
            Environment.SpecialFolder.LocalApplicationData), "HuaZhi", "settings.dat");

        public string Address { get; private set; }
        public string Model { get; private set; }
        public string Hotkey { get; private set; }
        public bool Thinking { get; private set; }
        public bool SmartSearch { get; private set; }
        public ApiFormat Format { get; private set; }
        string variable, secret;
        public Uri Endpoint { get { return new Uri(Address + ApiPath(Format)); } }
        public static string ApiPath(ApiFormat format) { return format == ApiFormat.Responses ? "/responses" : "/chat/completions"; }
        public bool Configured { get { return Address.Length != 0 && Model.Length != 0 && (secret.Length != 0 || variable.Length != 0); } }

        public Settings()
        {
            Address = Model = variable = secret = "";
            Hotkey = Shortcut.Default;
        }

        public string ResolveKey()
        {
            if (!Configured) return "";
            if (variable.Length == 0) return secret;
            // Only a binding already saved in this user's protected profile can reach here.
            return (Environment.GetEnvironmentVariable(variable) ?? "").Trim();
        }

        public static string NormalizeAddress(string address)
        {
            Uri uri;
            address = address.Trim().TrimEnd('/');
            if (!Uri.TryCreate(address, UriKind.Absolute, out uri) || uri.Scheme != Uri.UriSchemeHttps ||
                uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "" || address.Length > 2048 ||
                address.IndexOfAny(new[] { '\r', '\n', '\\' }) >= 0)
                return "";
            return uri.AbsoluteUri.TrimEnd('/');
        }

        // Only interpret an explicitly entered URL. Stored addresses are already base URLs.
        public string ReadAddressInput(string text, out ApiFormat? detected)
        {
            detected = null;
            string normalized = NormalizeAddress(text);
            if (normalized.Length == 0 || normalized == Address) return normalized;
            string path = new Uri(normalized).AbsolutePath;
            foreach (var format in new[] { ApiFormat.ChatCompletions, ApiFormat.Responses })
            {
                string suffix = ApiPath(format);
                if (!path.EndsWith(suffix,StringComparison.Ordinal)) continue;
                detected = format;
                return normalized.Substring(0,normalized.Length - suffix.Length).TrimEnd('/');
            }
            return normalized;
        }

        // Model discovery is also available before a model or a valid hotkey has been selected.
        public string ListingKey(string address, string input)
        {
            string normalized = NormalizeAddress(address);
            string key = input.Trim();
            if (key.Length == 0 && normalized == Address && Configured) key = ResolveKey();
            ValidateConnection(normalized, "", key);
            return key;
        }

        public Settings Edit(string address, string model, string hotkey, bool thinking, string input,
                             bool? smartSearch = null, ApiFormat? format = null)
        {
            string normalized = NormalizeAddress(address);
            string key = input.Trim();
            bool keep = key.Length == 0 && normalized == Address && Configured;
            var changed = Create(normalized, model, hotkey, thinking, keep ? variable : "", keep ? secret : key);
            changed.SmartSearch = smartSearch ?? SmartSearch;
            changed.Format = format ?? Format;
            if (changed.ResolveKey().Length == 0) throw new ArgumentException("原密钥不可用，请重新填写 API 密钥。");
            return changed;
        }

        internal static void ValidateConnection(string address, string binding, string key)
        {
            if (address == "") throw new ArgumentException("请填写 HTTPS 接口地址，不含账号、参数或锚点。");
            if (binding.Length != 0 && (key.Length != 0 || binding.Length > 128 ||
                !System.Text.RegularExpressions.Regex.IsMatch(binding, @"\A[A-Za-z_][A-Za-z0-9_]*_API_KEY\z")))
                throw new InvalidDataException();
            if (binding == "" && key.Length == 0) throw new ArgumentException("请填写此接口的 API 密钥。");
            if (key.Length > 8192 || key.IndexOfAny(new[] { '\r', '\n', ' ', '\t' }) >= 0)
                throw new ArgumentException("请检查密钥是否完整、有无多余空格。");
        }

        static Settings Create(string address, string model, string hotkey, bool thinking, string binding, string key)
        {
            ValidateConnection(address,binding,key);
            model = model.Trim();
            if (model.Length == 0 || model.Length > 200 || model.IndexOfAny(new[] { '\r', '\n' }) >= 0)
                throw new ArgumentException("请填写有效的模型 ID。");
            return new Settings { Address = address, Model = model, Hotkey = Shortcut.Parse(hotkey).ToString(),
                Thinking = thinking, variable = binding, secret = key };
        }

        public void Save(string path)
        {
            byte[] bytes;
            using (var ms = new MemoryStream())
            using (var writer = new BinaryWriter(ms, Encoding.UTF8))
            {
                writer.Write(3);
                writer.Write(Address); writer.Write(Model); writer.Write(Hotkey);
                writer.Write(Thinking); writer.Write(variable); writer.Write(secret);
                writer.Write(SmartSearch);
                writer.Write((byte)Format);
                writer.Flush();
                bytes = ProtectedData.Protect(ms.ToArray(), null, DataProtectionScope.CurrentUser);
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp, bytes);
                if (File.Exists(path)) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        public static Settings Load(string path)
        {
            if (!File.Exists(path)) return new Settings();
            if (new FileInfo(path).Length > 65536) throw new InvalidDataException();
            byte[] bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), null, DataProtectionScope.CurrentUser);
            using (var reader = new BinaryReader(new MemoryStream(bytes), Encoding.UTF8))
            {
                int version = reader.ReadInt32();
                if (version < 1 || version > 3) throw new InvalidDataException();
                var settings = Create(NormalizeAddress(reader.ReadString()), reader.ReadString(), reader.ReadString(),
                    reader.ReadBoolean(), reader.ReadString(), reader.ReadString());
                settings.SmartSearch = version >= 2 && reader.ReadBoolean();
                if (version >= 3)
                {
                    settings.Format = (ApiFormat)reader.ReadByte();
                    if (!Enum.IsDefined(typeof(ApiFormat),settings.Format)) throw new InvalidDataException();
                }
                return settings;
            }
        }
    }

    sealed class Shortcut
    {
        public const string Default = "Alt + Q";
        public int Modifiers { get; private set; }
        public int Key { get; private set; }
        string label;

        public static Shortcut Parse(string text)
        {
            string[] parts = text.ToUpperInvariant().Split('+');
            int flags = 0, key = 0, fn;
            var invalid = new ArgumentException("请用 Ctrl 或 Alt 搭配字母、数字或 F1–F11，可加 Shift。");
            for (int i = 0; i < parts.Length - 1; i++)
            {
                string modifier = parts[i].Trim();
                int bit = modifier == "ALT" ? 1 : modifier == "CTRL" ? 2 : modifier == "SHIFT" ? 4 : 0;
                if (bit == 0 || (flags & bit) != 0) throw invalid;
                flags |= bit;
            }
            string last = parts[parts.Length - 1].Trim();
            if (last.Length == 1 && ((last[0] >= 'A' && last[0] <= 'Z') || (last[0] >= '0' && last[0] <= '9')))
                key = last[0];
            else if (last.StartsWith("F", StringComparison.Ordinal) && int.TryParse(last.Substring(1), out fn)
                && fn >= 1 && fn <= 11 && last == "F" + fn) key = 0x6F + fn;
            if (key == 0 || (flags & 3) == 0 || (flags == 1 && key == 0x73)) throw invalid;
            return new Shortcut { Modifiers = flags, Key = key, label = last };
        }

        public override string ToString()
        {
            return ((Modifiers & 2) != 0 ? "Ctrl + " : "") + ((Modifiers & 1) != 0 ? "Alt + " : "") +
                   ((Modifiers & 4) != 0 ? "Shift + " : "") + label;
        }
    }
}
