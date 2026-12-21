using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

static class Downloads
{
    public static void Fetch(string url, string file, long limit, TimeSpan timeout, CancellationToken cancel, bool redirects)
    {
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = redirects });
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Shudu/3.0");
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timer.CancelAfter(timeout);
        using var response = client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timer.Token).GetAwaiter().GetResult();
        response.EnsureSuccessStatusCode();
        long? size = response.Content.Headers.ContentLength;
        if (size > limit) throw new InvalidDataException("Download too large.");
        using var input = response.Content.ReadAsStream(timer.Token);
        using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
        byte[] buf = new byte[65536];
        int n;
        while ((n = input.ReadAsync(buf.AsMemory(), timer.Token).AsTask().GetAwaiter().GetResult()) > 0)
        {
            if (output.Length + n > limit) throw new InvalidDataException("Download too large.");
            output.Write(buf, 0, n);
        }
        if (size.HasValue && size.Value != output.Length) throw new InvalidDataException("Incomplete download.");
    }
    public static void Require(string name, string url, string digest)
    {
        string dest = Path.Combine(Library.Home, name);
        Library.Guard(Library.Home, dest);
        if (File.Exists(dest) && Library.Hash(dest) == digest) return;
        string tmp = dest + "." + Guid.NewGuid().ToString("N") + ".part";
        Console.WriteLine("Downloading and verifying " + name + " …");
        try
        {
            Fetch(url, tmp, 200000000, TimeSpan.FromMinutes(10), CancellationToken.None, true);
            if (Library.Hash(tmp) != digest) throw new InvalidDataException("SHA-256 mismatch for " + name);
            File.Move(tmp, dest, true);
        }
        finally { File.Delete(tmp); }
    }
}

