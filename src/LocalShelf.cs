using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Globalization;

// Read the literal tables produced by KOReader's LuaSettings. Never run device
// code. Preserve all original bytes, including unknown keys and escaped text.
sealed class SettingsTable
{
    public readonly Dictionary<string, SettingsTable> fields = new Dictionary<string, SettingsTable>();
    public readonly SortedDictionary<int, SettingsTable> items = new SortedDictionary<int, SettingsTable>();
    public string scalar;
    internal int start;
    public SettingsTable Child(string name)
    {
        SettingsTable node;
        if (!fields.TryGetValue(name, out node)) return null;
        if (node.scalar != null) throw Invalid();
        return node;
    }
    public string Value(string name)
    {
        SettingsTable node;
        if (!fields.TryGetValue(name, out node)) return null;
        if (node.scalar == null) throw Invalid();
        return node.scalar;
    }
    public int Order()
    {
        int n;
        return Int32.TryParse(Value("order"), out n) && n > 0 ? n : 0;
    }
    static InvalidDataException Invalid() { return new InvalidDataException("无法安全识别 Kindle 书架格式，已保留原文件。"); }
    static readonly Regex token = new Regex(@"\G(?:\s+|--[^\r\n]*|return|true|false|[{}\[\],=]|-?\d+(?:\.\d+)?(?:[eE][+-]?\d+)?|""(?:[^""\\\r\n]|\\[\s\S])*"")", RegexOptions.CultureInvariant);
    sealed class Reader
    {
        readonly string body;
        int pos, count;
        string current;
        internal Reader(string text) { body = text; Next(); }
        void Next()
        {
            do
            {
                if (pos >= body.Length) { current = null; return; }
                var match = token.Match(body, pos);
                if (!match.Success || ++count > 500000) throw Invalid();
                current = match.Value;
                pos += match.Length;
            } while (Char.IsWhiteSpace(current[0]) || current.StartsWith("--", StringComparison.Ordinal));
        }
        void Expect(string s) { if (current != s) throw Invalid(); Next(); }
        static string Decode(string s)
        {
            if (s == null || !s.StartsWith("\"", StringComparison.Ordinal)) throw Invalid();
            return Regex.Replace(s.Substring(1, s.Length - 2), @"\\(\d{1,3}|[\s\S])", m =>
            {
                string v = m.Groups[1].Value;
                if (Char.IsDigit(v[0])) return ((char)Int32.Parse(v)).ToString();
                int k = "abfnrtv".IndexOf(v[0]);
                return k < 0 ? v : "\a\b\f\n\r\t\v"[k].ToString();
            });
        }
        SettingsTable Table(int depth)
        {
            if (depth > 48 || current != "{") throw Invalid();
            var result = new SettingsTable { start = pos };
            Next();
            while (current != "}")
            {
                Expect("[");
                string key = null;
                int i = 0;
                if (!Int32.TryParse(current, out i)) key = Decode(current);
                Next(); Expect("]"); Expect("=");
                SettingsTable v;
                if (current == "{") v = Table(depth + 1);
                else
                {
                    if (current == null || !(current == "true" || current == "false" || current[0] == '"' ||
                        current[0] == '-' || Char.IsDigit(current[0]))) throw Invalid();
                    v = new SettingsTable { scalar = current[0] == '"' ? Decode(current) : current };
                    Next();
                }
                if (key != null)
                {
                    if (result.fields.ContainsKey(key)) throw Invalid();
                    result.fields.Add(key, v);
                }
                else
                {
                    if (result.items.ContainsKey(i)) throw Invalid();
                    result.items.Add(i, v);
                }
                if (current != "}") Expect(",");
            }
            Next(); return result;
        }
        internal SettingsTable Read()
        {
            Expect("return");
            var t = Table(0);
            if (current != null) throw Invalid();
            return t;
        }
    }
    public static SettingsTable Parse(string text) { return new Reader(text).Read(); }
}

