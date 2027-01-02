using System;
using System.Collections.Generic;
using System.Xml;

namespace HuaZhi
{
    static partial class Checks
    {
        static string SearchFeed(params string[] items)
        {
            return "<rss version=\"2.0\"><channel><title>Mock</title>" + string.Concat(items) + "</channel></rss>";
        }

        static string SearchEntry(string title, string link, string snippet)
        {
            return "<item><title>" + title + "</title><link>" + link + "</link><description>" + snippet + "</description></item>";
        }

        static string SearchHit(string link, string snippet = "python release notes")
        {
            return SearchEntry("Python release", link, snippet);
        }

        static void TestSearchStripsMarkupAndDecodesEntities()
        {
            List<WebSource> found = WebSearch.Parse(SearchFeed(SearchEntry(
                "Python &amp; &lt;b&gt;release&lt;/b&gt;", "https://docs.example.org/python",
                "&lt;p&gt;Python &amp;amp; code &amp;quot;fast&amp;quot;&lt;/p&gt;")), "Python release");
            Equal(1, found.Count);
            Equal("Python & release", found[0].Title);
            Equal("Python & code \"fast\"", found[0].Snippet);
            Equal(new Uri("https://docs.example.org/python"), found[0].Link);
        }

        static void TestSearchFiltersNoiseAndDuplicateUrls()
        {
            string first = SearchHit("https://one.example.org/python", "first");
            Equal(1, WebSearch.Parse(SearchFeed(first, SearchHit("https://one.example.org/python", "again"),
                SearchEntry("Today's weather", "https://noise.example.org/other", "unrelated")),
                "Python release").Count);
            List<WebSource> found = WebSearch.Parse(SearchFeed(first, SearchHit("https://one.example.org/python", "again"),
                SearchHit("https://two.example.org/python", "last")), "Python release");
            Equal(2, found.Count);
            Equal("first", found[0].Snippet);
            Equal("last", found[1].Snippet);
        }

        static void TestSearchSingleChineseTermRequiresATitleMatch()
        {
            var feed = SearchFeed(SearchEntry("熵是什么", "https://one.example.org/entry", "热力学概念"),
                SearchEntry("今天的天气", "https://two.example.org/news", "推荐阅读：熵"));
            var found = WebSearch.Parse(feed,"熵 含义");
            Equal(1,found.Count);
            Equal("熵是什么",found[0].Title);
            Equal(0,WebSearch.Parse(feed,"熵 Python").Count);
        }

        static void TestSearchAcceptsOnlyPublicHttps()
        {
            string[] good = { "https://one.example.org/python", "https://Two.Example.ORG/python" };
            string[] bad = {
                "http://one.example.org/python", "ftp://one.example.org/python",
                "file:///C:/Windows/win.ini", "https://user@one.example.org/python",
                "https://user:secret@one.example.org/python", "https://localhost/python",
                "https://127.0.0.1/python", "https://192.168.1.1/python"
            };
            var entries = new List<string> { SearchHit(good[0]), SearchHit(good[1]), SearchHit("https://one.example.org/python", "again") };
            foreach (string address in bad) entries.Add(SearchHit(address));
            List<WebSource> found = WebSearch.Parse(SearchFeed(entries.ToArray()), "Python release");
            Equal(2, found.Count);
            foreach (WebSource item in found)
                Equal(true, item.Link.Scheme == Uri.UriSchemeHttps && item.Link.IsDefaultPort && string.IsNullOrEmpty(item.Link.UserInfo) &&
                    item.Link.Host.EndsWith(".example.org", StringComparison.Ordinal));
            Equal(new Uri(good[0]), found[0].Link);
            Equal(new Uri(good[1]), found[1].Link);
        }

        static void TestSearchCapsResultsAtFour()
        {
            for (int count = 3; count <= 5; count++)
            {
                var entries = new List<string>();
                for (int i = 0; i < count; i++) entries.Add(SearchHit("https://h" + i + ".example.org/python", "result " + i));
                List<WebSource> found = WebSearch.Parse(SearchFeed(entries.ToArray()), "Python release");
                Equal(Math.Min(count, 4), found.Count);
                for (int i = 0; i < found.Count; i++) Equal("result " + i, found[i].Snippet);
            }
        }

        static void TestSearchRejectsDoctypeFiles()
        {
            string entry = SearchHit("https://docs.example.org/python");
            foreach (string xml in new[] {
                "<!DOCTYPE rss [<!ENTITY local SYSTEM \"file:///nonexistent-synthetic-item\">]>" +
                    "<rss version=\"2.0\"><channel>" + entry.Replace("python release notes", "Python &local;") + "</channel></rss>",
                "<!DOCTYPE rss [<!ENTITY note \"Python release\">]>" +
                    "<rss version=\"2.0\"><channel><item><title>&note;</title><link>https://docs.example.org/python</link>" +
                    "<description>&note;</description></item></channel></rss>"
            })
            {
                List<WebSource> found = null;
                try { found = WebSearch.Parse(xml, "Python release"); }
                catch (XmlException) { }
                Equal(true, found == null || found.Count == 0);
            }
        }
    }
}
