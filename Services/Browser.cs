using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>The link to the Pebbles browser extension. The browser starts Pebbles for each new message and only this one extension may do that; no port is opened.</summary>
public static class Browser
{
    public const string Id = "ojhkafjjnkgdiodkgkeapoiplcdcjfgf", Host = "com.pebbles.memory"; private const string Origin = "chrome-extension://" + Id + "/";
    public static string Folder => Path.Combine(AppContext.BaseDirectory, "extension");
    private static string Stamp => AppPaths.File("browser.stamp");
    public static DateTime? LastSaved => File.Exists(Stamp) ? File.GetLastWriteTime(Stamp) : null;
    public static bool IsCall(string[] a) => a.Length > 0 && a[0].StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase);

    private static readonly (string Name, string Exe, string Key, string Page)[] Known =
    {
        ("Chrome", "chrome.exe", @"Software\Google\Chrome\NativeMessagingHosts\", "chrome://extensions/"), ("Edge", "msedge.exe", @"Software\Microsoft\Edge\NativeMessagingHosts\", "edge://extensions/"), ("Brave", "brave.exe", @"Software\BraveSoftware\Brave-Browser\NativeMessagingHosts\", "brave://extensions/")
    };
    /// <summary>The settings folders of the browsers on macOS and Linux. A browser that was started once has one.</summary>
    private static IEnumerable<(string Name, string Dir, string Page)> Others { get
    {
        string b = OperatingSystem.IsMacOS() ? Path.Combine(AppPaths.Home, "Library", "Application Support") : Path.Combine(AppPaths.Home, ".config"); bool mac = OperatingSystem.IsMacOS();
        return new[] { ("Chrome", Path.Combine(b, mac ? "Google/Chrome" : "google-chrome"), "chrome://extensions/"), ("Edge", Path.Combine(b, mac ? "Microsoft Edge" : "microsoft-edge"), "edge://extensions/"), ("Brave", Path.Combine(b, "BraveSoftware/Brave-Browser"), "brave://extensions/"), ("Chromium", Path.Combine(b, mac ? "Chromium" : "chromium"), "chrome://extensions/") };
    } }
    public record App(string Name, string Path, string Page);
    public static List<App> Installed()
    {
        var l = new List<App>(); if (!OperatingSystem.IsWindows()) return Others.Where(o => Directory.Exists(o.Dir)).Select(o => new App(o.Name, "", o.Page)).ToList();
        foreach (var k in Known) foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            { using var r = root.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\" + k.Exe); if (r?.GetValue("") is string p && File.Exists(p.Trim('"'))) { l.Add(new(k.Name, p.Trim('"'), k.Page)); break; } }
        return l;
    }
    /// <summary>Tells the browsers where Pebbles is. Only for this Windows account.</summary>
    public static void Register()
    {
        var f = AppPaths.File("browser.json"); Directory.CreateDirectory(AppPaths.Data);
        File.WriteAllText(f, new JsonObject { ["name"] = Host, ["description"] = "Pebbles", ["path"] = Environment.ProcessPath, ["type"] = "stdio", ["allowed_origins"] = new JsonArray(Origin) }.ToJsonString(new() { WriteIndented = true }), new UTF8Encoding(false));
        if (!OperatingSystem.IsWindows()) { foreach (var x in Others.Where(x => Directory.Exists(x.Dir))) { var d = Path.Combine(x.Dir, "NativeMessagingHosts"); Directory.CreateDirectory(d); File.Copy(f, Path.Combine(d, Host + ".json"), true); } return; }
        foreach (var k in Known) { using var r = Registry.CurrentUser.CreateSubKey(k.Key + Host); r.SetValue("", f); }
    }
    public static void Open(App a) => Process.Start(new ProcessStartInfo(a.Path, a.Page) { UseShellExecute = true });

    /// <summary>One call from the browser: a size in four bytes, then JSON. The answer has the same form.</summary>
    public static int Serve(string[] args)
    {
        using var i = Console.OpenStandardInput(); using var o = Console.OpenStandardOutput(); if (!args[0].Equals(Origin, StringComparison.OrdinalIgnoreCase)) return 1; var size = new byte[4];
        while (i.ReadAtLeast(size, 4, false) == 4)
        {
            int n = BitConverter.ToInt32(size); if (n is <= 0 or > 32_000_000) return 1; var b = new byte[n]; if (i.ReadAtLeast(b, n, false) < n) return 1; JsonObject a;
            try { a = Answer(JsonNode.Parse(b) as JsonObject ?? new()); } catch (Exception e) { Log.Write(e); a = new() { ["ok"] = false, ["retry"] = e is not (JsonException or InvalidOperationException or FormatException) }; }
            var r = Encoding.UTF8.GetBytes(a.ToJsonString()); o.Write(BitConverter.GetBytes(r.Length)); o.Write(r); o.Flush();
        }
        return 0;
    }
    private static JsonObject Answer(JsonObject q)
    {
        if ((string?)q["kind"] == "hello") return new() { ["ok"] = true, ["added"] = 0 }; if ((string?)q["kind"] != "chat") return new() { ["ok"] = false };
        string source = (string?)q["source"] ?? "", id = (string?)q["id"] ?? ""; bool whole = q["whole"] is JsonValue w && w.TryGetValue<bool>(out var y) && y;
        if (source is not ("ChatGPT" or "Claude.ai" or "Gemini" or "AI Studio" or "DeepSeek" or "Perplexity" or "Grok" or "Copilot" or "Meta AI") || !Regex.IsMatch(id, @"^[\w.-]{8,200}$")) return new() { ["ok"] = false };
        var l = (q["messages"] as JsonArray ?? new()).OfType<JsonObject>().Take(5000).Select(m => ((string?)m["role"] == "user" ? "user" : "ai", (string?)m["text"] ?? "", Regex.Replace((string?)m["id"] ?? "", @"[^\w-]", ""))).ToList();
        int n = new Importer(new Brain()).FromBrowser(source, id, whole, l); if (n < 0) return new() { ["ok"] = false, ["retry"] = true };
        if (n > 0) File.WriteAllText(Stamp, source); return new() { ["ok"] = true, ["added"] = n };
    }
}

public partial class Importer
{
    // the page and the export write the same words with different marks, so only letters count
    private static string Head(string s) { s = Regex.Replace(s, @"^Conversation with Gemini\s*\n", ""); s = Regex.Replace(s, @"\s*\bAttached \d+ files?\..*\z", "", RegexOptions.Singleline); var b = new StringBuilder(80); foreach (var ch in s) if (char.IsLetter(ch)) { b.Append(char.ToLowerInvariant(ch)); if (b.Length == 80) break; } return b.Length > 0 ? b.ToString() : Regex.Replace(s, @"\s+", " ").Trim(); }
    private static string ExtKey(string source, string id, string role, string text) => "ext/" + AppPaths.Hash($"{source}/{id}/{role}/{Head(text)}", 24);

    /// <summary>Messages seen on an AI's web page. New ones are added, an answer that grew is replaced, known ones stay. -1 when another import is running.</summary>
    public int FromBrowser(string source, string id, bool whole, List<(string Role, string Text, string Id)> l)
    {
        int n = 0; Exception? err = null; if (!AppPaths.Locked("import", 20_000, () => { try { n = FromBrowserNow(source, id, whole, l); } catch (Exception e) { err = e; } })) return -1; if (err != null) throw err; return n;
    }
    private int FromBrowserNow(string source, string id, bool whole, List<(string Role, string Text, string Id)> l)
    {
        var chat = AppPaths.Hash(source + "/" + id, 10); using var c = _b.Open();
        var p = New(source, id, ""); var at = DateTime.Now; int i = 0;
        foreach (var m in l) { var k = whole ? $"ext/page/{source}/{id}" : source == "ChatGPT" && m.Id != "" ? $"gpt/{id}/{m.Id}" : ExtKey(source, id, m.Role, m.Text); Add(p, whole ? "note" : m.Role, at.AddMilliseconds(i++), m.Text, k, whole ? 60_000 : Max); }
        if (p.Msgs.Count == 0) return 0; if (p.Keys.Count > 0) _b.Vault.AddFound(p.Keys);
        // what is already here, personal texts included, to compare in memory only
        var have = new Dictionary<string, Msg>(); var heads = new Dictionary<string, Msg>(); foreach (var m in _b.For(Sections.All).Messages(chat)) { have[m.Key] = m; heads.TryAdd(m.Role + Head(m.Text), m); }
        var touched = new HashSet<string>(); int n = 0;
        var seen = p.Msgs.Select(m => have.ContainsKey(m.Key) || !heads.TryGetValue(m.Role + Head(m.Text), out var h) || h.Key.StartsWith("usb/") ? m.Key : h.Key).ToList();
        using (var t = c.BeginTransaction())
        {
            var keep = new List<Msg>(); var page = p.Msgs.ToList();
            // an older message that shows up later, by scrolling up, goes before the next one that is already here
            DateTime Place(Msg m) { int i = page.FindIndex(x => x.Key == m.Key); for (int k = i + 1; k < page.Count; k++) if ((have.GetValueOrDefault(page[k].Key) ?? heads.GetValueOrDefault(page[k].Role + Head(page[k].Text))) is { } next && next.Ts.Year > 1) return next.Ts.AddMilliseconds(i - k); return m.Ts; }
            foreach (var m in p.Msgs.GroupBy(m => m.Key).Select(g => g.MaxBy(m => m.Text.Length)!))
            {
                if (have.TryGetValue(m.Key, out var old))
                {
                    if (!whole && m.Text.Length <= old.Text.Length * 1.02 + 20 || m.Text == old.Text) continue;
                    foreach (var sql in new[] { "DELETE FROM sec WHERE m IN (SELECT id FROM msgs WHERE k=$k) AND by<>'user'", "DELETE FROM vecs WHERE m IN (SELECT id FROM msgs WHERE k=$k)", "DELETE FROM bits WHERE m IN (SELECT id FROM msgs WHERE k=$k)", "DELETE FROM sealed WHERE k=$k", "DELETE FROM msgs WHERE k=$k" }) { using var q = Brain.Cmd(c, sql, ("$k", m.Key)); q.Transaction = t; q.ExecuteNonQuery(); }
                    keep.Add(m with { Ts = old.Ts });
                }
                else if (!heads.TryGetValue(m.Role + Head(m.Text), out var twin) || twin.Key.StartsWith("usb/")) keep.Add(m with { Ts = Place(m) });
            }
            // once the messages are known one by one, an earlier copy of the whole page is not needed
            if (!whole) foreach (var sql in new[] { "DELETE FROM sec WHERE m IN (SELECT id FROM msgs WHERE k=$k)", "DELETE FROM vecs WHERE m IN (SELECT id FROM msgs WHERE k=$k)", "DELETE FROM bits WHERE m IN (SELECT id FROM msgs WHERE k=$k)", "DELETE FROM sealed WHERE k=$k", "DELETE FROM msgs WHERE k=$k" }) { using var q = Brain.Cmd(c, sql, ("$k", $"ext/page/{source}/{id}")); q.Transaction = t; if (q.ExecuteNonQuery() > 0) touched.Add(chat); }
            if (keep.Count > 0) { p.Msgs = keep; n = Save(c, t, p, touched, File.Exists(AppPaths.File("private-web.on"))); } t.Commit();
        }
        if (touched.Count > 0) { if (!whole) PhoneChats.Order(c, chat, seen, new(p.Msgs.Where(m => !have.ContainsKey(m.Key)).Select(m => m.Key))); PhoneChats.Settle(c, touched); Finish(c, touched); new ProjectSorter(_b).Run(c, touched); Sections.Update(_b, c); Words.Update(c); UsbInbox.Audit("Browser " + source, n); } return n;
    }
}

/// <summary>What a chat was about and how it ended, taken from its own words. Needs no AI.</summary>
public static class Brief
{
    public static string? Of(IReadOnlyList<Msg> l)
    {
        var ask = l.Where(m => m.Role == "user" && m.Text != Sections.Locked && m.Text.Length > 3).ToList(); var ai = l.LastOrDefault(m => m.Role == "ai" && m.Text != Sections.Locked && m.Text.Length > 20); if (ask.Count == 0 || ai == null) return null;
        var first = ask.FirstOrDefault(m => m.Text.Length > 25) ?? ask[0]; var sb = new StringBuilder("Task: " + Line(first.Text, 240)); if (ask.Count > 1 && ask[^1] != first) sb.Append("\nLast asked: " + Line(ask[^1].Text, 200)); return sb.Append("\nResult: " + Result(ai.Text)).ToString();
    }
    private static string Line(string s, int n) => Brain.First(Regex.Replace(s, @"\s+", " ").Trim(), n);
    // a sentence that says what came out is worth more than the opening words
    private static readonly Regex Done = new(@"\b(done|fixed|works?|working|ready|created|added|solved|finished|completed|passed|result|summary|in short|therefore|answer|ho gay[ai]|ban gay[ai]|theek|taiy?ar)\b|हो गय|बन गय|ठीक|तैयार|नतीजा|जवाब|मतलब", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static string Result(string s)
    {
        s = Regex.Replace(s, @"```.*?(```|\z)", " ", RegexOptions.Singleline); var l = Regex.Split(s, @"(?<=[.!?।])\s+|\n+").Select(x => Regex.Replace(x, @"^[\s#>*\-•\d.)]+|[*_`]+", "").Trim()).Where(x => x.Length > 15 && !x.EndsWith('?') && !x.EndsWith(':')).ToList();
        if (l.Count == 0) return Line(s, 260); int i = l.FindIndex(x => Done.IsMatch(x)); if (i < 0) i = 0; return Line(string.Join(" ", l.Skip(i).Take(2)), 300);
    }
}
