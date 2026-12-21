using System;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Xml;
using System.Xml.Linq;

class Book
{
    public string id, title, author, issue, source;
    public long bytes;
    public int chapters;
    public bool onDevice, local, remote, registered, repairable;
    internal string epub, catalog, deviceFile;
}
class Target
{
    public bool connected;
    public string drive = "", reason = "请退出 Kindle 上的 KOReader，再用 USB 数据线连接电脑。", model = "Kindle";
    public long free;
    public string shelfError = "";
    internal string cache, root;
}
class ValidatedFile
{
    public long size, timestamp, catalogTime;
    public int count;
    public string source;
}
static class Library
{
    // The server serializes requests. Re-open an EPUB only if the book or catalog changed.
    static readonly Dictionary<string, ValidatedFile> checks = new Dictionary<string, ValidatedFile>();
    public static string Home;
    public static string Profile { get { return Path.Combine(Home, "profile"); } }
    public static string Cache { get { return Path.Combine(Profile, "weread", "cache"); } }
    public static string Inbox { get { return Path.Combine(Home, "imports"); } }
    public static JsonCodec Serializer() => JsonCodec.Instance;
    public static string Str(Dictionary<string, object> o, string k)
    {
        object v;
        return o != null && o.TryGetValue(k, out v) && v is string ? (string)v : "";
    }
    public static Dictionary<string, object> Json(string path)
    {
        if (!File.Exists(path)) return null;
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (fs.Length > 20000000) throw new InvalidDataException("文件过大。");
            using (var r = new StreamReader(fs, Encoding.UTF8))
                return Serializer().Deserialize<Dictionary<string, object>>(r.ReadToEnd());
        }
    }
    public static bool ValidId(string id)
    {
        return !String.IsNullOrEmpty(id) && Regex.IsMatch(id, @"\A[A-Za-z0-9_-]{1,100}\z") &&
            !Regex.IsMatch(id, @"^(CON|PRN|AUX|NUL|COM\d|LPT\d)$|^MP_WXS_", RegexOptions.IgnoreCase);
    }
    public static string Hash(string path)
    {
        using (var sha = SHA256.Create())
        using (var s = File.OpenRead(path)) return BitConverter.ToString(sha.ComputeHash(s)).Replace("-", "");
    }
    internal static void Guard(string root, string path)
    {
        var full = Path.GetFullPath(path);
        var top = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var rel = Path.GetRelativePath(top, full);
        if (Path.IsPathRooted(rel) || rel == "." || rel == ".." || rel.StartsWith(".." + Path.DirectorySeparatorChar))
            throw new IOException("目标路径超出允许范围。");
        for (string p = full; p != null && p.Length >= top.Length; p = Path.GetDirectoryName(p))
        {
            if (new FileInfo(p).LinkTarget != null || ((Directory.Exists(p) || File.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0))
                throw new IOException("跳过含快捷链接的目录。");
        }
    }
    static string DeviceCache(string root)
    {
        string rel = "koreader/weread/cache";
        string config = Path.Combine(root, "koreader/settings/weread.lua");
        Guard(root, config);
        // Only extract the configured download directory. Never execute Lua or copy settings.
        if (File.Exists(config))
        {
            if (new FileInfo(config).Length > 8000000) throw new IOException("缓存配置过大。");
            foreach (string line in File.ReadLines(config))
            {
                var m = Regex.Match(line, "^\\s*\\[\"download_dir\"\\]\\s*=\\s*\"([^\"]*)\"");
                if (!m.Success || m.Groups[1].Value == "") continue;
                string dir = m.Groups[1].Value.TrimEnd('/');
                if (!dir.StartsWith("/mnt/us/", StringComparison.Ordinal) || dir.Contains("\\"))
                    throw new IOException("缓存位置不在 USB 存储内。请在插件中恢复默认缓存目录。");
                string[] parts = dir.Substring(8).Split('/');
                foreach (string part in parts)
                    if (part == "" || part.EndsWith(".") || part.EndsWith(" ") || part.StartsWith(".") ||
                        part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                        throw new IOException("请在插件中恢复默认缓存目录。");
                rel = String.Join("\\", parts);
                if (Regex.IsMatch(rel, @"^(system|extensions|libkh|koreader\\(settings|plugins|patches|scripts)|documents\\\.)(\\|$)", RegexOptions.IgnoreCase))
                    throw new IOException("缓存位置与系统目录冲突。请恢复默认缓存目录。");
                break;
            }
        }
        string result = Path.GetFullPath(Path.Combine(root, rel.Replace('\\', Path.DirectorySeparatorChar)));
        Guard(root, result);
        return result;
    }
    internal static string TestRoot;
    internal static bool LooksLikeReader(string root)
    {
        var plugin = Path.Combine(root, "koreader", "plugins", "weread.koplugin", "main.lua");
        var reader = Path.Combine(root, "koreader", "koreader.sh");
        if (!Directory.Exists(Path.Combine(root, "documents")) || !File.Exists(reader) || !File.Exists(plugin)) return false;
        Guard(root, plugin);
        Guard(root, reader);
        return true;
    }
    public static Target Detect()
    {
        var t = new Target();
        if (TestRoot != null)
        {
            if (Directory.Exists(TestRoot))
            {
                t.drive = "TEST"; t.model = "测试设备"; t.connected = true; t.free = 5000000000;
                t.root = TestRoot; t.cache = DeviceCache(TestRoot); t.reason = "";
            }
            return t;
        }
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS()) return t;
        foreach (var d in DriveInfo.GetDrives())
        {
            try
            {
                var root = d.RootDirectory.FullName;
                if (OperatingSystem.IsMacOS())
                {
                    if (Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(root)) != "/Volumes") continue;
                }
                else if (d.DriveType != DriveType.Removable && d.DriveType != DriveType.Fixed) continue;
                if (!d.IsReady) continue;
                if (!LooksLikeReader(root))
                {
                    if (String.Equals(d.VolumeLabel, "Kindle", StringComparison.OrdinalIgnoreCase))
                        t.reason = "请确认 Kindle 已安装 KOReader 和微信读书插件。";
                    continue;
                }
                if (t.connected) return new Target { reason = "发现两台匹配的设备，请只连接一台。" };
                t.root = root; t.cache = DeviceCache(root);
                t.free = d.AvailableFreeSpace;
                t.drive = Path.TrimEndingDirectorySeparator(root).TrimEnd(Path.DirectorySeparatorChar);
                t.reason = ""; t.connected = true;
            }
            catch (UnauthorizedAccessException) { continue; }
            catch (IOException e) { if (e.Message.StartsWith("请") || e.Message.StartsWith("缓存")) t.reason = e.Message; }
        }
        return t;
    }
    static XDocument Xml(ZipArchiveEntry entry)
    {
        if (entry == null || entry.Length > 8000000) throw new InvalidDataException("EPUB 缺少有效的书籍信息。");
        using (var s = entry.Open())
        using (var reader = XmlReader.Create(s, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null, MaxCharactersInDocument = 8000000 }))
            return XDocument.Load(reader);
    }
    internal static int CheckEpub(string file, string id, bool local)
    {
        using (var z = ZipFile.OpenRead(file))
        {
            if (z.Entries.Count > 60000 || z.GetEntry("META-INF/encryption.xml") != null)
                throw new InvalidDataException("请选择无加密的标准 EPUB。");
            var container = Xml(z.GetEntry("META-INF/container.xml"));
            var opf = container.Descendants().FirstOrDefault(e => e.Name.LocalName == "rootfile");
            if (opf == null || opf.Attribute("full-path") == null) throw new InvalidDataException("EPUB 的目录无效。");
            string opfPath = (string)opf.Attribute("full-path");
            var book = Xml(z.GetEntry(opfPath));
            int count = book.Descendants().Count(e => e.Name.LocalName == "itemref");
            if (count == 0) throw new InvalidDataException("EPUB 中没有可读章节。");
            var identifier = book.Descendants().FirstOrDefault(e => e.Name.LocalName == "identifier" && e.Value.StartsWith("weread-"));
            if ((identifier != null && identifier.Value != "weread-" + id + "-full") || (!local && identifier == null))
                throw new InvalidDataException("书籍 ID 不符或只下载了部分章节。");
            if (!local) count = z.Entries.Count(e => Regex.IsMatch(e.FullName, @"^OEBPS/text/chapter-\d+\.xhtml$") && e.Length > 0);
            if (count == 0) throw new InvalidDataException("未找到完整的章节文件。");
            return count;
        }
    }
    static void FindFile(Book b, string dir)
    {
        string manual = Path.Combine(Inbox, b.id + ".epub");
        bool custom = File.Exists(manual);
        string epub = null;
        if (Directory.Exists(dir))
        {
            Guard(Cache, dir);
            string meta = Path.Combine(dir, "metadata.json");
            Guard(Cache, meta);
            var data = Json(meta);
            string name = Path.GetFileName(Str(data, "cached_full_book"));
            if (String.IsNullOrWhiteSpace(name)) name = Path.GetFileName(Str(data, "cached_file"));
            if (!String.IsNullOrWhiteSpace(name) && name.EndsWith(".epub", StringComparison.OrdinalIgnoreCase) && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0)
            {
                var candidate = Path.Combine(dir, name);
                if (File.Exists(candidate)) epub = candidate;
            }
        }
        if (custom) { epub = manual; b.local = true; }
        if (epub == null) return;
        Guard(Home, epub);
        var file = new FileInfo(epub);
        var cat = b.local ? null : Path.Combine(dir, "catalog.json");
        if (cat != null) Guard(Cache, cat);
        var match = Path.Combine(Inbox, b.id + ".match.json");
        if (custom) Guard(Home, match);
        long stamp = File.GetLastWriteTimeUtc(cat ?? match).Ticks;
        ValidatedFile previous;
        if (checks.TryGetValue(epub, out previous) && previous.size == file.Length &&
           previous.timestamp == file.LastWriteTimeUtc.Ticks && previous.catalogTime == stamp)
        {
            b.epub = epub; b.catalog = cat; b.chapters = previous.count; b.bytes = previous.size; b.source = previous.source;
            return;
        }
        int count = CheckEpub(epub, b.id, b.local);
        if (b.local)
        {
            var tag = Json(match);
            if (tag != null)
            {
                if (Str(tag, "hash") != Hash(epub)) { b.issue = "整本 EPUB 校验值发生变化，已暂停同步"; return; }
                b.source = Str(tag, "source");
            }
        }
        else
        {
            var data = Json(cat);
            object v;
            var chapters = (data != null && data.TryGetValue("chapters", out v)) ? v as System.Collections.ICollection : null;
            if (chapters == null || chapters.Count != count)
            {
                b.issue = chapters == null ? "缺少章节目录，请重试" : "章节不全（" + count + "/" + chapters.Count + "）";
                return;
            }
            b.catalog = cat;
        }
        b.epub = epub; b.chapters = count; b.bytes = file.Length;
        checks[epub] = new ValidatedFile { count = count, size = b.bytes, timestamp = file.LastWriteTimeUtc.Ticks, catalogTime = stamp, source = b.source };
    }
    public static List<Book> Books(Target t)
    {
        var list = new List<Book>();
        var known = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var shelf = Json(Path.Combine(Profile, "shelf.json"));
        object raw;
        if (shelf != null && shelf.TryGetValue("books", out raw) && raw is System.Collections.IList)
        {
            foreach (var obj in (System.Collections.IList)raw)
            {
                var row = obj as Dictionary<string, object>;
                string id = Str(row, "id");
                if (!ValidId(id) || !known.Add(id)) continue;
                list.Add(new Book { id = id, title = Str(row, "title"), author = Str(row, "author"), remote = true });
            }
        }
        if (Directory.Exists(Cache))
        {
            foreach (var dir in Directory.GetDirectories(Cache))
            {
                string id = Path.GetFileName(dir);
                if (!ValidId(id) || known.Contains(id)) continue;
                try
                {
                    var path = Path.Combine(dir, "metadata.json");
                    Guard(Cache, path);
                    var meta = Json(path);
                    if (Str(meta, "cached_full_book") == "" && Str(meta, "cached_file") == "") continue;
                    if (known.Add(id)) list.Add(new Book { id = id, title = Str(meta, "title"), author = Str(meta, "author") });
                }
                catch (Exception) { continue; }
            }
        }
        HashSet<string> present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        LocalShelf index = null;
        if (t.connected)
        {
            try { index = new LocalShelf(t); }
            catch (Exception) { t.shelfError = "无法读取书架索引，已暂停写入。请退出 Kindle 上的 KOReader 后重新连接。"; }
        }
        if (t.connected && Directory.Exists(t.cache))
        {
            foreach (var path in Directory.GetDirectories(t.cache)) present.Add(Path.GetFileName(path));
        }
        foreach (var b in list)
        {
            if (String.IsNullOrWhiteSpace(b.title)) b.title = b.id;
            try
            {
                if (present.Contains(b.id))
                {
                    var sub = Path.Combine(t.cache, b.id);
                    Guard(t.cache, sub);
                    string copied = Path.Combine(sub, "WeRead-" + b.id + ".epub");
                    b.deviceFile = File.Exists(copied) ? copied : Directory.EnumerateFiles(sub, "* - full.epub").FirstOrDefault();
                    b.onDevice = b.deviceFile != null;
                    if (b.onDevice && index != null) b.registered = index.Contains(b);
                }
                FindFile(b, Path.Combine(Cache, b.id));
                b.repairable = b.onDevice && !b.registered && index != null && b.bytes > 0 &&
                    Path.GetFileName(b.deviceFile) == "WeRead-" + b.id + ".epub";
            }
            catch (Exception) { b.issue = "文件未就绪或格式异常"; }
        }
        return list;
    }
    public static void Import(string id, Stream input, long length)
    {
        if (!ValidId(id) || length < 100 || length > 400000000)
            throw new InvalidDataException("请选用不超过 400 MB 的有效 EPUB。");
        var b = Books(new Target()).FirstOrDefault(x => x.id == id);
        if (b == null || b.bytes != 0) throw new IOException("请先选择一本尚未下载的书。");
        string dst = Path.Combine(Inbox, id + ".epub"), tmp = dst + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Guard(Home, dst);
        try
        {
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
            {
                input.CopyTo(stream);
                if (stream.Length != length) throw new IOException("传输未完成。");
            }
            Edition.Read(tmp, true);
            CheckEpub(tmp, id, true);
            File.Move(tmp, dst);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    static void VerifiedCopy(string src, string tmp)
    {
        using (var input = File.OpenRead(src))
        using (var dst = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        {
            input.CopyTo(dst, 1024 * 256); dst.Flush(true);
        }
        if (Hash(src) != Hash(tmp)) throw new IOException("写入校验失败，请重新连接。");
    }
    static Target Recheck(Target expected)
    {
        var device = Detect();
        if (!device.connected || device.cache != expected.cache || device.root != expected.root)
            throw new IOException("设备已断开或缓存位置改变。");
        if (expected.shelfError != "") throw new IOException(expected.shelfError);
        return device;
    }
    // Never copy a new book from this path. Repair only existing, byte-identical transfers.
    public static int Repair(Target expected, List<Book> books)
    {
        var device = Recheck(expected);
        var index = new LocalShelf(device);
        int count = 0;
        foreach (var b in books.Where(x => x.repairable))
        {
            Guard(device.cache, b.deviceFile);
            if (Hash(b.deviceFile) != Hash(b.epub)) continue;
            index.Add(b, b.deviceFile);
            count++;
        }
        if (count != 0) index.Commit(Recheck(device));
        return count;
    }
    static string Register(Target device, Book b, string path)
    {
        var index = new LocalShelf(Recheck(device));
        index.Add(b, path);
        index.Commit(Recheck(device));
        return "已校验并加入本地书架";
    }
    public static string Transfer(Book b, Target expected)
    {
        var device = Recheck(expected);
        if (b.epub == null || b.bytes == 0 || !ValidId(b.id)) throw new InvalidDataException("未找到完整的本地图书。");
        string folder = Path.Combine(device.cache, b.id);
        Guard(device.cache, folder);
        string dest = Path.Combine(folder, "WeRead-" + b.id + ".epub");
        string cat = Path.Combine(folder, "catalog.json");
        if (File.Exists(dest))
        {
            Guard(folder, dest);
            if (Hash(dest) == Hash(b.epub)) return Register(device, b, dest);
            throw new IOException("设备已有其他版本，已保留原书。");
        }
        if (Directory.Exists(folder) && Directory.EnumerateFiles(folder, "*.epub").Any())
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*.epub"))
            {
                Guard(folder, file);
                if (Hash(file) == Hash(b.epub)) return Register(device, b, file);
                if (file.EndsWith(" - full.epub", StringComparison.OrdinalIgnoreCase) || new FileInfo(file).Length >= b.bytes)
                    throw new IOException("设备已有相同书籍的其他版本，已跳过。");
            }
        }
        if (b.bytes + (b.catalog != null ? new FileInfo(b.catalog).Length : 0) + 8388608 > device.free) throw new IOException("Kindle 剩余空间不足。");
        Directory.CreateDirectory(folder);
        string tmp = Path.Combine(folder, ".wr-" + Guid.NewGuid().ToString("N"));
        string tmpCat = tmp + ".cat";
        try
        {
            VerifiedCopy(b.epub, tmp);
            if (CheckEpub(tmp, b.id, b.local) != b.chapters) throw new IOException("传输期间书籍发生变化，请重试。");
            if (b.catalog != null && !File.Exists(cat))
            {
                VerifiedCopy(b.catalog, tmpCat);
                File.Move(tmpCat, cat);
            }
            File.Move(tmp, dest);
            return Register(device, b, dest);
        }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
            if (File.Exists(tmpCat)) File.Delete(tmpCat);
        }
    }
}