sealed class LocalShelf
{
    static readonly UTF8Encoding Utf = new UTF8Encoding(false, true);
    readonly Target target;
    readonly string collFile, configFile, collText, configText;
    readonly SettingsTable collections, settings, weread, books;
    readonly HashSet<string> paths = new HashSet<string>(StringComparer.Ordinal);
    readonly HashSet<string> added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
    readonly StringBuilder newFiles = new StringBuilder(), newBooks = new StringBuilder();
    readonly List<Change> changes = new List<Change>();
    int order, number;
    sealed class Change
    {
        public string path, previous, next;
    }
    string Read(string path)
    {
        Library.Guard(target.root, path);
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 8000000) throw new IOException("书架索引过大，请检查 Kindle。");
        return Utf.GetString(File.ReadAllBytes(path));
    }
    string ReadSettings(string path)
    {
        string text = Read(path);
        if (text == null && File.Exists(path + ".old")) throw new IOException("Kindle 存在待恢复的索引，请先打开 KOReader。");
        return text;
    }
    const string Empty = "return {\n}\n";
    public LocalShelf(Target device)
    {
        target = device;
        collFile = Path.Combine(device.root, "koreader", "settings", "collection.lua");
        configFile = Path.Combine(device.root, "koreader", "settings", "weread.lua");
        collText = ReadSettings(collFile);
        configText = ReadSettings(configFile);
        collections = SettingsTable.Parse(collText ?? Empty);
        settings = SettingsTable.Parse(configText ?? Empty);
        weread = collections.Child("weread");
        books = settings.Child("books");
        if (weread != null) foreach (var item in weread.items)
        {
            string path = item.Value.Value("file");
            if (item.Key != ++number || String.IsNullOrEmpty(path)) throw new IOException("本地书架记录不连续，已保留原文件。");
            paths.Add(path);
            order = Math.Max(order, item.Value.Order());
        }
    }
    string Kindle(string path)
    {
        string result = "/mnt/us/" + Path.GetRelativePath(target.root, path).Replace('\\', '/');
        if (result.Any(Char.IsControl) || result.Contains("\"")) throw new IOException("设备路径含有不支持的字符。");
        return result;
    }
    public bool Contains(Book b)
    {
        string dir = Path.GetDirectoryName(b.deviceFile);
        var index = books == null ? null : books.Child(b.id);
        return paths.Contains(Kindle(b.deviceFile)) && index != null &&
            index.Value("cache_dir") == Kindle(dir) && File.Exists(Path.Combine(dir, "metadata.json"));
    }
    void Metadata(Book b, string dir, string path)
    {
        string file = Path.Combine(dir, "metadata.json");
        string text = Read(file);
        var data = text == null ? new Dictionary<string, object>() : Library.Serializer().Deserialize<Dictionary<string, object>>(text);
        if (data == null || (data.ContainsKey("book_id") && Convert.ToString(data["book_id"]) != b.id))
            throw new IOException("缓存记录不匹配，已保留原记录。");
        string full = Library.Str(data, "cached_full_book"), cached = Library.Str(data, "cached_file");
        if (full == path && cached == path) return;
        if (full != "" && full != path) throw new IOException("设备已有其他整本缓存，已保留原记录。");
        data["book_id"] = b.id;
        if (!data.ContainsKey("title")) data["title"] = b.title;
        if (!data.ContainsKey("author")) data["author"] = b.author ?? "";
        data["cached_full_book"] = path;
        data["cached_file"] = path;
        changes.Add(new Change { path = file, previous = text, next = Library.Serializer().Serialize(data) });
    }
    public void Add(Book b, string file)
    {
        Library.Guard(target.cache, file);
        string dir = Path.GetDirectoryName(file);
        if (!Library.ValidId(b.id) || dir != Path.Combine(target.cache, b.id) || !File.Exists(file))
            throw new IOException("书籍目录有变，请重新连接。");
        if (!added.Add(b.id)) return;
        string path = Kindle(file), cache = Kindle(dir);
        var index = books == null ? null : books.Child(b.id);
        if (index != null && index.Value("cache_dir") != cache)
            throw new IOException("该书已关联其他缓存目录，已保留原记录。");
        Metadata(b, dir, path);
        if (index == null)
            newBooks.Append("\n        [\"").Append(b.id).Append("\"] = {\n            [\"cache_dir\"] = \"")
                .Append(cache).Append("\",\n        },");
        if (paths.Add(path))
            newFiles.Append("\n        [").Append(checked(++number)).Append("] = {\n            [\"file\"] = \"")
                .Append(path).Append("\",\n            [\"order\"] = ").Append(checked(++order)).Append(",\n        },");
    }
    void Extend(string path, string original, SettingsTable root, string key, StringBuilder data, string extra)
    {
        if (data.Length == 0) return;
        var child = root.Child(key);
        string text = original ?? Empty;
        string next = child == null ? text.Insert(root.start, "\n    [\"" + key + "\"] = {" + data + extra + "\n    },") :
            text.Insert(child.start, data.ToString());
        SettingsTable.Parse(next);
        changes.Add(new Change { path = path, previous = original, next = next });
    }
    // Keep the recovery copy off USB. Device settings may contain login data.
    // Encrypt them with the desktop profile key and verify before any changes.
    void Backup()
    {
        string root = Path.Combine(Library.Home, "index-backups", DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        Library.Guard(Library.Home, root);
        foreach (var c in changes.Where(x => x.previous != null))
        {
            string file = Path.Combine(root, Path.GetRelativePath(target.root, c.path) + ".backup");
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            byte[] plain = Utf.GetBytes(c.previous);
            File.WriteAllBytes(file, Backups.Seal(plain));
            if (!plain.SequenceEqual(Backups.Open(File.ReadAllBytes(file))))
                throw new IOException("本机备份校验失败，已停止同步。");
        }
    }
    void Write(string path, string before, string after)
    {
        string dir = Path.GetDirectoryName(path);
        Directory.CreateDirectory(dir);
        string tmp = Path.Combine(dir, ".leaf-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            byte[] bytes = Utf.GetBytes(after);
            using (var stream = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length); stream.Flush(true);
            }
            if (Read(tmp) != after || Read(path) != before) throw new IOException("设备文件已变化，请刷新后重试。");
            // Same-directory rename also works on FAT32. Never truncate the live file.
            File.Move(tmp, path, overwrite: before != null);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    public void Commit(Target current)
    {
        if (current.root != target.root || current.cache != target.cache || current.free < 8388608)
            throw new IOException("请检查设备连接和剩余空间。");
        Extend(configFile, configText, settings, "books", newBooks, "");
        int nextOrder = collections.fields.Values.Select(x => x.Child("settings")).Where(x => x != null)
            .Select(x => x.Order()).DefaultIfEmpty(0).Max();
        Extend(collFile, collText, collections, "weread", newFiles,
            "\n        [\"settings\"] = {\n            [\"order\"] = " + checked(nextOrder + 1) + ",\n        },");
        if (changes.Count == 0) return;
        if (ReadSettings(collFile) != collText || ReadSettings(configFile) != configText)
            throw new IOException("书架刚刚发生变化，请刷新后重试。");
        Backup();
        var done = new Stack<Change>();
        try
        {
            foreach (var c in changes)
            {
                Write(c.path, c.previous, c.next);
                done.Push(c);
                if (Read(c.path) != c.next) throw new IOException("书架写入校验失败。");
            }
        }
        catch
        {
            // New metadata belongs to a verified EPUB and can be reused on retry.
            foreach (var c in done)
            {
                try { if (c.previous != null && Read(c.path) == c.next) Write(c.path, c.next, c.previous); }
                catch { throw new IOException("设备已断开，索引备份保存在电脑。请重新连接后补登记。"); }
            }
            throw;
        }
    }
}
