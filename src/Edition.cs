using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Runtime.InteropServices;

// Inspect packages in place: EPUB paths are never extracted onto the host.
sealed class Edition
{
    public string title = "", author = "", isbn = "", publisher = "", translator = "", identity = "";
    public string[] chapters = new string[0];
    public int sections;
    static readonly Dictionary<string, string> aliases = new Dictionary<string, string>{
        {"xueqincao","曹雪芹"},{"naianshi","施耐庵"},{"chengenwu","吴承恩"},
        {"guanzhongluo","罗贯中"},{"jingziwu","吴敬梓"},{"xunlu","鲁迅"},{"songlingpu","蒲松龄"},
        {"sunzi","孙子"},{"confucius","孔子"},{"mencius","孟子"},{"laozi","老子"},{"qiansima","司马迁"},
        {"shouchen","陈寿"},{"zhuangzi","庄子"}
    };
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int LCMapStringW(uint locale, uint flags, string input, int count, StringBuilder dest, int cap);
    internal static string Norm(string raw)
    {
        if (String.IsNullOrWhiteSpace(raw) || raw.Length > 2000) return "";
        string s = raw.Normalize(NormalizationForm.FormKC).ToLowerInvariant();
        if (OperatingSystem.IsWindows() && s.Any(c => c > 0x3400))
        {
            var dest = new StringBuilder(s.Length * 2 + 2);
            if (LCMapStringW(0x804, 0x02000000, s, -1, dest, dest.Capacity) > 0) s = dest.ToString();
        }
        // Conservative variants for common catalogue titles on non-Windows hosts.
        if (!OperatingSystem.IsWindows())
        {
            const string old = "紅樓夢國義傳記遊記詩經論語莊後漢書東漢時長風雲龍與戰爭臺灣學說發現簡愛異誌蘭萬隱歸吳羅貫孫鵬馬遷達對體濟來華廣寶劍賦龍宮";
            const string simplified = "红楼梦国义传记游记诗经论语庄后汉书东汉时长风云龙与战争台湾学说发现简爱异志兰万隐归吴罗贯孙鹏马迁达对体济来华广宝剑赋龙宫";
            s = String.Concat(s.Select(c => old.IndexOf(c) is int i && i >= 0 ? simplified[i] : c));
        }
        return String.Concat(s.Where(Char.IsLetterOrDigit));
    }
    static string Author(string raw)
    {
        string s = Norm(raw), a;
        return aliases.TryGetValue(s, out a) ? a : s;
    }
    static string ISBN(string raw)
    {
        string s = Regex.Replace(raw ?? "", @"(?i)^(?:urn:)?isbn(?:-1[03])?:?\s*|[\s-]", "").ToUpperInvariant();
        if (Regex.IsMatch(s, @"^\d{9}[\dX]$"))
        {
            int sum = 0;
            for (int i = 0; i < 10; i++) sum += (10 - i) * (s[i] == 'X' ? 10 : s[i] - '0');
            if (sum % 11 != 0) return "";
            s = "978" + s.Substring(0, 9);
        }
        else if (!Regex.IsMatch(s, @"^97[89]\d{10}$")) return "";
        int check = 0;
        for (int i = 0; i < 12; i++) check += (s[i] - '0') * (i % 2 == 0 ? 1 : 3);
        string result = s.Substring(0, 12) + (10 - check % 10) % 10;
        return s.Length == 12 || result == s ? result : "";
    }
    static bool Named(XElement e, string name) { return e.Name.LocalName == name; }
    static string Attr(XElement e, string name) { return (string)e.Attribute(name) ?? ""; }
    static void Require(bool ok) { if (!ok) throw new InvalidDataException("EPUB 结构、章节或资源不完整。"); }
    static XDocument Doc(ZipArchiveEntry entry)
    {
        Require(entry != null && entry.Length > 0 && entry.Length <= 16000000);
        using (var input = entry.Open())
        using (var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 16000000 }))
            return XDocument.Load(reader);
    }
    static string Link(string from, string link)
    {
        Require(link != "" && !link.Contains("\\") && !link.StartsWith("/") && !link.Contains(":"));
        string clean = Uri.UnescapeDataString(link.Split('#', '?')[0]);
        var parts = new List<string>(from.Split('/'));
        parts.RemoveAt(parts.Count - 1);
        foreach (string p in clean.Split('/'))
        {
            if (p == "." || p == "") continue;
            if (p == "..") { Require(parts.Count > 0); parts.RemoveAt(parts.Count - 1); }
            else parts.Add(p);
        }
        return String.Join("/", parts);
    }
    static string[] TrimHeadings(IEnumerable<string> toc)
    {
        return toc.Select(Norm).Where(x => x != "" && !Regex.IsMatch(x, @"^(封面|目录|版权页?|书名页|扉页|cover|contents|titlepage|tableofcontents|.*projectgutenberg.*)$")).ToArray();
    }
    public bool Matches(Edition expected, bool publicBook)
    {
        if (Norm(title).Length == 0 || Norm(title) != Norm(expected.title) || Author(author) == "" || Author(author) != Author(expected.author)) return false;
        string wanted = ISBN(expected.isbn);
        if (!String.IsNullOrWhiteSpace(expected.isbn) && (wanted == "" || wanted != isbn)) return false;
        if (Norm(expected.translator) != Norm(translator)) return false;
        if (Norm(expected.publisher) != "" && Norm(publisher) != Norm(expected.publisher)) return false;
        var a = TrimHeadings(expected.chapters);
        var b = TrimHeadings(chapters);
        if (a.Length == 0 || a.Length != b.Length || !a.SequenceEqual(b)) return false;
        // Without an ISBN, require substantial ordered evidence, not simply "Chapter 1".
        if (wanted == "" && (a.Length < 3 || a.Distinct().Count() < 3 ||
            a.All(x => Regex.IsMatch(x, @"^(第?[一二三四五六七八九十百千零〇\d]+[回章节卷篇]?|chapter[a-z0-9]+)$")))) return false;
        if (publicBook && (identity == "" || expected.translator != "")) return false;
        return true;
    }
    public static Edition Read(string file, bool full)
    {
        var e = new Edition();
        using (var z = ZipFile.OpenRead(file))
        {
            Require(z.Entries.Count < 30000 && z.Entries.Sum(x => x.Length) <= 500000000 &&
                z.GetEntry("META-INF/encryption.xml") == null && z.GetEntry("mimetype") != null);
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (var x in z.Entries)
            {
                Require(names.Add(x.FullName) && !x.FullName.StartsWith("/") && !x.FullName.Contains("\\") &&
                    !x.FullName.Split('/').Contains("..") && x.Length <= 50000000);
            }
            var container = Doc(z.GetEntry("META-INF/container.xml"));
            string path = Attr(container.Descendants().First(x => Named(x, "rootfile")), "full-path");
            var opf = Doc(z.GetEntry(path));
            var meta = opf.Descendants().First(x => Named(x, "metadata"));
            Func<string, string> field = k => meta.Elements().Where(x => Named(x, k)).Select(x => x.Value.Trim()).FirstOrDefault() ?? "";
            e.title = field("title"); e.author = field("creator"); e.publisher = field("publisher");
            var ids = meta.Elements().Where(x => Named(x, "identifier")).Select(x => x.Value.Trim()).ToList();
            e.isbn = ids.Select(ISBN).FirstOrDefault(x => x != "") ?? "";
            e.identity = ids.FirstOrDefault(x => Regex.IsMatch(x, @"^https?://www\.gutenberg\.org/(?:ebooks/)?\d+$")) ?? "";
            foreach (var x in meta.Elements().Where(x => Named(x, "contributor") || Named(x, "creator")))
            {
                if (x.Attributes().Any(a => a.Name.LocalName == "role" && a.Value == "trl") ||
                   (Attr(x, "id") != "" && meta.Elements().Any(m => Attr(m, "refines") == "#" + Attr(x, "id") && m.Value == "trl"))) e.translator = x.Value;
            }
            Require(Norm(e.title) != "" && Norm(e.author) != "");
            if (!full) return e;
            var mime = z.GetEntry("mimetype");
            Require(mime.Length < 64);
            using (var r = new StreamReader(mime.Open())) Require(r.ReadToEnd().Trim() == "application/epub+zip");
            var manifest = opf.Descendants().First(x => Named(x, "manifest")).Elements().Where(x => Named(x, "item"))
                .ToDictionary(x => Attr(x, "id"), x => x);
            string nav = null, ncx = null;
            foreach (var it in manifest.Values)
            {
                string dest = Link(path, Attr(it, "href"));
                Require(names.Contains(dest) && z.GetEntry(dest).Length > 0 && !Attr(it, "properties").Split(' ').Contains("scripted"));
                if (Attr(it, "properties").Split(' ').Contains("nav")) nav = dest;
                if (Attr(it, "media-type") == "application/x-dtbncx+xml") ncx = dest;
            }
            var headings = new List<string>();
            if (nav != null)
            {
                var toc = Doc(z.GetEntry(nav)).Descendants().First(x => Named(x, "nav") && x.Attributes().Any(a => a.Name.LocalName == "type" && a.Value.Split(' ').Contains("toc")));
                foreach (var x in toc.Descendants().Where(x => Named(x, "a")))
                {
                    string href = Attr(x, "href");
                    Require(href.StartsWith("#") || names.Contains(Link(nav, href)));
                    headings.Add(x.Value);
                }
            }
            else if (ncx != null)
            {
                foreach (var x in Doc(z.GetEntry(ncx)).Descendants().Where(x => Named(x, "navPoint")))
                {
                    Require(names.Contains(Link(ncx, Attr(x.Elements().First(v => Named(v, "content")), "src"))));
                    headings.Add(x.Elements().First(v => Named(v, "navLabel")).Value);
                }
            }
            var derived = new List<string>();
            long textLength = 0;
            foreach (var x in opf.Descendants().First(n => Named(n, "spine")).Elements().Where(n => Named(n, "itemref")))
            {
                string name = Link(path, Attr(manifest[Attr(x, "idref")], "href"));
                var root = Doc(z.GetEntry(name));
                var body = root.Descendants().First(v => Named(v, "body"));
                bool image = false;
                foreach (var v in body.Descendants())
                {
                    Require(!Named(v, "script") && !Named(v, "iframe") && !Named(v, "object") && !v.Attributes().Any(a => a.Name.LocalName.StartsWith("on", StringComparison.OrdinalIgnoreCase)));
                    if (Named(v, "img") || Named(v, "image"))
                    {
                        string src = v.Attributes().First(a => a.Name.LocalName == "src" || a.Name.LocalName == "href").Value;
                        Require(names.Contains(Link(name, src))); image = true;
                    }
                    if (Named(v, "p") || Named(v, "h1") || Named(v, "h2") || Named(v, "h3"))
                    {
                        foreach (var line in v.Value.Split('\n'))
                        {
                            string val = line.Trim();
                            if (val.Length <= 120 && Regex.IsMatch(val, @"^第[零〇一二三四五六七八九十百千\d]{1,8}[回章节卷篇](?:\s|　|$)") &&
                                derived.LastOrDefault() != val) derived.Add(val);
                        }
                    }
                }
                Require(image || !String.IsNullOrWhiteSpace(body.Value));
                textLength += body.Value.Trim().Length;
                e.sections++;
            }
            Require(e.sections > 0 && textLength > 50);
            e.chapters = TrimHeadings(headings).Length == 0 ? derived.ToArray() : headings.ToArray();
            Require(e.chapters.Length > 0 && e.chapters.Length <= 15000);
            // Drain non-text resources too. A broken deflate stream must fail before publication.
            byte[] block = new byte[65536];
            foreach (var x in z.Entries.Where(x => x.Length > 0))
            {
                using (var input = x.Open())
                {
                    long n = 0; int read;
                    while ((read = input.Read(block, 0, block.Length)) > 0) { n += read; Require(n <= x.Length); }
                    Require(n == x.Length);
                }
            }
            return e;
        }
    }
}
