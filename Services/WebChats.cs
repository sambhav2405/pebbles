using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>Chats held on the websites of ChatGPT, Claude and Gemini. They are not on this PC, so they come from the file each service gives its users.</summary>
public partial class Importer
{
    public record Web(string Source, int Chats, int NewMessages, int NewKeys);
    private enum Kind { None, Chats, Gemini, GeminiHtml, WhatsAppMeta }

    private static Kind Look(ZipArchive z)
    {
        if (z.Entries.Any(e => IsChats(e.Name))) return Kind.Chats;
        if (z.Entries.Any(e => IsWhatsAppMetaName(e.Name))) return Kind.WhatsAppMeta;
        var g = z.Entries.Where(e => Regex.IsMatch(e.FullName, @"Gemini", RegexOptions.IgnoreCase) && Regex.IsMatch(e.Name, @"\.(json|html)$", RegexOptions.IgnoreCase)).ToList();
        return g.Any(IsGemini) ? Kind.Gemini : g.Any(IsGeminiPage) ? Kind.GeminiHtml : Kind.None; // pictures, videos and other files in it are never opened
    }
    private static bool IsChats(string name) => Regex.IsMatch(name, @"^conversations([-_]\d+)?\.json$", RegexOptions.IgnoreCase);
    private static bool IsWhatsAppMetaName(string name) => Regex.IsMatch(name, @"WhatsApp.*Meta\s*AI.*\.txt$", RegexOptions.IgnoreCase);
    private static bool IsGemini(ZipArchiveEntry e) => Regex.IsMatch(e.FullName, @"Gemini[^/]*/[^/]*Activity[^/]*\.json$", RegexOptions.IgnoreCase);

    private static bool IsGeminiPage(ZipArchiveEntry e) => Regex.IsMatch(e.FullName, @"Gemini[^/]*/[^/]*Activity[^/]*\.html$", RegexOptions.IgnoreCase);

    /// <summary>Reads one export file. Opening the same or a newer file again adds only what is new.</summary>
    public Web ReadWeb(string zip)
    {
        Web? r = null; Exception? err = null;
        if (!AppPaths.Locked("import", 60_000, () => { try { r = ReadWebNow(zip); } catch (Exception e) { err = e; } })) throw new InvalidOperationException("Pebbles is still reading other chats. Try again in a minute.");
        if (err != null) throw err; return r!;
    }

