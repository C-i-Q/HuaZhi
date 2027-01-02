using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;

namespace HuaZhi
{
    sealed class WebSource
    {
        public readonly string Title, Snippet;
        public readonly Uri Link;
        public WebSource(string title, string snippet, Uri link) { Title = title; Snippet = snippet; Link = link; }
    }

    // This client only receives a short public query. It never receives a Settings,
    // Conversation, model request, authorization header, or screenshot.
    sealed class WebSearch : IDisposable
    {
        const int MaxBytes = 512 * 1024;
        const string Endpoint = "https://cn.bing.com/search?format=rss&q=";
        readonly HttpClient client;

        public WebSearch(HttpMessageHandler handler)
        {
            client = new HttpClient(handler ?? new HttpClientHandler {
                UseCookies = false, AllowAutoRedirect = false, UseDefaultCredentials = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            }) { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("HuaZhi/" + ReleaseInfo.Current + " (Windows; desktop search client)");
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9,en;q=0.6");
        }

        public void Dispose() { client.Dispose(); }

        static readonly Regex Sensitive = new Regex(
            @"[\r\n@:/\\=]|[\p{Cc}\p{Cf}]|(?:\d[ .-]*){7,}|[a-z0-9_-]{24,}|(?<![a-z0-9])(?:bearer\b|api[ _-]?key|token\b|password|cookie\b|secret\b)|密码|密钥|电子邮箱",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static readonly Regex PrivateData = new Regex(
            @"身份证|验证码|私钥|手机号|银行卡|学号|家庭住址|收货地址|病历|聊天记录|\S@\S|\d{7,}|" +
            @"(?:\d{3,4}[ -]+|[(（]\d{2,4}[)）]\s*)\d{3,4}[ -]*\d{4}|(?:\d{1,3}\.){3}\d{1,3}|" +
            @"(?:路|街|巷|弄|小区)\s*\d{1,6}\s*(?:号|栋|幢|室)|(?:微信号|微信ID|wechat\s*id|QQ号?)(?:\s*[:：=是]|\s+[a-z0-9])|" +
            @"(?:authorization|cookie|x-api-key)\s*[:：=]|authorization\s+(?:basic|bearer)\b|" +
            @"(?<![a-z0-9])(?:sk-|bearer\s|gh[pousr]_)|(?:密钥|密码|password|token|api[ _-]?key)\s*[:：=]",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool ContainsPrivateData(string question)
        {
            return PrivateData.IsMatch(question);
        }

        public static bool SafeQuery(string query)
        {
            return !string.IsNullOrWhiteSpace(query) && query.Length <= 60 &&
                !ContainsPrivateData(query) && !Sensitive.IsMatch(query) && Regex.IsMatch(query,@"\A[\p{L}\p{Nd} .+#·()（）-]+\z") &&
                Regex.IsMatch(query,@"\p{L}") && Regex.Matches(query,@"\S+").Count <= 9;
        }

        public async Task<List<WebSource>> FindAsync(string query, CancellationToken stop)
        {
            stop.ThrowIfCancellationRequested();
            if (!SafeQuery(query)) throw new ChatError("搜索词过长或可能含隐私，已取消联网。请改用简短的公开关键词。");
            using (var limit = CancellationTokenSource.CreateLinkedTokenSource(stop))
            {
                limit.CancelAfter(TimeSpan.FromSeconds(10));
                try
                {
                    var ct = limit.Token;
                    using (var response = await client.GetAsync(Endpoint + Uri.EscapeDataString(query),HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false))
                    {
                        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBytes) throw new InvalidDataException();
                        using (ct.Register(response.Dispose))
                        using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (var data = new MemoryStream())
                        {
                            var buf = new byte[8192];
                            int n;
                            while ((n = await stream.ReadAsync(buf,0,buf.Length,ct).ConfigureAwait(false)) > 0)
                            {
                                if (data.Length + n > MaxBytes) throw new InvalidDataException();
                                data.Write(buf,0,n);
                            }
                            ct.ThrowIfCancellationRequested();
                            var found = Parse(Encoding.UTF8.GetString(data.GetBuffer(),0,(int)data.Length).TrimStart('\uFEFF'),query);
                            if (found.Count == 0) throw new ChatError("没有搜到相关网页，暂时无法核实。请换个关键词重试。");
                            return found;
                        }
                    }
                }
                catch (Exception e)
                {
                    stop.ThrowIfCancellationRequested();
                    if (e is ChatError) throw;
                    throw new ChatError(limit.IsCancellationRequested ? "搜索超时，暂时无法核实。" : "搜索服务暂不可用，未能核实。请稍后重试。");
                }
            }
        }

        public static bool PublicLink(string address, out Uri link)
        {
            link = null;
            if (string.IsNullOrWhiteSpace(address) || address.Length > 2048 || Regex.IsMatch(address,@"[\s\p{Cf}\p{Cc}\\""<>]")) return false;
            if (!Uri.TryCreate(address, UriKind.Absolute, out link) || link.Scheme != Uri.UriSchemeHttps ||
                link.HostNameType != UriHostNameType.Dns || !link.IsDefaultPort || link.IsLoopback || link.UserInfo != "") return false;
            string host = link.IdnHost.TrimEnd('.').ToLowerInvariant();
            return host.Contains(".") && !Regex.IsMatch(host,@"\.(?:local|localhost|internal|lan|home|onion|invalid|test)$") &&
                !host.EndsWith(".bing.com",StringComparison.Ordinal) && host != "bing.com";
        }

        static string Plain(string text, int max)
        {
            string value = WebUtility.HtmlDecode(text ?? "");
            value = Regex.Replace(value,@"<[^>]{0,256}>"," ");
            value = Regex.Replace(value,@"[\s\p{Cc}\p{Cf}]+"," ").Trim();
            return value.Length > max ? value.Substring(0,max) : value;
        }

        static bool Related(string query, string title, string excerpt, string host)
        {
            // RSS can return generic or unrelated trending results. Require a topic match.
            string key = Regex.Replace(query.ToLowerInvariant(),@"最新|今天|今日|目前|现在|官网|官方网站|消息|新闻|版本|价格|查询|含义|是什么|什么意思|\b(?:latest|news|official|current|release|version|today)\b", " ");
            if (string.IsNullOrWhiteSpace(key)) key = query;
            key = key.Trim();
            if (key.Length==1 && key[0]>=0x3400 && key[0]<=0x9fff) return title.Contains(key);
            string text = title+" "+excerpt+" "+host;
            foreach (Match m in Regex.Matches(key,@"[a-zA-Z][a-zA-Z0-9+#-]*|[\u3400-\u9fff]+|[\p{L}]{2,}"))
            {
                string word=m.Value;
                if (word.Length < 2) continue;
                if (text.IndexOf(word,StringComparison.OrdinalIgnoreCase) >= 0) return true;
                if (word[0] >= 0x3400 && word.Length > 2)
                    for (int i=0;i+1<word.Length;i++) if (text.Contains(word.Substring(i,2))) return true;
            }
            return false;
        }

        public static List<WebSource> Parse(string xml, string query)
        {
            var sources = new List<WebSource>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var options = new XmlReaderSettings { DtdProcessing=DtdProcessing.Prohibit, XmlResolver=null, MaxCharactersInDocument=MaxBytes };
            var doc = new XmlDocument { XmlResolver=null };
            using (var reader=XmlReader.Create(new StringReader(xml),options)) doc.Load(reader);
            foreach (XmlNode item in doc.SelectNodes("/rss/channel/item"))
            {
                if (item["title"] == null || item["link"] == null || item["description"] == null) continue;
                Uri link;
                if (!PublicLink(item["link"].InnerText.Trim(),out link)) continue;
                string title=Plain(item["title"].InnerText,110);
                string excerpt=Plain(item["description"].InnerText,340);
                if (title.Length == 0 || excerpt.Length == 0 || !Related(query,title,excerpt,link.IdnHost)) continue;
                if (!seen.Add(link.GetLeftPart(UriPartial.Query))) continue;
                sources.Add(new WebSource(title,excerpt,link));
                if (sources.Count == 4) break;
            }
            return sources;
        }
    }
}
