using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.IO.Compression;

static class Checks
{
    static void Check(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    public static string Sandbox()
    {
        var root = Directory.CreateTempSubdirectory("Shudu QA ").FullName;
        Directory.CreateDirectory(Path.Combine(root, "profile"));
        File.WriteAllText(Path.Combine(root, "profile", ".synthetic-test"), "test");
        return root;
    }
    public static void CleanSandbox(string root)
    {
        var temp = Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath()));
        if (Path.GetDirectoryName(Path.GetFullPath(root)) != temp ||
           !Path.GetFileName(root).StartsWith("Shudu QA ", StringComparison.Ordinal) ||
           new DirectoryInfo(root).LinkTarget != null ||
           !File.Exists(Path.Combine(root, "profile", ".synthetic-test"))) return;
        Directory.Delete(root, true);
    }
    static string Fixture(string home)
    {
        string path = Path.Combine(home, "sample.epub");
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Add(string name, string body)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            w.Write(body);
        }
        Add("mimetype", "application/epub+zip");
        Add("META-INF/container.xml", "<container><rootfiles><rootfile full-path='OEBPS/content.opf'/></rootfiles></container>");
        Add("OEBPS/content.opf", "<package xmlns:dc='http://purl.org/dc/elements/1.1/'><metadata><dc:title>林中小路</dc:title><dc:creator>小舟</dc:creator><dc:publisher>测试出版社</dc:publisher><dc:identifier>urn:isbn:9780306406157</dc:identifier></metadata><manifest><item properties='nav' href='toc.xhtml' id='n'/><item href='one.xhtml' id='s'/></manifest><spine><itemref idref='s'/></spine></package>");
        Add("OEBPS/toc.xhtml", "<html xmlns:epub='http://www.idpf.org/2007/ops'><body><nav epub:type='toc'><a href='one.xhtml#a'>起程</a><a href='one.xhtml#b'>途中</a><a href='one.xhtml#c'>抵达</a></nav></body></html>");
        Add("OEBPS/one.xhtml", "<html><body><p id='a'>测试故事从周一的早晨开始，风刚刚从南边吹起。</p><p id='b'>他们来到树林边，听见泉水声和很远的鸟叫声。</p><p id='c'>到达目的地时，太阳已经落山了，又是很安静的夜晚。</p></body></html>");
        return path;
    }
    public static void Unit()
    {
        string root = Sandbox(), epub = Fixture(root);
        Check(Worker.Text("page").Contains("desk.js") && Worker.Text("js").Contains("X-Desk") &&
              Worker.Text("overlay/weread/lib/batch.lua").Contains("limit = 2") &&
              Worker.Text("worker/start.sh").Contains("SDL_VIDEODRIVER=dummy"), "embedded assets");
        Check(!Library.ValidId("../unsafe") && !Library.ValidId("com1") && Library.ValidId("test_1"), "portable book IDs");
        bool rejected = false;
        try { Library.Guard(root, Path.Combine(root, "..", "outside")); } catch (IOException) { rejected = true; }
        Check(rejected, "reject paths outside the library");
        var volume = Path.Combine(root, "Case with spaces");
        Directory.CreateDirectory(Path.Combine(volume, "documents"));
        Directory.CreateDirectory(Path.Combine(volume, "koreader", "plugins", "weread.koplugin"));
        File.WriteAllText(Path.Combine(volume, "koreader", "koreader.sh"), "");
        Check(!Library.LooksLikeReader(volume), "unrelated drive ignored");
        File.WriteAllText(Path.Combine(volume, "koreader", "plugins", "weread.koplugin", "main.lua"), "");
        Check(Library.LooksLikeReader(volume), "compatible USB layout detected");
        EditionTests.Run(Path.Combine(root, "editions"), epub);
        ShelfTests.Run(Path.Combine(root, "shelf"), epub);
        CleanSandbox(root);
    }

    // Real HTTP server, KOReader, plugin, pipes and EPUB generation. The worker's
    // service calls are replaced with a synthetic catalogue in a new profile.
    public static void Smoke(string origin, string secret, bool hostOnly)
    {
        using var client = new HttpClient { BaseAddress = new Uri(origin), Timeout = TimeSpan.FromSeconds(15) };
        Check(client.GetStringAsync("/").Result.Contains("书渡"), "HTML served on loopback");
        Check(client.PostAsync("/state", null).Result.StatusCode == HttpStatusCode.Forbidden, "session header required");
        client.DefaultRequestHeaders.Add("X-Desk", secret);
        client.DefaultRequestHeaders.Add("Origin", "https://example.org");
        Check(client.PostAsync("/state", null).Result.StatusCode == HttpStatusCode.Forbidden, "cross-origin request denied");
        client.DefaultRequestHeaders.Remove("Origin");
        JsonElement Post(string action, HttpContent body = null)
        {
            using var response = client.PostAsync(action, body ?? new StringContent("")).GetAwaiter().GetResult();
            var data = JsonSerializer.Deserialize<JsonElement>(response.Content.ReadAsStringAsync().Result);
            if (!response.IsSuccessStatusCode) throw new Exception(action + " " + data.GetProperty("error").GetString());
            return data;
        }
        JsonElement Wait(Func<JsonElement, bool> done)
        {
            var deadline = DateTime.UtcNow.AddSeconds(100);
            do
            {
                var state = Post("state");
                if (!state.GetProperty("running").GetBoolean()) throw new Exception(state.GetProperty("warning").GetString());
                if (!state.GetProperty("pending").GetBoolean() && done(state)) return state;
                Thread.Sleep(200);
            } while (DateTime.UtcNow < deadline);
            throw new Exception("Worker did not report the expected state.");
        }
        if (hostOnly)
        {
            Check(Post("state").GetProperty("device").GetProperty("drive").GetString() == "TEST", "host API sees only synthetic device");
            Post("quit");
            return;
        }
        Wait(s => s.GetProperty("books").GetArrayLength() == 12);
        Check(true, "synthetic 12-book shelf");
        Post("source", new ByteArrayContent(File.ReadAllBytes(Fixture(Library.Home))));
        Post("reader?action=download", new StringContent("""{"ids":["web1","web2","web3","web5"],"fast":true}"""));
        bool parallel = false;
        var final = Wait(s =>
        {
            var reader = s.GetProperty("reader");
            if (reader.GetProperty("jobs").ValueKind == JsonValueKind.Array)
            {
                int running = reader.GetProperty("jobs").EnumerateArray().Count(j => j.GetProperty("status").GetString() == "running");
                if (running > 2) throw new Exception("Worker limit exceeded.");
                parallel |= running == 2;
            }
            return !reader.GetProperty("active").GetBoolean();
        });
        var books = final.GetProperty("books").EnumerateArray().ToDictionary(b => b.GetProperty("id").GetString());
        Check(parallel, "two concurrent jobs");
        Check(books["web1"].GetProperty("bytes").GetInt64() > 0 && books["web2"].GetProperty("bytes").GetInt64() > 0 &&
              books["web3"].GetProperty("bytes").GetInt64() == 0, "one failed job isolated");
        Check(books["web5"].GetProperty("source").GetString() == "personal", "whole EPUB chosen over chapters");
        Post("sync?id=web1&drive=TEST");
        Check(Post("state").GetProperty("books")[0].GetProperty("registered").GetBoolean(), "mock Kindle transfer and shelf registration");
        Post("quit");
    }
}
