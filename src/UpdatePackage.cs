using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace HuaZhi
{
    sealed class UpdatePackage
    {
        const int MaxSize = 16 * 1024 * 1024;
        public readonly Version Version;
        public Uri Download { get; private set; }
        public int Size { get; private set; }
        string digest;
        public bool CanInstall { get { return Download != null && Version > ReleaseInfo.Current; } }

        public UpdatePackage(Version version) { Version = version; }

        public static Version ParseTag(string tag)
        {
            Version version;
            if (tag == null || !Regex.IsMatch(tag,@"\A[vV]?[0-9]+\.[0-9]+\.[0-9]+\z") ||
                !Version.TryParse(tag.TrimStart('v','V'),out version))
                throw new ChatError("无法识别正式版版本号。");
            return version;
        }

        public static UpdatePackage FromRelease(Dictionary<string,object> result)
        {
            object value;
            string tag = result.TryGetValue("tag_name",out value) ? value as string : null;
            if ((result.TryGetValue("draft",out value) && !false.Equals(value)) ||
                (result.TryGetValue("prerelease",out value) && !false.Equals(value)))
                throw new ChatError("无法识别正式版版本号。");
            Version version = ParseTag(tag);
            var package = new UpdatePackage(version);
            var assets = result.TryGetValue("assets",out value) ? value as object[] : null;
            if (assets == null || version <= ReleaseInfo.Current) return package;
            foreach (var item in assets)
            {
                var asset = item as Dictionary<string,object>;
                if (asset == null) continue;
                string name = asset.TryGetValue("name",out value) ? value as string : null;
                string hash = asset.TryGetValue("digest",out value) ? value as string : null;
                string url = asset.TryGetValue("browser_download_url",out value) ? value as string : null;
                if (name == null || !Regex.IsMatch(name,@"\AHuaZhi[.a-zA-Z0-9_-]*\.(zip|exe)\z",RegexOptions.IgnoreCase) ||
                    Regex.IsMatch(name,"arm|x86|win32|setup|installer",RegexOptions.IgnoreCase) ||
                    url != "https://github.com/C-i-Q/HuaZhi/releases/download/" + tag + "/" + name ||
                    hash == null || !Regex.IsMatch(hash,@"\Asha256:[0-9A-Fa-f]{64}\z") ||
                    !asset.TryGetValue("size",out value) || !(value is int) || (int)value <= 0 || (int)value > MaxSize) continue;
                package.Download = new Uri(url);
                package.Size = (int)value;
                package.digest = hash.Substring(7);
                if (name.EndsWith(".zip",StringComparison.OrdinalIgnoreCase)) break;
            }
            return package;
        }

        public byte[] Verify(byte[] bytes)
        {
            if (!CanInstall || bytes.Length != Size) throw new InvalidDataException();
            using (var sha = SHA256.Create())
                if (!string.Equals(BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-",""),digest,StringComparison.OrdinalIgnoreCase))
                    throw new ChatError("更新包校验失败，已保留当前版本。");
            if (Download.AbsolutePath.EndsWith(".exe",StringComparison.OrdinalIgnoreCase)) return bytes;
            // Never extract archive paths. Only read the single program entry into bounded memory.
            using (var zip = new ZipArchive(new MemoryStream(bytes,false),ZipArchiveMode.Read))
            {
                ZipArchiveEntry program = null;
                foreach (var entry in zip.Entries)
                {
                    if (!entry.Name.Equals("HuaZhi.exe",StringComparison.OrdinalIgnoreCase)) continue;
                    if (program != null || entry.Length <= 0 || entry.Length > MaxSize ||
                        !Regex.IsMatch(entry.FullName,@"\A(?:[A-Za-z0-9_-][A-Za-z0-9_.-]*/)?HuaZhi\.exe\z",RegexOptions.IgnoreCase))
                        throw new InvalidDataException();
                    program = entry;
                }
                if (program == null) throw new InvalidDataException();
                using (var reader = new BinaryReader(program.Open()))
                {
                    var exe = reader.ReadBytes((int)program.Length);
                    if (exe.Length != program.Length || reader.BaseStream.ReadByte() != -1) throw new InvalidDataException();
                    return exe;
                }
            }
        }
    }
}
