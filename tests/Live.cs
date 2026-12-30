using System;
using System.Drawing;
using System.Threading;

namespace HuaZhi
{
    static partial class Checks
    {
        static Settings LiveSettings()
        {
            var address = Environment.GetEnvironmentVariable("HUAZHI_TEST_BASE_URL");
            var model = Environment.GetEnvironmentVariable("HUAZHI_TEST_MODEL");
            var key = Environment.GetEnvironmentVariable("HUAZHI_TEST_API_KEY");
            var high = Environment.GetEnvironmentVariable("HUAZHI_TEST_THINKING") == "high";
            if (string.IsNullOrWhiteSpace(address) || string.IsNullOrWhiteSpace(model) || string.IsNullOrWhiteSpace(key))
                throw new InvalidOperationException("Missing live test configuration");
            return new Settings().Edit(address,model,"Alt+Q",high,key);
        }

        // Invoked explicitly with -Live only. No desktop, configuration files, or clipboard.
        static void live()
        {
            Console.WriteLine("TLS selection: " + System.Net.ServicePointManager.SecurityProtocol);
            var options = LiveSettings();
            using (var fixture = new Bitmap(480, 160))
            using (var font = new Font("Arial", 42))
            using (var chat = new Chat())
            {
                using (var g = Graphics.FromImage(fixture))
                {
                    g.Clear(Color.White);
                    g.DrawString("43 + 28 = ?", font, Brushes.Black, 42, 32);
                }
                var convo = new Conversation(RegionMath.Encode(fixture));
                int pieces = 0;
                using (var limit = new CancellationTokenSource(TimeSpan.FromSeconds(55)))
                {
                    string text = chat.SendAsync(options, convo, Conversation.Intro, s => pieces++, limit.Token).GetAwaiter().GetResult();
                    Equal(true, text.Contains("71"));
                    Equal(true, pieces > 0);
                    convo.Remember(Conversation.Intro, text);
                    string second = chat.SendAsync(options, convo, "把刚才的计算结果减去 5，只回答数字。", s => {}, limit.Token).GetAwaiter().GetResult();
                    Equal(true, second.Contains("66"));
                    Console.WriteLine("Synthetic vision, {0} chunks, follow-up correct.", pieces);
                }
            }
        }

        // Render only invented text. The edge of the selection cuts through the next character.
        static string WordCrop(string word, string suffix, int extra)
        {
            using (var page = new Bitmap(460, 34))
            using (var font = new Font("Microsoft YaHei UI", 16, GraphicsUnit.Pixel))
            using (var format = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                int width;
                using (var g = Graphics.FromImage(page))
                {
                    g.Clear(Color.White);
                    g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                    width = 5 + (int)Math.Ceiling(g.MeasureString(word, font, 450, format).Width) + extra;
                    g.DrawString(word + suffix, font, Brushes.Black, 5, 5, format);
                }
                using (var cut = RegionMath.Crop(page, new Rectangle(Point.Empty,page.Size),new Rectangle(0,0,width,32)))
                    return RegionMath.Encode(cut);
            }
        }

        static void terms()
        {
            var options = LiveSettings();
            string[] caveats = { "截断", "截取", "不完整", "完整句", "上下文", "下文", "缺少", "补充", "补全", "补齐", "看不到", "没截", "后续文字", "无法判断", "更多信息", "语境不" };
            bool passed = true;
            using (var chat = new Chat())
            {
                var cases = new[] {
                    new { id = "word-question", uri = WordCrop("galgame", "是某种", 10), question = "什么意思", meaning = "游戏" },
                    new { id = "word-enter", uri = WordCrop("galgame", "是某种", 16), question = Conversation.Intro, meaning = "游戏" },
                    new { id = "abbreviation", uri = WordCrop("FIFO", "的含义", 9), question = "是什么", meaning = "先进先出" }
                };
                foreach (var item in cases)
                {
                    string reply = Send(chat, options, new Conversation(item.uri), item.question, s => {});
                    bool defined = reply.Contains(item.meaning);
                    bool extra = Array.Exists(caveats, part => reply.Contains(part));
                    Console.WriteLine("{0}: defined={1}, context caveat={2}, chars={3}", item.id, defined, extra, reply.Length);
                    passed &= defined && !extra && reply.Length <= 100;
                }
            }
            Equal(true, passed);
        }

