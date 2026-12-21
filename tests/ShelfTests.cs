using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using System.Security.Cryptography;

static class ShelfTests
{
    static void Check(bool ok, string test)
    {
        if (!ok) throw new Exception(test);
        Console.WriteLine("PASS " + test);
    }
    internal static void Run(string home, string source)
    {
        Library.Home = home;
        Library.TestRoot = Path.Combine(home, "mock");
        string mock = Path.Combine(home, "mock", "koreader");
        string settings = Path.Combine(mock, "settings"), cfg = Path.Combine(settings, "weread.lua"), coll = Path.Combine(settings, "collection.lua");
        string cache = Path.Combine(mock, "weread", "cache", "web1"), dest = Path.Combine(cache, "WeRead-web1.epub");
        string meta = Path.Combine(cache, "metadata.json"), state = Path.Combine(cache, "reading_state.json");
        Directory.CreateDirectory(settings);
        Directory.CreateDirectory(cache);
        Directory.CreateDirectory(Library.Profile);
        Directory.CreateDirectory(Library.Inbox);
        File.WriteAllText(Path.Combine(Library.Profile, "shelf.json"), "{\"books\":[{\"id\":\"web1\",\"title\":\"山间来信\",\"author\":\"小舟\"}]}");
        File.Copy(source, Path.Combine(Library.Inbox, "web1.epub"));
        File.Copy(source, dest);
        File.WriteAllText(state, "{\"progress\":0.555}");
        string config = "-- test\nreturn {\n    [\"books\"] = {\n        [\"native\"] = { [\"cache_dir\"] = \"/mnt/us/koreader/weread/cache/native\", },\n    },\n    [\"test\"] = \"a}b\\\"c\",\n}\n";
        string favorite = "[\"favorites\"] = { [\"settings\"] = { [\"order\"] = 1, }, },";
        string collection = "-- test\nreturn {\n    " + favorite + "\n    [\"weread\"] = {\n        [1] = { [\"file\"] = \"/mnt/us/旧书.epub\", [\"order\"] = 5, },\n        [\"settings\"] = { [\"order\"] = 2, [\"filter\"] = {}, },\n    },\n}\n";
        File.WriteAllText(cfg, config);
        File.WriteAllText(coll, collection);
        var t = Library.Detect();
        var list = Library.Books(t);
        Check(t.drive == "TEST" && list.Single().repairable, "old transfer detected");
        Check(Library.Repair(t, list) == 1, "repair existing transfer");
        var data = SettingsTable.Parse(File.ReadAllText(coll)).Child("weread");
        Check(data.items.Count == 2 && data.items[2].Order() == 6 && data.items[1].Order() == 5 &&
            data.Child("settings").Child("filter") != null && File.ReadAllText(coll).Contains(favorite), "preserve collection, filter, order and favorites");
        Check(SettingsTable.Parse(File.ReadAllText(cfg)).Child("books").Child("native") != null &&
            File.ReadAllText(cfg).Contains("[\"test\"] = \"a}b\\\"c\""), "preserve unrelated settings and native book");
        Check(Library.Str(Library.Json(meta), "cached_full_book") == "/mnt/us/koreader/weread/cache/web1/WeRead-web1.epub" &&
            File.ReadAllText(state) == "{\"progress\":0.555}" && Library.Hash(dest) == Library.Hash(source), "Kindle path with progress and original bytes unchanged");
        var backup = Directory.GetFiles(Path.Combine(home, "index-backups"), "weread.lua.backup", SearchOption.AllDirectories).Single();
        Check(Encoding.UTF8.GetString(Backups.Open(File.ReadAllBytes(backup))) == config,
            "encrypted rollback copy matches original");
        var before = new[] { cfg, coll, meta, state, dest }.Select(Library.Hash).ToArray();
        list = Library.Books(t);
        Check(list.Single().registered && Library.Repair(t, list) == 0, "second repair is a no-op");
        Library.Transfer(list.Single(), t);
        Check(before.SequenceEqual(new[] { cfg, coll, meta, state, dest }.Select(Library.Hash)), "duplicate sync leaves all files unchanged");
        File.WriteAllText(coll, collection);
        var stale = new LocalShelf(t);
        stale.Add(list.Single(), dest);
        File.WriteAllText(coll, collection + "\n");
        bool rejected = false;
        try { stale.Commit(t); } catch (IOException) { rejected = true; }
        Check(rejected && File.ReadAllText(coll) == collection + "\n", "stale write rejected");
        File.AppendAllText(dest, "different");
        Check(Library.Repair(t, Library.Books(t)) == 0 && File.ReadAllText(coll) == collection + "\n", "conflicting EPUB skipped");
        File.WriteAllText(coll, "return { [\"weread\"] = { [2] = {}, }, }\n");
        Library.Books(t);
        Check(t.shelfError != "", "damaged index blocks writes");
        File.WriteAllText(coll, "return { [\"weread\"] = function() end, }\n");
        t = Library.Detect(); Library.Books(t);
        Check(t.shelfError != "", "nonliteral configuration rejected");
    }
}
