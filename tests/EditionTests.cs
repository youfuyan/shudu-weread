using System;
using System.IO;
using System.Linq;
using System.IO.Compression;
using System.Collections.Generic;
using System.Threading;
class EditionTests
{
    static void Test(bool ok, string label)
    {
        if (!ok) throw new Exception(label);
        Console.WriteLine("PASS " + label);
    }
    internal static void Run(string home, string file)
    {
        Library.Home = home;
        Directory.CreateDirectory(Library.Inbox);
        Directory.CreateDirectory(WholeBooks.Folder);
        Directory.CreateDirectory(Library.Profile);
        using (var input = File.OpenRead(file)) WholeBooks.Store(input, input.Length);
        using (var input = File.OpenRead(file)) WholeBooks.Store(input, input.Length);
        Test(WholeBooks.Count() == 1, "source upload + SHA-256 deduplication");
        var a = Edition.Read(file, true);
        var b = new Edition { title = a.title, author = a.author, isbn = "0-306-40615-2", publisher = a.publisher, chapters = a.chapters };
        Test(a.Matches(b, false), "ISBN-10 and ISBN-13 identify same edition");
        b.chapters = a.chapters.Reverse().ToArray();
        Test(!a.Matches(b, false), "reordered chapters rejected");
        b.chapters = a.chapters; b.translator = "译者";
        Test(!a.Matches(b, false), "translation conflict rejected");
        b.translator = ""; b.author = "其他作者";
        Test(!a.Matches(b, false), "author conflict rejected");
        b.author = a.author; b.publisher = "其他出版社";
        Test(!a.Matches(b, false), "publisher conflict rejected");
        var broken = Path.Combine(Library.Home, "broken.epub"); File.Copy(file, broken);
        using (var zip = ZipFile.Open(broken, ZipArchiveMode.Update)) zip.GetEntry("OEBPS/one.xhtml").Delete();
        bool failed = false;
        try { Edition.Read(broken, true); } catch (Exception) { failed = true; }
        Test(failed, "missing chapter rejected");
        var book = new Book { id = "tester", title = "红楼梦", author = "曹雪芹" };
        var p = new WholeBooks.Plan(new[] { book });
        Test(p.byId["tester"].Any(x => x.pg == 24264), "simplified Chinese matches traditional title in embedded index");
        var local = new Book { id = "local", title = a.title, author = a.author };
        var plan = new WholeBooks.Plan(new[] { local });
        Test(WholeBooks.Resolve(plan, local.id, a) == "personal", "verified local edition preferred");
        var tag = Library.Json(Path.Combine(Library.Inbox, "local.match.json"));
        Test(Library.Str(tag, "hash") == Library.Hash(file), "SHA-256 receipt for selected edition");
    }
}
