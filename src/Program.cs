using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Threading;
using System.Security.Cryptography;

static class Desk
{
    static readonly UTF8Encoding Utf = new UTF8Encoding(false);
    static readonly object Gate = new object();
    static readonly string Secret = Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");
    static readonly HttpListener Server = new HttpListener();
    static DateTime last = DateTime.UtcNow;
    static string origin;
    static volatile bool stop;
    static object State()
    {
        var target = Library.Detect();
        var warning = ReaderHost.Warning;
        return new
        {
            device = target,
            books = Library.Books(target),
            running = ReaderHost.Running,
            reader = ReaderHost.Status,
            warning,
            pending = ReaderHost.Pending,
            version = 3,
            build = "3.0",
            sources = WholeBooks.Count()
        };
    }
    static string Body(HttpListenerRequest q)
    {
        if (q.ContentLength64 < 0 || q.ContentLength64 > 130000) throw new IOException("请求内容过大。");
        using (var r = new StreamReader(q.InputStream, Utf)) return r.ReadToEnd();
    }
    static void Send(HttpListenerContext c, string s, string type, int code = 200)
    {
        var data = Utf.GetBytes(s);
        var r = c.Response;
        r.StatusCode = code; r.ContentType = type + "; charset=utf-8"; r.ContentLength64 = data.Length;
        r.Headers["Cache-Control"] = "no-store";
        r.Headers["X-Content-Type-Options"] = "nosniff";
        r.Headers["X-Frame-Options"] = "DENY";
        r.Headers["Referrer-Policy"] = "no-referrer";
        r.Headers["Content-Security-Policy"] = "default-src 'none'; connect-src 'self'; img-src 'self' data:; style-src 'unsafe-inline'; script-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";
        r.OutputStream.Write(data, 0, data.Length);
    }
    static void Reply(HttpListenerContext c, object data, int code = 200)
    {
        Send(c, Library.Serializer().Serialize(data), "application/json", code);
    }
    static void Serve(HttpListenerContext c)
    {
        try
        {
            var q = c.Request;
            string path = q.Url.AbsolutePath;
            if (!IPAddress.IsLoopback(q.RemoteEndPoint.Address) || q.Headers["Host"] != origin.Substring(7) ||
              (q.Headers["Origin"] != null && q.Headers["Origin"] != origin)) { Reply(c, new { error = "本机访问受限。" }, 403); return; }
            if (q.HttpMethod == "GET" && path == "/") { Send(c, Worker.Text("page"), "text/html"); return; }
            if (q.HttpMethod == "GET" && path == "/desk.js") { Send(c, Worker.Text("js"), "text/javascript"); return; }
            if (q.HttpMethod != "POST" || q.Headers["X-Desk"] != Secret) { Reply(c, new { error = "请重新双击工具打开。" }, 403); return; }
            string id = q.QueryString["id"];
            lock (Gate)
            {
                last = DateTime.UtcNow;
                if (path == "/state") { Reply(c, State()); return; }

                if (path == "/reader")
                {
                    ReaderHost.Command(q.QueryString["action"], Body(q));
                    Reply(c, new { ok = true }); return;
                }
                if (path == "/repair")
                {
                    var device = Library.Detect();
                    if (!device.connected || q.QueryString["drive"] != device.drive) throw new IOException("请确认已连接原来的 Kindle。");
                    var books = Library.Books(device);
                    int expected = books.Count(b => b.repairable);
                    int count = Library.Repair(device, books);
                    Reply(c, new { count, skipped = expected - count }); return;
                }
                if (path == "/sync")
                {
                    var device = Library.Detect();
                    if (!device.connected || q.QueryString["drive"] != device.drive) throw new IOException("请确认已连接原来的 Kindle。");
                    var book = Library.Books(device).FirstOrDefault(b => b.id == id);
                    if (book == null) throw new IOException("请刷新书架后重试。");
                    if (book.bytes == 0 || book.issue != null) throw new IOException("书籍尚未完整下载。");
                    var message = Library.Transfer(book, device);
                    Reply(c, new { message = message }); return;
                }
                if (path == "/source")
                {
                    if (ReaderHost.Busy || ReaderHost.Pending) throw new IOException("下载完成后再添加书源。");
                    Library.Guard(Library.Home, WholeBooks.Folder);
                    Directory.CreateDirectory(WholeBooks.Folder);
                    WholeBooks.Store(q.InputStream, q.ContentLength64);
                    Reply(c, new { ok = true }); return;
                }
                if (path == "/import")
                {
                    if (ReaderHost.Busy || ReaderHost.Pending) throw new IOException("下载完成后再配对 EPUB。");
                    Library.Import(id, q.InputStream, q.ContentLength64);
                    Reply(c, new { ok = true }); return;
                }
                if (path == "/quit")
                {
                    if (!ReaderHost.Shutdown()) throw new IOException("后台任务未结束，请稍后再退出或先停止本批。");
                    Reply(c, new { ok = true }); stop = true; return;
                }
                Reply(c, new { error = "无此操作。" }, 404);
            }
        }
        catch (Exception e)
        {
            try
            {
                string msg = e.Message;
                if (e is UnauthorizedAccessException) msg = "没有写入权限，请检查 USB 存储状态。";
                else if (!(e is IOException || e is InvalidDataException) || msg.Contains("\\") || msg.Length > 125)
                    msg = "操作未完成。请确认设备和文件状态，再试一次。";
                Reply(c, new { error = msg }, 400);
            }
            catch (Exception) { }
        }
        finally { try { c.Response.Close(); } catch (Exception) { } }
    }
    static void Open(string url)
    {
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }
    static void Run(bool smoke, bool hostOnly = false)
    {
        var trial = new TcpListener(IPAddress.Loopback, 0);
        trial.Start();
        int port = ((IPEndPoint)trial.LocalEndpoint).Port;
        trial.Stop();
        origin = "http://127.0.0.1:" + port;
        Server.Prefixes.Add(origin + "/");
        Server.Start();
        string entry = origin + "/#" + Secret;
        string link = Path.Combine(Library.Home, "desk.url.txt");
        try
        {
            File.WriteAllText(link, entry, Utf);
            if (!hostOnly) ReaderHost.Ensure();
            if (!smoke) Open(entry);
            var test = smoke ? System.Threading.Tasks.Task.Run(() => Checks.Smoke(origin, Secret, hostOnly)) : null;
            while (!stop)
            {
                var request = Server.GetContextAsync();
                while (!request.Wait(500))
                {
                    if (stop || (test != null && test.IsCompleted)) break;
                    if ((DateTime.UtcNow - last).TotalMinutes > 8)
                    {
                        lock (Gate)
                        {
                            if ((DateTime.UtcNow - last).TotalMinutes > 8 && !ReaderHost.Busy && !ReaderHost.Pending && ReaderHost.Shutdown()) return;
                        }
                    }
                }
                if (stop || (test != null && test.IsCompleted)) break;
                var context = request.Result;
                ThreadPool.QueueUserWorkItem(_ => Serve(context));
            }
            test?.GetAwaiter().GetResult();
        }
        finally
        {
            Server.Close();
            File.Delete(link);
            if (smoke) ReaderHost.Shutdown();
        }
    }
    [STAThread]
    static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = Utf;
            string mode = args.FirstOrDefault();
            bool smoke = mode is "--smoke" or "--test";
            if (smoke)
            {
                if (mode == "--test") Checks.Unit();
                Library.Home = Checks.Sandbox();
                Library.TestRoot = Path.Combine(Library.Home, "mock");
                Directory.CreateDirectory(Library.TestRoot);
            }
            else
            {
                Library.Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ShuduWeRead");
                if (OperatingSystem.IsMacOS())
                    Library.Home = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "ShuduWeRead");
            }
            Directory.CreateDirectory(Library.Home);
            if (!OperatingSystem.IsWindows())
                File.SetUnixFileMode(Library.Home, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            if (mode == "--recover" && args.Length == 2) { Backups.Export(args[1]); return 0; }
            if (mode != null && !smoke && mode != "--prepare")
            {
                Console.Error.WriteLine("Usage: Shudu [--prepare | --test | --smoke | --recover <relative .backup path>]");
                return 2;
            }
            string name = "Shudu-" + Convert.ToHexString(SHA256.HashData(Utf.GetBytes(Library.Home))).Substring(0, 24);
            using var mutex = new Mutex(true, name, out bool own);
            if (!own)
            {
                string link = Path.Combine(Library.Home, "desk.url.txt");
                if (File.Exists(link))
                {
                    string url = File.ReadAllText(link);
                    if (System.Text.RegularExpressions.Regex.IsMatch(url, @"\Ahttp://127\.0\.0\.1:\d{1,5}/#[a-f0-9]{64}\z")) Open(url);
                }
                else Console.WriteLine("Shudu is starting. Please wait.");
                return 0;
            }
            Console.WriteLine("书渡 · Shudu 3.0");
            if (mode != "--test") Worker.Prepare(smoke);
            if (mode == "--prepare") return 0;
            Run(smoke, mode == "--test");
            if (smoke) Checks.CleanSandbox(Library.Home);
            return 0;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine(e.Message);
            if (args.FirstOrDefault() is "--test" or "--smoke") Console.Error.WriteLine(e.StackTrace);
            return 1;
        }
    }
}