        // Real, public web lookup only when explicitly requested. No personal or desktop content.
        static void web()
        {
            var options = LiveSettings();
            using (var chat = new Chat())
            {
                var ordinary = new SearchTurn(true);
                string direct = chat.SendAsync(options,new Conversation(WordCrop("FIFO", "", 5)),Conversation.Intro,
                    s=>{},CancellationToken.None,ordinary).GetAwaiter().GetResult();
                Equal(true,direct.Contains("先进先出"));
                Equal(0,ordinary.Sources.Count);
                Console.WriteLine("Ordinary term: direct answer without search.");
                var turn = new SearchTurn(true, s => Console.WriteLine("Phase: " + s));
                string answer = chat.SendAsync(options,new Conversation(WordCrop("Python", "", 5)),
                    "请联网查一下图中这个编程语言的官方下载页面，告诉我应该去哪里下载。",s=>{},CancellationToken.None,turn).GetAwaiter().GetResult();
                Console.WriteLine("Web: {0} sources, {1} chars, expected public subject: {2}, source reference: {3}",turn.Sources.Count,answer.Length,
                    turn.Query != null && turn.Query.ToLowerInvariant().Contains("python"),System.Text.RegularExpressions.Regex.IsMatch(answer,@"\[[1-4]\]"));
                Equal(true,turn.Sources.Exists(s => s.Link.Host == "www.python.org" || s.Link.Host == "python.org"));
                Equal(false,answer.Contains("<search>"));
                Equal(true,answer.Length > 0);
                using (var page = new Bitmap(740,130))
                using (var font = new Font("Microsoft YaHei UI",22))
                {
                    using (var g = Graphics.FromImage(page))
                    {
                        g.Clear(Color.White);
                        g.DrawString("Python 最新稳定版是什么？",font,Brushes.Black,32,34);
                    }
                    var auto = new SearchTurn(true);
                    var reply = chat.SendAsync(options,new Conversation(RegionMath.Encode(page)),Conversation.Intro,s=>{},CancellationToken.None,auto).GetAwaiter().GetResult();
                    Console.WriteLine("Image-only current question: search requested={0}, sources={1}, chars={2}",auto.Query != null,auto.Sources.Count,reply.Length);
                    Equal(true,auto.Sources.Count > 0);
                    Equal(false,reply.Contains("<search>"));
                }
            }
        }

        static void concepts()
        {
            var options = LiveSettings();
            using (var fixture = new Bitmap(780, 188))
            using (var font = new Font("Consolas", 25))
            using (var chat = new Chat())
            {
                using (var g = Graphics.FromImage(fixture))
                {
                    g.Clear(Color.White);
                    g.DrawString("from collections import deque\nqueue = deque([10, 20, 30])\nfirst = queue.popleft()", font, Brushes.Black, 24, 15);
                }
                var image = RegionMath.Encode(fixture);
                string text = Send(chat, options, new Conversation(image), Conversation.Intro, s => {});
                bool remaining = text.Contains("20") && text.Contains("30");
                Console.WriteLine("Default concept: queue name={0}, result={1}, remaining values={2} ({3} chars)",
                    text.Contains("双端队列"), text.Contains("10"), remaining, text.Length);
                Equal(true, text.Contains("双端队列"));
                Equal(true, text.Contains("10"));
                Equal(true, remaining);
                string custom = Send(chat, options, new Conversation(image), "first 的值是多少？只给数字。", s => {});
                Equal("10", custom.Trim());
            }
        }
    }
}