    private Web ReadWebNow(string path)
    {
        path = Path.GetFullPath(path); bool one = !path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        ZipArchive? z = null; if (!one) try { z = ZipFile.OpenRead(path); } catch (InvalidDataException) { throw new InvalidDataException("This is not a complete .zip file. Download it again."); }
        using (z)
        {
            var kind = one ? LookFile(path) : Look(z!); var entries = one ? new() : ChatParts(z!, kind); var parts = one ? new List<Func<Stream>> { () => File.OpenRead(path) } : entries.Select(e => (Func<Stream>)e.Open).ToList();
            if (kind == Kind.None) throw new InvalidDataException("No ChatGPT, Claude or Gemini chats were found in this file.");
            using var c = _b.Open(); var touched = new HashSet<string>(); int msgs = 0, keys = 0, chats = 0; var source = "";
            SqliteTransaction? t = null;
            void Keep(Parsed p)
            {
                if (p.Msgs.Count == 0) return; if (p.Keys.Count > 0) keys += _b.Vault.AddFound(p.Keys);
                t ??= c.BeginTransaction(); // many chats in one go: far fewer writes to the disk
                // the export is exact, so it replaces the copy taken from the ChatGPT app
                if (p.Source == "ChatGPT") { using var x = Brain.Cmd(c, "DELETE FROM msgs WHERE chat=$i AND k LIKE 'gpa/%'", ("$i", AppPaths.Hash("ChatGPT/" + p.Job.Session, 10))); x.Transaction = t; x.ExecuteNonQuery(); }
                msgs += Save(c, t, p, touched, File.Exists(AppPaths.File("private-web.on"))); var twin = AppPaths.Hash(p.Source + "/" + p.Job.Session, 10);
                // the same message may already be here from the browser extension
                foreach (var m in p.Msgs) { var k = ExtKey(p.Source, p.Job.Session, m.Role, m.Text); foreach (var sql in new[] { "DELETE FROM sec WHERE m IN (SELECT id FROM msgs WHERE k=$k)", "DELETE FROM sealed WHERE k=$k", "DELETE FROM msgs WHERE k=$k" }) { using var x = Brain.Cmd(c, sql, ("$k", k)); x.Transaction = t; x.ExecuteNonQuery(); } } touched.Add(twin);
                if (++chats % 200 == 0) { t.Commit(); t.Dispose(); t = null; } source = p.Source;
            }
            foreach (var open in parts)
            {
                using var s = open();
                if (kind == Kind.WhatsAppMeta) { foreach (var p in WhatsAppMeta(s)) Keep(p); continue; }
                if (kind != Kind.Chats) { foreach (var p in kind == Kind.Gemini ? Gemini(s, one) : GeminiPage(s, one)) { Keep(p); if (chats % 50 == 0) Progress?.Invoke(chats, 0); } continue; }
                foreach (var o in Items(s)) if (o.ValueKind == JsonValueKind.Object) { Keep(o.TryGetProperty("mapping", out _) ? ChatGpt(o) : ClaudeWeb(o)); if (chats % 50 == 0) Progress?.Invoke(chats, 0); }
            }
            t?.Commit(); t?.Dispose();
            if (chats == 0) throw new InvalidDataException("The file holds no chats that Pebbles can read.");
            PhoneChats.Settle(c, touched); Finish(c, touched); new ProjectSorter(_b).Run(c, touched); Sections.Update(_b, c); Words.Update(c); Remember(c, path); NoteExport(path, source, chats, one ? new FileInfo(path).Length : entries.Sum(e => e.CompressedLength));
            UsbInbox.Audit("Export " + source, msgs);
            return new(source, chats, msgs, keys);
        }
    }

