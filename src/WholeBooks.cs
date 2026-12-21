using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Reflection;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Text;
using System.Diagnostics;

// The public index is searched locally. Only a numeric catalogue ID ever goes
// to a mirror. Nothing about the WeRead account or its shelf travels with it.
static class WholeBooks
{
    public static string Folder { get { return Path.Combine(Library.Home, "sources"); } }
    static readonly Lazy<Dictionary<string, List<int>>> Index = new Lazy<Dictionary<string, List<int>>>(Load);
    static Dictionary<string, List<int>> Load()
    {
        var index = new Dictionary<string, List<int>>();
        using (var raw = Assembly.GetExecutingAssembly().GetManifestResourceStream("pg"))
        using (var gz = new GZipStream(raw, CompressionMode.Decompress))
        using (var r = new StreamReader(gz, Encoding.UTF8))
        {
            string line;
            while ((line = r.ReadLine()) != null)
            {
                string[] row = line.Split('\t');
                int id;
                if (row.Length != 4 || !Int32.TryParse(row[0], out id) || id <= 0) continue;
                var key = Edition.Norm(row[2]);
                if (key == "") continue;
                List<int> group;
                if (!index.TryGetValue(key, out group)) index[key] = group = new List<int>();
                group.Add(id);
            }
        }
        return index;
    }
    public static void Warm() { ThreadPool.QueueUserWorkItem(_ => { try { var n = Index.Value.Count; } catch { } }); }
    public static void Store(Stream input, long length)
    {
        if (length < 100 || length > 400000000) throw new IOException("请选择 400 MB 以内的 EPUB。");
        string tmp = Path.Combine(Folder, Guid.NewGuid().ToString("N") + ".part");
        Library.Guard(Library.Home, tmp);
        try
        {
            using (var f = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write))
            {
                input.CopyTo(f);
                if (f.Length != length) throw new IOException("文件传输不完整。");
            }
            Edition.Read(tmp, true);
            string path = Path.Combine(Folder, Library.Hash(tmp) + ".epub");
            if (!File.Exists(path)) File.Move(tmp, path);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }
    internal sealed class Candidate
    {
        public string file;
        public int pg;
    }
    internal sealed class Plan
    {
        public readonly Dictionary<string, List<Candidate>> byId = new Dictionary<string, List<Candidate>>();
        public readonly CancellationTokenSource stop = new CancellationTokenSource();
        public int sequence = 0;
        public Plan(IEnumerable<Book> selected)
        {
            var local = new Dictionary<string, List<Candidate>>();
            try
            {
                Library.Guard(Library.Home, Folder);
                foreach (string file in Directory.EnumerateFiles(Folder, "*.epub"))
                {
                    try
                    {
                        Library.Guard(Library.Home, file);
                        if (new FileInfo(file).Length > 400000000) continue;
                        string key = Edition.Norm(Edition.Read(file, false).title);
                        if (!local.ContainsKey(key)) local[key] = new List<Candidate>();
                        local[key].Add(new Candidate { file = file });
                    }
                    catch (Exception) { continue; }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            foreach (var b in selected)
            {
                var key = Edition.Norm(b.title);
                if (key == "") continue;
                var group = new List<Candidate>();
                List<Candidate> files;
                if (local.TryGetValue(key, out files)) group.AddRange(files);
                List<int> matches;
                if (Index.Value.TryGetValue(key, out matches))
                    group.AddRange(matches.Take(3).Select(n => new Candidate { pg = n }));
                if (group.Count != 0) byId.Add(b.id, group);
            }
        }
    }
    static void Fetch(int id, string tmp, CancellationToken cancel)
    {
        string[] hosts = { "https://gutenberg.pglaf.org/cache/epub/", "https://mirror.cs.odu.edu/gutenberg-epub/" };
        foreach (string host in hosts)
        {
            cancel.ThrowIfCancellationRequested();
            try
            {
                Downloads.Fetch(host + id + "/pg" + id + "-images-3.epub", tmp, 100000000, TimeSpan.FromSeconds(24), cancel, false);
                return;
            }
            catch (Exception)
            {
                if (File.Exists(tmp)) File.Delete(tmp);
                if (host == hosts.Last()) throw;
            }
        }
    }
    internal static string Resolve(Plan plan, string id, Edition expected)
    {
        if (!Library.ValidId(id) || !plan.byId.ContainsKey(id)) return "missing";
        var cancel = plan.stop.Token;
        string dest = Path.Combine(Library.Inbox, id + ".epub");
        Library.Guard(Library.Home, dest);
        string issue = "mismatch";
        foreach (var candidate in plan.byId[id])
        {
            cancel.ThrowIfCancellationRequested();
            if (File.Exists(dest)) return "existing";
            string tmp = Path.Combine(Library.Inbox, Guid.NewGuid().ToString("N") + ".part");
            string tag = Path.Combine(Library.Inbox, id + ".match.json");
            try
            {
                if (candidate.pg != 0)
                {
                    // The public catalogue does not assert a matching commercial imprint.
                    if (!String.IsNullOrEmpty(expected.isbn) || !String.IsNullOrEmpty(expected.publisher) || !String.IsNullOrEmpty(expected.translator)) continue;
                    try { Fetch(candidate.pg, tmp, cancel); } catch (Exception) { issue = "unavailable"; continue; }
                }
                else
                {
                    Library.Guard(Library.Home, candidate.file);
                    File.Copy(candidate.file, tmp);
                    if (Library.Hash(candidate.file) != Library.Hash(tmp)) throw new InvalidDataException();
                }
                cancel.ThrowIfCancellationRequested();
                Edition edition = Edition.Read(tmp, true);
                if (!edition.Matches(expected, candidate.pg != 0)) continue;
                if (candidate.pg != 0 && !edition.identity.EndsWith("/" + candidate.pg, StringComparison.Ordinal)) continue;
                int count = Library.CheckEpub(tmp, id, true);
                string source = candidate.pg != 0 ? "gutenberg" : "personal";
                string hash = Library.Hash(tmp);
                string record = Library.Serializer().Serialize(new { source, pg = candidate.pg, hash, count, chapters = edition.chapters.Length });
                lock (plan)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (File.Exists(dest)) return "existing";
                    Library.Guard(Library.Home, tag);
                    File.WriteAllText(tag, record, new UTF8Encoding(false));
                    File.Move(tmp, dest);
                }
                return source;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception) { issue = "invalid"; }
            finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
        return issue;
    }
    public static int Count()
    {
        try { Library.Guard(Library.Home, Folder); return Directory.GetFiles(Folder, "*.epub").Length; } catch { return 0; }
    }
}
