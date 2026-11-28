// WPF 版联网搜索：百度百科（经 Bing site: 限定）+ 维基百科兜底
// 旧 WinForms 版用 System.Web.Extensions 的 JavaScriptSerializer，.NET 8 没有该程序集，
// 这里改用 System.Text.Json 重新实现，逻辑保持一致。
using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace FeiyuReader.Core
{
    public sealed class SearchHit
    {
        public string Title;
        public string Url;
        public string Snippet;
        public override string ToString()
        {
            string t = string.IsNullOrEmpty(Title) ? Url : Title;
            return t.Length > 80 ? t.Substring(0, 80) + "…" : t;
        }
    }

    public sealed class SearchResult
    {
        public List<SearchHit> Hits = new List<SearchHit>();
        public string Provider;
        public string Error;
        public bool Empty { get { return Hits.Count == 0; } }
    }

    public static class Search
    {
        public const string UserAgent =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/120.0.0.0 Safari/537.36";

        /// <summary>浏览器兜底：百度搜索。</summary>
        public static string BrowserUrl(string query)
        {
            return "https://www.baidu.com/s?wd=" + Uri.EscapeDataString(query ?? "");
        }

        public static SearchResult Query(string query, string proxy, string serperKey)
        {
            var result = new SearchResult();

            if (!string.IsNullOrWhiteSpace(serperKey))
            {
                if (TrySerper(query, proxy, serperKey, result)) return result;
            }

            TryBaiduBaike(query, proxy, result);
            if (result.Empty) TryWikipedia(query, "zh", proxy, result);
            if (result.Empty) TryWikipedia(query, "en", proxy, result);
            return result;
        }

        /* ---------------- 百度百科（Bing site: 限定） ---------------- */

        private static void TryBaiduBaike(string query, string proxy, SearchResult result)
        {
            try
            {
                string url = "https://www.bing.com/search?count=10&q="
                           + Uri.EscapeDataString("site:baike.baidu.com " + query);
                string html = Get(url, proxy);

                var blocks = Regex.Matches(html, @"<li class=""b_algo"".*?</li>", RegexOptions.Singleline);
                foreach (Match block in blocks)
                {
                    if (result.Hits.Count >= 12) break;
                    var a = Regex.Match(block.Value, @"<h2[^>]*>\s*<a[^>]*href=""([^""]+)""[^>]*>(.*?)</a>",
                                        RegexOptions.Singleline);
                    if (!a.Success) continue;

                    string link = DecodeBingLink(a.Groups[1].Value);
                    if (link == null || link.IndexOf("baike.baidu.com/item/", StringComparison.OrdinalIgnoreCase) < 0)
                        continue;

                    var p = Regex.Match(block.Value, @"<p[^>]*>(.*?)</p>", RegexOptions.Singleline);
                    result.Hits.Add(new SearchHit
                    {
                        Title = Clean(a.Groups[2].Value),
                        Url = link,
                        Snippet = p.Success ? Clean(p.Groups[1].Value) : ""
                    });
                }

                if (result.Hits.Count == 0)
                {
                    result.Hits.Add(new SearchHit
                    {
                        Title = "百度百科：" + query,
                        Url = "https://baike.baidu.com/item/" + Uri.EscapeDataString(query),
                        Snippet = "直接打开该词条"
                    });
                }
                result.Provider = "百度百科";
            }
            catch (Exception ex)
            {
                result.Error = "百度百科检索失败：" + ex.Message;
            }
        }

        /// <summary>Bing 的结果链接是 /ck/a?...&amp;u=a1&lt;base64url&gt;，还原真实地址。</summary>
        private static string DecodeBingLink(string href)
        {
            if (string.IsNullOrEmpty(href)) return null;
            href = href.Replace("&amp;", "&");
            if (href.StartsWith("http", StringComparison.OrdinalIgnoreCase) &&
                href.IndexOf("bing.com/ck", StringComparison.OrdinalIgnoreCase) < 0)
                return href;

            int idx = href.IndexOf("u=a1", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            int end = href.IndexOf('&', idx);
            string token = end < 0 ? href.Substring(idx + 4) : href.Substring(idx + 4, end - idx - 4);
            try
            {
                string b64 = token.Replace('-', '+').Replace('_', '/');
                switch (b64.Length % 4) { case 2: b64 += "=="; break; case 3: b64 += "="; break; }
                return Encoding.UTF8.GetString(Convert.FromBase64String(b64));
            }
            catch { return null; }
        }

        /* ---------------- 维基百科 ---------------- */

        private static bool TryWikipedia(string query, string lang, string proxy, SearchResult result)
        {
            try
            {
                string url = "https://" + lang + ".wikipedia.org/w/api.php?action=query&list=search&format=json"
                           + "&srlimit=8&srsearch=" + Uri.EscapeDataString(query);
                string json = Get(url, proxy);

                using (var doc = JsonDocument.Parse(json))
                {
                    JsonElement root = doc.RootElement;
                    JsonElement queryEl;
                    if (!root.TryGetProperty("query", out queryEl)) return false;
                    JsonElement list;
                    if (!queryEl.TryGetProperty("search", out list)) return false;

                    int added = 0;
                    foreach (var item in list.EnumerateArray())
                    {
                        string title = item.GetProperty("title").GetString();
                        string snippet = item.TryGetProperty("snippet", out var sn) ? Clean(sn.GetString()) : "";
                        result.Hits.Add(new SearchHit
                        {
                            Title = title,
                            Url = "https://" + lang + ".wikipedia.org/wiki/" + Uri.EscapeDataString(title.Replace(' ', '_')),
                            Snippet = snippet
                        });
                        if (++added >= 8) break;
                    }
                    if (added > 0) { result.Provider = "维基百科（" + lang + "）"; result.Error = null; }
                    return added > 0;
                }
            }
            catch { return false; }
        }

        /* ---------------- Serper（可选） ---------------- */

        private static bool TrySerper(string query, string proxy, string key, SearchResult result)
        {
            try
            {
                string body = "{\"q\":" + JsonSerializer.Serialize(query) + ",\"num\":10}";
                byte[] data = Encoding.UTF8.GetBytes(body);

                var req = (HttpWebRequest)WebRequest.Create("https://google.serper.dev/search");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.UserAgent = UserAgent;
                req.Timeout = 20000;
                if (!string.IsNullOrEmpty(proxy)) req.Proxy = new WebProxy(proxy);
                req.ContentLength = data.Length;
                using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);

                string json;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                    json = sr.ReadToEnd();

                using (var doc = JsonDocument.Parse(json))
                {
                    JsonElement organic;
                    if (!doc.RootElement.TryGetProperty("organic", out organic)) return false;
                    foreach (var item in organic.EnumerateArray())
                    {
                        if (result.Hits.Count >= 10) break;
                        result.Hits.Add(new SearchHit
                        {
                            Title = item.TryGetProperty("title", out var t) ? t.GetString() : "",
                            Url = item.TryGetProperty("link", out var l) ? l.GetString() : "",
                            Snippet = item.TryGetProperty("snippet", out var s2) ? s2.GetString() : ""
                        });
                    }
                }
                if (result.Hits.Count > 0) { result.Provider = "Serper(Google)"; return true; }
                return false;
            }
            catch { return false; }
        }

        /* ---------------- HTTP ---------------- */

        private static string Get(string url, string proxy)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = UserAgent;
            req.Accept = "text/html,application/json;q=0.9,*/*;q=0.8";
            req.Timeout = 20000;
            req.AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate;
            if (!string.IsNullOrEmpty(proxy)) req.Proxy = new WebProxy(proxy);
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                return sr.ReadToEnd();
        }

        private static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Regex.Replace(s, "<[^>]+>", "");
            return WebUtility.HtmlDecode(s).Trim();
        }
    }
}