    // one chat at a time, because a whole history can be larger than the memory
    private static IEnumerable<JsonElement> Items(Stream s)
    {
        var it = JsonSerializer.DeserializeAsyncEnumerable<JsonElement>(s).GetAsyncEnumerator();
        try { while (it.MoveNextAsync().AsTask().GetAwaiter().GetResult()) yield return it.Current; } finally { it.DisposeAsync().AsTask().GetAwaiter().GetResult(); }
    }
    private static Parsed New(string source, string id, string title) => new() { Job = new("web", "", id, 0, 0, 0), Source = source, Title = Scrubber.Clean(Brain.First(title, 120)) };
    private static DateTime Unix(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number && v.GetDouble() is > 1e9 and < 4e9 and var d ? DateTimeOffset.FromUnixTimeMilliseconds((long)(d * 1000)).LocalDateTime : default;

    private static IEnumerable<Parsed> WhatsAppMeta(Stream s)
    {
        using var r = new StreamReader(s);
        var lineRx = new Regex(@"^\[?(\d{1,2}/\d{1,2}/\d{2,4},?\s+\d{1,2}:\d{2}(?:\s*[APMapm]{2})?)\]?\s*[-–]\s*([^:]+):\s*(.*)$");
        var byDay = new Dictionary<DateTime, List<(DateTime At, string Role, string Text)>>();
        DateTime curAt = DateTime.Now; string curRole = ""; var curText = new System.Text.StringBuilder();
        void Flush()
        {
            var txt = curText.ToString().Trim();
            curText.Clear();
            if (curRole == "" || txt == "" || txt.Contains("<Media omitted>", StringComparison.OrdinalIgnoreCase) || txt.Contains("end-to-end encrypted", StringComparison.OrdinalIgnoreCase)) return;
            var d = curAt.Date;
            if (!byDay.TryGetValue(d, out var list)) byDay[d] = list = new();
            list.Add((curAt, curRole, txt));
        }
        string? ln;
        while ((ln = r.ReadLine()) != null)
        {
            var m = lineRx.Match(ln);
            if (m.Success)
            {
                Flush();
                DateTime.TryParse(m.Groups[1].Value, CultureInfo.CurrentCulture, DateTimeStyles.None, out curAt);
                if (curAt == default) curAt = DateTime.Now;
                var sender = m.Groups[2].Value.Trim();
                curRole = sender.Equals("Meta AI", StringComparison.OrdinalIgnoreCase) ? "ai" : "user";
                curText.Append(m.Groups[3].Value);
            }
            else if (curRole != "") curText.Append('\n').Append(ln);
        }
        Flush();
        foreach (var (day, list) in byDay.OrderBy(x => x.Key))
        {
            if (!list.Any(x => x.Role == "user") || !list.Any(x => x.Role == "ai")) continue;
            var p = New("Meta AI", "wa-" + day.ToString("yyyy-MM-dd"), "WhatsApp Meta AI (" + day.ToString("d MMM") + ")");
            int k = 0;
            foreach (var x in list) Add(p, x.Role, x.At, x.Text, $"wa/{day:yyyyMMdd}/{k++}");
            yield return p;
        }
    }

    private static Parsed ChatGpt(JsonElement o)
    {
        var id = S(o, "conversation_id"); if (id == "") id = S(o, "id"); var start = Unix(o, "create_time"); if (id == "") id = AppPaths.Hash(S(o, "title") + start.Ticks, 20);
        var p = New("ChatGPT", id, S(o, "title")); if (!o.TryGetProperty("mapping", out var map) || map.ValueKind != JsonValueKind.Object) return p;
        // follow the branch the user last saw; edited versions beside it are left out
        var way = new List<JsonElement>(); var seen = new HashSet<string>(); var at = S(o, "current_node");
        while (at != "" && seen.Add(at) && map.TryGetProperty(at, out var n)) { way.Add(n); at = S(n, "parent"); }
        way.Reverse(); if (way.Count == 0) way = map.EnumerateObject().Select(x => x.Value).ToList(); var last = start;
        foreach (var n in way)
        {
            if (!n.TryGetProperty("message", out var m) || m.ValueKind != JsonValueKind.Object || !m.TryGetProperty("author", out var a) || !m.TryGetProperty("content", out var x)) continue;
            var role = S(a, "role"); if (role is not ("user" or "assistant") || S(x, "content_type") is not ("text" or "multimodal_text") || (S(m, "recipient") is { Length: > 0 } to && to != "all")) continue;
            if (m.TryGetProperty("metadata", out var md) && md.ValueKind == JsonValueKind.Object && B(md, "is_visually_hidden_from_conversation")) continue;
            if (!x.TryGetProperty("parts", out var parts) || parts.ValueKind != JsonValueKind.Array) continue;
            var text = string.Join("\n", parts.EnumerateArray().Select(q => q.ValueKind == JsonValueKind.String ? q.GetString() : S(q, "text")).Where(q => !string.IsNullOrEmpty(q)));
            var ts = Unix(m, "create_time"); if (ts == default) ts = last; last = ts; Add(p, role == "user" ? "user" : "ai", ts, text, "gpt/" + id + "/" + S(m, "id"));
        }
        return p;
    }

    private static Parsed ClaudeWeb(JsonElement o)
    {
        var id = S(o, "uuid"); var p = New("Claude.ai", id, S(o, "name")); if (id == "" || !o.TryGetProperty("chat_messages", out var l) || l.ValueKind != JsonValueKind.Array) return p; int k = 0;
        foreach (var m in l.EnumerateArray())
        {
            var text = m.TryGetProperty("content", out var x) ? Text(x) : ""; if (text == "") text = S(m, "text"); var mid = S(m, "uuid");
            Add(p, S(m, "sender") == "human" ? "user" : "ai", Time(S(m, "created_at")), text, $"cw/{id}/{(mid != "" ? mid : k.ToString())}"); k++;
        }
        return p;
    }

    /// <summary>Google lists single questions with their answers, without saying which chat they belong to. They are kept as one chat per day.</summary>
    private static IEnumerable<Parsed> Gemini(Stream s, bool only)
    {
        var l = new List<(DateTime At, string Ask, string Answer)>();
        foreach (var o in Items(s))
        {
            if (only && S(o, "header") != "Gemini Apps") continue; var ask = S(o, "title"); if (ask == "") continue; var answer = "";
            if (o.TryGetProperty("safeHtmlItem", out var h) && h.ValueKind == JsonValueKind.Array) answer = string.Join("\n", h.EnumerateArray().Select(x => Plain(S(x, "html"))));
            ask = Regex.Replace(ask, @"^(Prompted|Asked|Said)\s+", ""); if (answer == "" && Regex.IsMatch(ask, "^(Used|Visited|Viewed|Created) ")) continue;
            l.Add((Time(S(o, "time")), ask, answer));
        }
        foreach (var day in l.Where(x => x.At != default).GroupBy(x => x.At.Date))
        {
            var p = New("Gemini", day.Key.ToString("yyyy-MM-dd"), "");
            foreach (var x in day.OrderBy(x => x.At)) { var k = "gm/" + AppPaths.Hash(x.At.ToUniversalTime().Ticks + x.Ask, 20); Add(p, "user", x.At, x.Ask, k + "/u"); Add(p, "ai", x.At.AddMilliseconds(1), x.Answer, k + "/a"); }
            yield return p;
        }
    }
    /// <summary>The same list as a web page, Takeout's normal choice. It names the chat each question belongs to, except for deleted chats.</summary>
    private static IEnumerable<Parsed> GeminiPage(Stream s, bool only)
    {
        var chats = new Dictionary<string, List<(DateTime At, string Ask, string Answer)>>();
        foreach (var t in Cards(s))
        {
            if (only && !Regex.IsMatch(t, @"mdl-typography--title"">\s*Gemini Apps\s*<")) continue; var m = PageCard.Match(t); if (!m.Success || PageTime(m.Groups[2].Value) is not { } at) continue; var ask = Plain(m.Groups[1].Value); var answer = Plain(m.Groups[3].Value);
            if (Regex.IsMatch(ask, "^(Cleared|Added|Created|Used|Gave|Selected|Answered|Visited|Viewed|Deleted|Turned) ")) continue; ask = Regex.Replace(ask, @"^(Prompted|Asked|Said)\s+", ""); if (ask == "") continue;
            var id = Regex.Match(t, @"gemini\.google\.com/app/([0-9a-f]{8,40})") is { Success: true } g ? g.Groups[1].Value : at.ToString("yyyy-MM-dd");
            if (!chats.TryGetValue(id, out var l)) chats[id] = l = new(); l.Add((at, ask, answer));
        }
        foreach (var (id, l) in chats)
        {
            var p = New("Gemini", id, "");
            foreach (var x in l.OrderBy(x => x.At)) { var k = "gh/" + AppPaths.Hash(x.At.ToString("s") + x.Ask, 20); Add(p, "user", x.At, x.Ask, k + "/u"); Add(p, "ai", x.At.AddMilliseconds(1), x.Answer, k + "/a"); }
            yield return p;
        }
    }
    private static readonly Regex PageCard = new(@"mdl-typography--body-1"">(.*?)<br\s*/?>\s*([^<>]{0,50}\d{1,2}[:.]\d\d[:.]\d\d[^<>]{0,20})<br\s*/?>(.*?)</div>\s*<div class=""content-cell[^""]*text-right", RegexOptions.Singleline | RegexOptions.Compiled);
    private static DateTime? PageTime(string s)
    {
        s = Regex.Replace(WebUtility.HtmlDecode(s), @"[\s\u202f\u00a0]+", " ").Trim(); s = Regex.Replace(s, @" (?!AM$|PM$)([A-Z]{2,5}|GMT[+-][\d:]+|UTC[+-][\d:]+)$", "");
        foreach (var c in new[] { CultureInfo.InvariantCulture, CultureInfo.GetCultureInfo("en-GB"), CultureInfo.CurrentCulture }) if (DateTime.TryParse(s, c, DateTimeStyles.None, out var d) && d.Year is > 2000 and < 2100) return d;
        return null;
    }
    // one card at a time, because the page can be hundreds of megabytes
    private static IEnumerable<string> Cards(Stream s)
    {
        const string cut = "<div class=\"outer-cell"; using var r = new StreamReader(s); var b = new char[1 << 16]; var rest = ""; int n;
        while ((n = r.Read(b, 0, b.Length)) > 0)
        {
            int at = 0, look = Math.Max(1, rest.Length - cut.Length); rest = string.Concat(rest, b.AsSpan(0, n));
            for (int i; look < rest.Length && (i = rest.IndexOf(cut, look, StringComparison.Ordinal)) >= 0;) { yield return rest[at..i]; at = i; look = i + 1; }
            rest = rest[at..];
        }
        yield return rest;
    }
    private static string Plain(string html) => WebUtility.HtmlDecode(Regex.Replace(Regex.Replace(html, @"<(br|/p|/li|/h\d|/tr|/div|/pre)\b[^>]*>", "\n", RegexOptions.IgnoreCase), "<[^>]+>", "")).Trim();

    // ---- picking up a finished download ----
    private static void Remember(SqliteConnection c, string path) { var i = new FileInfo(path); Brain.Exec(c, "INSERT OR REPLACE INTO files VALUES($p,$s,$m,$s)", ("$p", path), ("$s", i.Length), ("$m", i.LastWriteTimeUtc.Ticks)); }
    private static string Downloads()
    {
        if (OperatingSystem.IsWindows() && !AppPaths.IsTest) try { using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\User Shell Folders"); if (k?.GetValue("{374DE290-123F-4565-9164-39C4925E467B}") is string s && Directory.Exists(s)) return s; } catch (Exception e) when (e is IOException or System.Security.SecurityException) { }
        return Path.Combine(AppPaths.Home, "Downloads");
    }
    /// <summary>After the user asked a service for their data: reads the export once it is in Downloads. Other files there are only checked by their list of names.</summary>
    public List<Web> FromDownloads(bool all = false)
    {
        var done = new List<Web>(); var set = _b.Settings(); var dir = Downloads(); if (!Directory.Exists(dir)) return done; var since = all ? DateTime.MinValue : set.WebSince ?? default; if (!all && since < DateTime.Now.AddDays(-30)) return done; var read = all ? ExportFiles().Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase) : new();
        foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*.zip").Where(f => f.LastWriteTime > since || f.CreationTime > since).OrderBy(f => f.LastWriteTime).ToList())
        {
            if (read.Contains(f.FullName)) continue; if (!all) using (var c = _b.Open()) { using var q = Brain.Cmd(c, "SELECT size||'/'||mtime FROM files WHERE path=$p", ("$p", f.FullName)); if (q.ExecuteScalar() as string == $"{f.Length}/{f.LastWriteTimeUtc.Ticks}") continue; }
            Kind kind; try { using var z = ZipFile.OpenRead(f.FullName); kind = Look(z); } catch (Exception e) when (e is InvalidDataException or IOException or UnauthorizedAccessException) { continue; } // still downloading, or not for us
            if (kind == Kind.None) { using var c = _b.Open(); Remember(c, f.FullName); continue; }
            try { done.Add(ReadWeb(f.FullName)); } catch (InvalidDataException) when (all) { }
        }
        return done;
    }
}