static class Worker
{
    static readonly Assembly App = Assembly.GetExecutingAssembly();
    static string Backend => Environment.GetEnvironmentVariable("SHUDU_BACKEND") ??
        (OperatingSystem.IsWindows() ? "wsl" : OperatingSystem.IsMacOS() ? "docker" : "linux");
    static string Platform => RuntimeInformation.OSArchitecture switch
    {
        Architecture.Arm64 => "arm64",
        Architecture.X64 => "amd64",
        _ => throw new PlatformNotSupportedException("Requires a 64-bit Intel/AMD or ARM system.")
    };
    static string Image => "shudu-reader:3.0-" + Platform;
    static string Docker => OperatingSystem.IsMacOS() && File.Exists("/Applications/Docker.app/Contents/Resources/bin/docker")
        ? "/Applications/Docker.app/Contents/Resources/bin/docker" : "docker";
    public static Stream Resource(string key)
    {
        foreach (var name in App.GetManifestResourceNames())
            if (name.Replace('\\', '/') == key) return App.GetManifestResourceStream(name);
        throw new InvalidDataException("Missing asset " + key);
    }
    public static string Text(string key)
    {
        using var r = new StreamReader(Resource(key));
        return r.ReadToEnd().Replace("\r\n", "\n");
    }
    static void Asset(string key, string path, bool preserve = false)
    {
        Library.Guard(Library.Home, path);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        if (preserve && File.Exists(path)) return;
        string body = Text(key);
        if (File.Exists(path) && File.ReadAllText(path) == body) return;
        string tmp = path + "." + Guid.NewGuid().ToString("N");
        File.WriteAllText(tmp, body, new UTF8Encoding(false));
        File.Move(tmp, path, true);
    }
    static ProcessStartInfo Info(string exe, params string[] args)
    {
        var p = new ProcessStartInfo(exe) { WorkingDirectory = Library.Home, UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in args) p.ArgumentList.Add(a);
        return p;
    }
    static void PrepareDocker()
    {
        var inspect = Info(Docker, "image", "inspect", "--format", "{{.Id}}", Image);
        inspect.RedirectStandardOutput = true;
        inspect.RedirectStandardError = true;
        using var probe = Process.Start(inspect);
        probe.WaitForExit();
        if (probe.ExitCode == 0) return;
        // Only the Dockerfile goes to the builder. The profile is never a build context.
        var info = Info(Docker, "build", "--platform", "linux/" + Platform, "-t", Image, "-");
        info.RedirectStandardInput = true;
        using var build = Process.Start(info);
        build.StandardInput.Write(Text("worker/Dockerfile"));
        build.StandardInput.Close();
        build.WaitForExit();
        if (build.ExitCode != 0) throw new IOException("Start Docker Desktop, check its network access and retry.");
    }
    public static void Prepare(bool fixture)
    {
        var root = Library.Home;
        foreach (var dir in new[] { Library.Cache, Library.Inbox, WholeBooks.Folder })
        {
            Library.Guard(root, dir);
            Directory.CreateDirectory(dir);
        }
        WholeBooks.Warm();
        bool arm = Platform == "arm64";
        string arch = arm ? "aarch64" : "x86_64";
        Downloads.Require("reader.AppImage",
            "https://github.com/koreader/koreader/releases/download/v2026.07.1/koreader-v2026.07.1-" + arch + ".AppImage",
            arm ? "FFF2394E2D896F4DF61501D89C1AE7F53903C34433B5E587551ED2279F90AB10" :
                "E60ED106CF4E824D50394A259B3AA6C46FB1DAEE189DF73A1734E5732B5DC245");
        Downloads.Require("plugin.zip",
            "https://github.com/pengcw/weread2.koplugin/releases/download/v1.0.0/weread.koplugin-v1.0.0.zip",
            "3A5CA8AFA86ADA2932CBD597EE03921106E55BD9754CA6FA3FD963633E69A803");
        string profile = Library.Profile;
        Asset("worker/start.sh", Path.Combine(root, "start.sh"));
        Asset("worker/2-desk.lua", Path.Combine(profile, "patches", "2-desk.lua"));
        Asset("worker/delivery.lua", Path.Combine(profile, "leaf-delivery.lua"));
        Asset("worker/defaults.lua", Path.Combine(profile, "settings.reader.lua"), true);
        if (fixture) Asset("tests/2-fixture.lua", Path.Combine(profile, "patches", "2-fixture.lua"));
        string plugin = Path.Combine(profile, "plugins", "weread.koplugin");
        Library.Guard(root, plugin);
        if (!Directory.Exists(plugin))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(plugin));
            var tmp = Path.Combine(root, "install-" + Guid.NewGuid().ToString("N"));
            ZipFile.ExtractToDirectory(Path.Combine(root, "plugin.zip"), tmp);
            Directory.Move(Path.Combine(tmp, "weread.koplugin"), plugin);
            Directory.Delete(tmp);
        }
        foreach (var name in App.GetManifestResourceNames())
        {
            var key = name.Replace('\\', '/');
            if (key.StartsWith("overlay/weread/")) Asset(key, Path.Combine(plugin, key.Substring(8)));
        }
        if (!File.Exists(Path.Combine(plugin, "weread", "lib", "batch.lua"))) throw new IOException("Missing batch module.");
        if (Backend == "docker") PrepareDocker();
    }
    [DllImport("libc")] static extern uint getuid();
    [DllImport("libc")] static extern uint getgid();
    public static ProcessStartInfo Launch()
    {
        var home = Library.Home;
        if (Backend == "wsl" && OperatingSystem.IsWindows())
            return Info(Path.Combine(Environment.SystemDirectory, "wsl.exe"), "--distribution",
                Environment.GetEnvironmentVariable("SHUDU_WSL_DISTRO") ?? "Ubuntu-22.04", "--cd", home, "--exec", "/bin/bash", "./start.sh");
        if (Backend == "linux" && OperatingSystem.IsLinux()) return Info("/bin/bash", "./start.sh");
        if (Backend != "docker") throw new IOException("Unexpected SHUDU_BACKEND.");
        // Linux bind mounts keep the host UID. Let the desktop account read and
        // remove the test files even when Docker runs a root-owned daemon.
        string uid = OperatingSystem.IsWindows() ? "0:0" : getuid() + ":" + getgid();
        return Info(Docker, "run", "--rm", "-i", "--init", "--platform", "linux/" + Platform,
            "--user", uid, "--env", "HOME=/tmp",
            "--cap-drop=ALL", "--security-opt=no-new-privileges", "-w", "/desk",
            "--mount", "type=bind,source=" + Library.Profile + ",target=/desk/profile",
            "--mount", "type=bind,source=" + Path.Combine(home, "reader.AppImage") + ",target=/desk/reader.AppImage,readonly",
            "--mount", "type=bind,source=" + Path.Combine(home, "start.sh") + ",target=/desk/start.sh,readonly",
            Image, "/bin/bash", "./start.sh");
    }
}
