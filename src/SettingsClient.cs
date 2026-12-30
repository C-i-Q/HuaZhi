using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace HuaZhi
{
    // One short-lived anonymous check on startup. All other requests require a user action.
    sealed class SettingsClient : IDisposable
    {
        const string Latest = "https://api.github.com/repos/C-i-Q/HuaZhi/releases/latest";
        const string Releases = "https://github.com/C-i-Q/HuaZhi/releases/";
        const int MaxBytes = 2 * 1024 * 1024;
        readonly HttpClient client;

        public SettingsClient(HttpMessageHandler handler = null)
        {
            client = new HttpClient(handler ?? new HttpClientHandler {
                AllowAutoRedirect = false, UseCookies = false, UseDefaultCredentials = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            },handler == null) { Timeout = Timeout.InfiniteTimeSpan };
        }

        public void Dispose() { client.Dispose(); }

        public async Task<string[]> ModelsAsync(string address, string key, CancellationToken stop)
        {
            string service = Settings.NormalizeAddress(address);
            try { Settings.ValidateConnection(service,"",key); }
            catch (ArgumentException e) { throw new ChatError(e.Message); }
            var result = await GetAsync(service + "/models",key,stop).ConfigureAwait(false);
            object data;
            var items = result.TryGetValue("data",out data) ? data as object[] : null;
            var names = new SortedSet<string>(StringComparer.Ordinal);
            if (items != null) foreach (var item in items)
            {
                var entry = item as Dictionary<string,object>;
                object value;
                if (entry == null || !entry.TryGetValue("id",out value)) continue;
                var id = value as string;
                if (string.IsNullOrWhiteSpace(id) || id.Length > 200 || Regex.IsMatch(id,@"[\p{Cc}\p{Cf}\p{Zl}\p{Zp}]") ||
                    id == key || (key.Length >= 8 && id.Contains(key))) continue;
                names.Add(id.Trim());
            }
            stop.ThrowIfCancellationRequested();
            if (names.Count == 0) throw new ChatError("接口没有返回可用的模型 ID，请手动填写。");
            var models = new string[names.Count];
            names.CopyTo(models);
            return models;
        }

        public async Task<UpdatePackage> CheckAsync(CancellationToken stop)
        {
            // The official release page redirects to its stable tag. Read only this header in the common case.
            Version version;
            await Chat.Gate.WaitAsync(stop).ConfigureAwait(false);
            try
            {
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
                using (var request = new HttpRequestMessage(HttpMethod.Head,Releases+"latest"))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(5));
                    request.Headers.UserAgent.ParseAdd("HuaZhi/" + ReleaseInfo.Current);
                    using (var response = await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,limit.Token).ConfigureAwait(false))
                    {
                        int code = (int)response.StatusCode;
                        Uri location = response.Headers.Location;
                        const string prefix = Releases+"tag/";
                        if (code < 300 || code >= 400 || location == null || !location.IsAbsoluteUri ||
                            !location.AbsoluteUri.StartsWith(prefix,StringComparison.OrdinalIgnoreCase))
                            throw new ChatError("无法读取正式版版本号，稍后启动时会再次检查。");
                        version = UpdatePackage.ParseTag(location.AbsoluteUri.Substring(prefix.Length));
                    }
                }
            }
            catch (ChatError) { throw; }
            catch (Exception)
            {
                stop.ThrowIfCancellationRequested();
                throw new ChatError("暂时无法检查更新，请检查网络连接。");
            }
            finally { Chat.Gate.Release(); }
            if (version <= ReleaseInfo.Current) return new UpdatePackage(version);
            var offer = await LatestAsync(stop).ConfigureAwait(false);
            if (offer.Version != version) throw new ChatError("版本信息正在同步，稍后启动时会再次检查。");
            return offer;
        }

        public async Task<UpdatePackage> LatestAsync(CancellationToken stop)
        {
            var result = await GetAsync(Latest,null,stop).ConfigureAwait(false);
            return UpdatePackage.FromRelease(result);
        }

        static bool IsAssetHost(Uri uri)
        {
            return uri != null && uri.IsAbsoluteUri && uri.Scheme == Uri.UriSchemeHttps && uri.IsDefaultPort &&
                uri.UserInfo == "" && uri.Fragment == "" && (uri.Host == "release-assets.githubusercontent.com" ||
                uri.Host == "objects.githubusercontent.com" || uri.Host == "github-releases.githubusercontent.com");
        }

        public async Task<byte[]> DownloadAsync(UpdatePackage package, CancellationToken stop, Action<int> progress)
        {
            if (!package.CanInstall) throw new ChatError("此版本没有可验证的更新包。");
            await Chat.Gate.WaitAsync(stop).ConfigureAwait(false);
            try
            {
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(90));
                    var ct = limit.Token;
                    Uri url = package.Download;
                    for (int hop=0;hop<=2;hop++)
                    using (var request = new HttpRequestMessage(HttpMethod.Get,url))
                    {
                        request.Headers.UserAgent.ParseAdd("HuaZhi/" + ReleaseInfo.Current);
                        using (var response = await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false))
                        {
                            int code=(int)response.StatusCode;
                            if (code == 301 || code == 302 || code == 303 || code == 307 || code == 308)
                            {
                                url=response.Headers.Location;
                                if (!IsAssetHost(url)) throw new ChatError("已阻止非官方的更新地址。");
                                continue;
                            }
                            if (code != 200) throw new ChatError("下载失败，请稍后再试 ("+code+")。");
                            var bytes = await ReadBounded(response,package.Size,ct,progress).ConfigureAwait(false);
                            var program = package.Verify(bytes);
                            ct.ThrowIfCancellationRequested();
                            return program;
                        }
                    }
                    throw new InvalidDataException();
                }
            }
            catch (Exception e)
            {
                stop.ThrowIfCancellationRequested();
                if (e is ChatError) throw;
                throw new ChatError("更新包下载或校验失败，已保留当前版本。");
            }
            finally { Chat.Gate.Release(); }
        }

        static async Task<byte[]> ReadBounded(HttpResponseMessage response, int max, CancellationToken ct, Action<int> progress)
        {
            if (response.Content.Headers.ContentLength > max) throw new InvalidDataException();
            using (ct.Register(response.Dispose))
            using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
            using (var data = new MemoryStream())
            {
                var buffer = new byte[8192];
                int read, last = -1;
                while ((read = await stream.ReadAsync(buffer,0,buffer.Length,ct).ConfigureAwait(false)) != 0)
                {
                    if (data.Length + read > max) throw new InvalidDataException();
                    data.Write(buffer,0,read);
                    int percent = (int)(data.Length * 100 / max);
                    if (progress != null && percent != last) progress(percent);
                    last = percent;
                }
                ct.ThrowIfCancellationRequested();
                return data.ToArray();
            }
        }

        async Task<Dictionary<string,object>> GetAsync(string url, string key, CancellationToken stop)
        {
            await Chat.Gate.WaitAsync(stop).ConfigureAwait(false);
            try
            {
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
                using (var request = new HttpRequestMessage(HttpMethod.Get,url))
                {
                    limit.CancelAfter(TimeSpan.FromSeconds(key == null ? 6 : 12));
                    var ct = limit.Token;
                    // Never attach model credentials to the client or to GitHub requests.
                    if (key != null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer",key);
                    else request.Headers.UserAgent.ParseAdd("HuaZhi/" + ReleaseInfo.Current);
                    request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
                    using (var response = await client.SendAsync(request,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false))
                    {
                        int code = (int)response.StatusCode;
                        if (!response.IsSuccessStatusCode)
                        {
                            if (key == null) throw new ChatError(code==403 || code==429 ? "GitHub 暂时限制了更新检查，请稍后再试。" : "暂时无法检查更新 (" + code + ")。");
                            if (code == 404 || code == 405) throw new ChatError("接口不提供模型列表，请手动填写 (" + code + ")。");
                            throw ChatError.Http(code);
                        }
                        var data = await ReadBounded(response,MaxBytes,ct,null).ConfigureAwait(false);
                        string text = Encoding.UTF8.GetString(data).TrimStart('\uFEFF');
                        var json = new JavaScriptSerializer { MaxJsonLength = MaxBytes, RecursionLimit = 32 };
                        var result = json.DeserializeObject(text) as Dictionary<string,object>;
                        if (result == null || result.ContainsKey("error")) throw new InvalidDataException();
                        return result;
                    }
                }
            }
            catch (Exception e)
            {
                stop.ThrowIfCancellationRequested();
                if (e is ChatError) throw;
                throw new ChatError(key == null ? "暂时无法检查更新。" : "获取失败，请检查网络和接口地址，或手动填写模型 ID。");
            }
            finally { Chat.Gate.Release(); }
        }
    }
}
