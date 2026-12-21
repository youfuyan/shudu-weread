using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Diagnostics;
using System.Text;
using System.Collections.Generic;

// One supervised, windowless Linux process. Messages use anonymous inherited
// pipes. Neither the QR challenge nor an optional phone code is stored on disk.
static class ReaderHost
{
    static Process child;
    static Stream channel;
    static DateTime started;
    static int sequence;
    static readonly object writeLock = new object();
    static volatile WholeBooks.Plan plan;
    static volatile Dictionary<string, object> report;
    static string error = "";
    static readonly UTF8Encoding Utf = new UTF8Encoding(false);
    public static bool Running { get { return child != null && !child.HasExited; } }
    public static Dictionary<string, object> Status { get { return Running ? report : null; } }
    public static bool Flag(string key)
    {
        var v = Status; object value;
        return v != null && v.TryGetValue(key, out value) && value is bool && (bool)value;
    }
    public static bool Busy { get { return Flag("active"); } }
    public static string Phase { get { return Library.Str(Status, "phase"); } }
    public static bool Pending
    {
        get
        {
            if (!Running || sequence == 0) return false;
            object ack; var r = report;
            return r == null || !r.TryGetValue("ack", out ack) || Convert.ToInt32(ack) < sequence;
        }
    }
    public static string Warning
    {
        get
        {
            if (child != null && !Running)
            {
                error = child.ExitCode == 43 ? "已有后台实例在运行，请稍后重试。" :
                      child.ExitCode == 0 ? "后台已退出。" : "后台启动失败，请检查 WSL 或 Docker，并重新运行启动脚本。";
                DisposeProcess();
            }
            if (Running && report == null && (DateTime.UtcNow - started).TotalSeconds > 45)
                return "后台初始化时间较长，请检查 WSL 或 Docker 状态。";
            return error;
        }
    }
    static void DisposeProcess()
    {
        CancelSearch();
        if (child != null) child.Dispose();
        channel = null; child = null; report = null; sequence = 0;
    }
    public static void Start()
    {
        if (Running) return;
        DisposeProcess();
        var info = Worker.Launch();
        info.UseShellExecute = false; info.CreateNoWindow = true; info.WindowStyle = ProcessWindowStyle.Hidden;
        info.RedirectStandardInput = true; info.RedirectStandardOutput = true; info.RedirectStandardError = true;
        info.StandardOutputEncoding = Utf; info.StandardErrorEncoding = Utf;
        var proc = new Process { StartInfo = info };
        proc.OutputDataReceived += (sender, e) =>
        {
            string line = e.Data;
            if (line != null && line.StartsWith("LEAF3\t", StringComparison.Ordinal) && line.Length <= 6000000 && child == proc)
            {
                var current = plan;
                if (current != null) ThreadPool.QueueUserWorkItem(_ => Resolve(proc, current, line.Substring(6)));
                return;
            }
            if (line == null || !line.StartsWith("LEAF2\t", StringComparison.Ordinal) || line.Length > 6000000) return;
            try
            {
                var data = Library.Serializer().Deserialize<Dictionary<string, object>>(line.Substring(6));
                if (child == proc && data.ContainsKey("phase") && data.ContainsKey("ack")) report = data;
            }
            catch { }
        };
        // Consume diagnostic output without persisting account details or requests.
        proc.ErrorDataReceived += (sender, e) => { };
        proc.Start();
        child = proc; started = DateTime.UtcNow; error = "";
        channel = proc.StandardInput.BaseStream;
        proc.BeginOutputReadLine(); proc.BeginErrorReadLine();
    }
    public static void Ensure()
    {
        try { Start(); } catch { error = "无法启动下载服务，请检查 WSL 或 Docker。"; }
    }
    static void CancelSearch()
    {
        var current = plan;
        if (current == null) return;
        lock (current)
        {
            plan = null;
            current.stop.Cancel();
        }
    }
    static void Write(object message)
    {
        var bytes = Utf.GetBytes(Library.Serializer().Serialize(message) + "\n");
        channel.Write(bytes, 0, bytes.Length); channel.Flush();
    }
    static void Resolve(Process proc, WholeBooks.Plan current, string json)
    {
        try
        {
            var msg = Library.Serializer().Deserialize<Dictionary<string, object>>(json);
            string id = Library.Str(msg, "id");
            if (child != proc || plan != current || Convert.ToInt32(msg["seq"]) != current.sequence || !current.byId.ContainsKey(id)) return;
            string result = "unavailable";
            try
            {
                string[] toc = ((System.Collections.IList)msg["chapters"]).Cast<object>().OfType<string>().ToArray();
                result = WholeBooks.Resolve(current, id, new Edition
                {
                    title = Library.Str(msg, "title"),
                    author = Library.Str(msg, "author"),
                    isbn = Library.Str(msg, "isbn"),
                    publisher = Library.Str(msg, "publisher"),
                    translator = Library.Str(msg, "translator"),
                    chapters = toc
                });
            }
            catch (OperationCanceledException) { return; }
            catch (Exception) { }
            lock (writeLock)
            {
                if (plan == current && child == proc && !current.stop.IsCancellationRequested)
                    Write(new { seq = current.sequence, action = "source", id, result });
            }
        }
        catch (Exception) { }
    }
    static void Send(string action, string[] ids, bool notes, string code, bool fast = true)
    {
        lock (writeLock)
        {
            string[] probe = plan != null && action == "download" ? plan.byId.Keys.ToArray() : new string[0];
            Write(new { seq = sequence + 1, action, ids, notes, code, probe, fast });
            sequence++;
        }
    }
    public static void Command(string action, string body)
    {
        if (action == "start") { Start(); return; }
        if (!Running || report == null) throw new IOException("后台尚未就绪，请稍候重试。");
        if (Pending) throw new IOException("正在处理上一个请求，请稍候。");
        if (Busy && action != "stop") throw new IOException("请等待本批下载完成。");
        if (Phase == "auth" && action != "cancel" && action != "verify" && action != "login")
            throw new IOException("请先完成扫码或取消登录。");
        bool notes = false, fast = true;
        string[] ids = null;
        string code = null;
        switch (action)
        {
            case "download":
                if (Phase != "ready") throw new IOException("请先扫码登录。");
                var options = Library.Serializer().Deserialize<Dictionary<string, object>>(body);
                object raw, withNotes;
                if (options == null || !options.TryGetValue("ids", out raw) || !(raw is System.Collections.IList))
                    throw new IOException("请勾选要下载的书。");
                ids = ((System.Collections.IList)raw).Cast<object>().Select(o => o as string).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                if (ids.Length == 0 || ids.Length > 1000 || ids.Any(id => !Library.ValidId(id)))
                    throw new IOException("每批可选择 1 至 1000 本书。");
                notes = options.TryGetValue("notes", out withNotes) && withNotes is bool && (bool)withNotes;
                var selected = Library.Books(new Target()).Where(b => b.remote && b.bytes == 0 && ids.Contains(b.id)).ToList();
                var choices = new HashSet<string>(selected.Select(b => b.id));
                if (!ids.All(choices.Contains)) throw new IOException("书架或本地缓存已有变化，请刷新后重试。");
                object pref;
                fast = !options.TryGetValue("fast", out pref) || !(pref is bool) || (bool)pref;
                CancelSearch();
                if (fast && !notes)
                {
                    try { plan = new WholeBooks.Plan(selected) { sequence = sequence + 1 }; } catch (Exception) { plan = null; }
                }
                break;
            case "verify":
                if (!Flag("otp") || !System.Text.RegularExpressions.Regex.IsMatch(body, @"\A[0-9]{4}\z"))
                    throw new IOException("请输入手机显示的四位验证码。");
                code = body; break;
            case "stop": if (!Busy) return; CancelSearch(); break;
            case "cancel": if (Phase != "auth") return; break;
            case "refresh": if (Phase != "ready") throw new IOException("请先扫码登录。"); break;
            case "login": break;
            default: throw new IOException("无法识别该操作。");
        }
        Send(action, ids, notes, code, fast);
    }
    public static bool Shutdown()
    {
        if (!Running) return true;
        if (Busy || Pending) return false;
        // Closing the command pipe also ends the worker loop on launcher exit.
        if (report != null) Send("quit", null, false, null);
        else channel.Close();
        if (!child.WaitForExit(13000)) return false;
        DisposeProcess(); return true;
    }
}
