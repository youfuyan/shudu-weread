using System;
using System.IO;
using System.Security.Cryptography;

// Existing Kindle settings can contain account data. Keep the key separate
// from index-backups so copying just that directory won't expose settings.
static class Backups
{
    static byte[] Key(bool create)
    {
        string path = Path.Combine(Library.Home, "index.key");
        Library.Guard(Library.Home, path);
        if (create && !File.Exists(path))
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
                options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using var f = new FileStream(path, options);
            f.Write(RandomNumberGenerator.GetBytes(32));
            f.Flush(true);
        }
        return File.ReadAllBytes(path);
    }
    public static byte[] Seal(byte[] data)
    {
        var blob = new byte[data.Length + 28];
        RandomNumberGenerator.Fill(blob.AsSpan(0, 12));
        using var cipher = new AesGcm(Key(true), 16);
        cipher.Encrypt(blob.AsSpan(0, 12), data, blob.AsSpan(28), blob.AsSpan(12, 16));
        return blob;
    }
    public static byte[] Open(byte[] blob)
    {
        var data = new byte[blob.Length - 28];
        using var cipher = new AesGcm(Key(false), 16);
        cipher.Decrypt(blob.AsSpan(0, 12), blob.AsSpan(28), blob.AsSpan(12, 16), data);
        return data;
    }
    public static void Export(string relative)
    {
        string root = Path.Combine(Library.Home, "index-backups");
        var file = Path.GetFullPath(relative, root);
        Library.Guard(root, file);
        if (!file.EndsWith(".backup", StringComparison.Ordinal)) throw new ArgumentException("Select a .backup file.");
        var contents = Open(File.ReadAllBytes(file));
        using var dst = new FileStream(file + ".recovered", FileMode.CreateNew, FileAccess.Write);
        dst.Write(contents);
        Console.WriteLine("Recovered beside the backup. Keep this plaintext file private.");
    }
}
