using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>Reads Claude Code, Codex, Antigravity, ChatGPT app and notes files. Never writes to them. Only new bytes are read on later runs.</summary>
public partial class Importer
{
    public record Result(int Files, int NewMessages, int NewKeys, List<string> Problems);
    private record Job(string Kind, string Path, string Session, long Size, long Mtime, long Pos);
    private class Parsed
    {
        public Job Job = null!; public string Source = "", Title = "", Cwd = "", Error = ""; public bool Skip; public long Pos;
        public List<Msg> Msgs = new(); public List<VaultSecret> Keys = new(); public HashSet<string> Repos = new(StringComparer.OrdinalIgnoreCase); public List<(string K, Step S)> Steps = new();
        public HashSet<string> Scripts = new(StringComparer.OrdinalIgnoreCase); public HashSet<string> Files = new(StringComparer.OrdinalIgnoreCase); public HashSet<string> Media = new(StringComparer.OrdinalIgnoreCase);
    }
    private const int Max = 6000;
    private readonly Brain _b;
    public Action<int, int>? Progress;
    public Importer(Brain b) => _b = b;

    public Result? Run()
    {
        Result? r = null; Exception? err = null;
        AppPaths.Locked("import", 0, () => { try { r = Work(); } catch (Exception e) { err = e; } });
        if (err != null) throw err;
        return r;
    }

    private static IEnumerable<string> Find(string dir, string pattern, bool deep = true)
    {
        dir = Path.Combine(AppPaths.Home, AppPaths.P(dir));
        return Directory.Exists(dir) ? Directory.EnumerateFiles(dir, pattern, new EnumerationOptions { RecurseSubdirectories = deep, IgnoreInaccessible = true }) : Array.Empty<string>();
    }

    private List<Job> Jobs(Dictionary<string, (long, long, long)> seen)
    {
        var l = new List<(string Kind, string Path, string Session)>(); var added = ChatPlaces.All(_b); // folders the person added; a full path stays as it is in Find
        string[] Dirs(string kind, params string[] usual) => usual.Concat(added.Where(p => p.Kind == kind).Select(p => p.Dir)).ToArray();
        var claude = Dirs("claude", @".claude\projects"); var antigravity = Dirs("antigravity", @".gemini\antigravity", @".gemini\antigravity-ide");
        foreach (var f in claude.SelectMany(d => Find(d, "*.jsonl")))
            if (!f.Contains(AppPaths.P(@"\subagents\"))) l.Add(("claude", f, Path.GetFileNameWithoutExtension(f)));
        foreach (var d in Dirs("codex", @".codex\sessions", @".codex\archived_sessions"))
            foreach (var f in Find(d, "*.jsonl")) { var n = Path.GetFileNameWithoutExtension(f); l.Add(("codex", f, n.Length > 36 ? n[^36..] : n)); }
        var logs = new HashSet<string>(); var docs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var root in antigravity)
        {
            bool extra = added.Any(p => p.Dir == root); var brain = Path.Combine(AppPaths.Home, AppPaths.P(root), "brain"); if (!Directory.Exists(brain)) continue;
            foreach (var dir in Directory.EnumerateDirectories(brain))
            {
                var id = Path.GetFileName(dir); if (id.StartsWith('.')) continue; var log = Path.Combine(dir, ".system_generated", "logs");
                var f = new[] { "transcript_full.jsonl", "transcript.jsonl" }.Select(n => Path.Combine(log, n)).FirstOrDefault(File.Exists);
                if (f != null && (logs.Add(id) || extra)) l.Add(("antigravity", f, id));
                foreach (var doc in Directory.EnumerateFiles(dir, "*.md", SearchOption.TopDirectoryOnly))
                {
                    var name = Path.GetFileName(doc); if (name.StartsWith('.')) continue;
                    if (docs.Add(id + "/" + name) || extra) l.Add(("agdoc", doc, id));
                }
            }
        }
        foreach (var root in antigravity.Select(r => Path.Combine(r, "conversations")))
            foreach (var f in Find(root, "*.db", false)) if (!logs.Contains(Path.GetFileNameWithoutExtension(f))) l.Add(("agdb", f, Path.GetFileNameWithoutExtension(f)));
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in claude.SelectMany(d => Find(d, "*.md")).Where(f => f.Contains(AppPaths.P(@"\memory\")) && !f.EndsWith("MEMORY.md")).OrderByDescending(File.GetLastWriteTimeUtc))
            if (names.Add(Path.GetFileName(f))) l.Add(("note", f, Path.GetFileName(f)));
        var own = AppPaths.File("notes");
        if (Directory.Exists(own)) foreach (var f in Directory.EnumerateFiles(own, "*.md")) l.Add(("note", f, Path.GetFileName(f)));

        var jobs = new List<Job>();
        // Antigravity locked its oldest chat files, but it keeps the text of all chats in the file it searches with
        foreach (var root in antigravity)
        {
            var db = Path.Combine(AppPaths.Home, AppPaths.P(root), "conversation_summaries.db"); if (!File.Exists(db)) continue; var open = l.Where(x => x.Kind is "antigravity" or "agdb").Select(x => x.Session).ToHashSet();
            try
            {
                using var c = Read(db); using var q = Brain.Cmd(c, "SELECT conversation_id,step_count,last_modified_time FROM conversation_summaries WHERE COALESCE(agent_name,'')='' AND step_count>0"); using var r = q.ExecuteReader();
                while (r.Read()) { var id = r.GetString(0); var path = db + "#" + id; long size = r.GetInt64(1), at = Time(r.GetValue(2).ToString() ?? "").Ticks; if (open.Contains(id) || !Guid.TryParse(id, out _) || at == 0 || seen.TryGetValue(path, out var o) && o.Item1 == size && o.Item2 == at) continue; jobs.Add(new("agidx", path, id, size, at, 0)); }
            }
            catch (Exception e) when (e is SqliteException or InvalidCastException) { Log.Write(e); } // another version of Antigravity
        }
        foreach (var (kind, path, session) in l.DistinctBy(x => x.Path, StringComparer.OrdinalIgnoreCase))
        {
            var i = new FileInfo(path); if (!i.Exists) continue; long m = i.LastWriteTimeUtc.Ticks, pos = 0;
            if (seen.TryGetValue(path, out var s)) { if (s.Item1 == i.Length && s.Item2 == m) continue; if (i.Length >= s.Item1) pos = s.Item3; }
            jobs.Add(new(kind, path, session, i.Length, m, pos));
        }
        // originals before their forks, plans after their chat
        return jobs.OrderBy(j => j.Kind == "agdoc" ? 1 : 0).ThenBy(j => File.GetCreationTimeUtc(j.Path)).ToList();
    }

    private Result Work()
    {
        using var c = _b.Open();
        // older versions did not note which code folders a chat worked in, so the chat files are read once more; no message is stored twice
        if (Brain.One(c, "SELECT v FROM marks WHERE k='repos'") == null) Brain.Exec(c, "DELETE FROM files WHERE path LIKE '%.jsonl'; INSERT OR REPLACE INTO marks VALUES('repos',1)");
        // what the AI did was not kept before 2.18; the newest chats are read once more for it
        if (Brain.One(c, "SELECT v FROM marks WHERE k='steps'") == null) { using var q0 = Brain.Cmd(c, "DELETE FROM files WHERE path LIKE '%.jsonl' AND mtime>$m; INSERT OR REPLACE INTO marks VALUES('steps',1)", ("$m", DateTime.UtcNow.AddDays(-14).Ticks)); q0.ExecuteNonQuery(); }
        // v236 indexes Claude subagent reports, excludes zero-user automated subagent logs, preserves .mp4/.mp3 media refs, and restores over-classified AI personal turns in technical sessions
        if (Brain.One(c, "SELECT v FROM marks WHERE k='v236'") == null)
        {
            Brain.Exec(c, "DELETE FROM files WHERE path LIKE '%.jsonl'; DELETE FROM msgs WHERE k LIKE 'files/%'; INSERT OR REPLACE INTO marks VALUES('v236',1)");
            Sections.UnsealFalsePositives(c);
        }
        // v237 reads Antigravity chats again that were dropped because their first message had no text
        if (Brain.One(c, "SELECT v FROM marks WHERE k='v237'") == null) Brain.Exec(c, "DELETE FROM files WHERE path LIKE '%antigravity%transcript%.jsonl' AND NOT EXISTS(SELECT 1 FROM chats WHERE session<>'' AND instr(files.path,session)>0); INSERT OR REPLACE INTO marks VALUES('v237',1)");
        // v242 indexes all top-level brain markdown artifacts, restores purged chunks, and extracts recent 30-day read/search steps
        if (Brain.One(c, "SELECT v FROM marks WHERE k='v242'") == null)
        {
            using var q242 = Brain.Cmd(c, "DELETE FROM files WHERE path LIKE '%brain%.md' OR (path LIKE '%.jsonl' AND mtime>$m); INSERT OR REPLACE INTO marks VALUES('v242',1)", ("$m", DateTime.UtcNow.AddDays(-30).Ticks));
            q242.ExecuteNonQuery();
        }
        // If an Antigravity chat now exists (e.g. from conversation_summaries.db) without its brain markdown artifact rows, re-queue its *.md artifacts
        Brain.Exec(c, "DELETE FROM files WHERE path LIKE '%brain%.md' AND EXISTS(SELECT 1 FROM chats c WHERE c.source='Antigravity' AND c.session<>'' AND instr(files.path,c.session)>0 AND NOT EXISTS(SELECT 1 FROM msgs m WHERE m.chat=c.id AND m.k LIKE c.session||'/%.md'))");
        var seen = new Dictionary<string, (long, long, long)>(StringComparer.OrdinalIgnoreCase);
        using (var q = Brain.Cmd(c, "SELECT path,size,mtime,pos FROM files")) using (var r = q.ExecuteReader()) while (r.Read()) seen[r.GetString(0)] = (r.GetInt64(1), r.GetInt64(2), r.GetInt64(3));
        var jobs = Jobs(seen); int done = 0, msgs = 0, keys = 0; var problems = new List<string>(); var touched = new HashSet<string>();
        var ignore = _b.Settings().IgnoreTitles;
        foreach (var p in jobs.AsParallel().AsOrdered().WithDegreeOfParallelism(Math.Clamp(Environment.ProcessorCount / 2, 1, 4)).WithMergeOptions(ParallelMergeOptions.NotBuffered).Select(Parse))
        {
            Progress?.Invoke(++done, jobs.Count);
            if (p.Error != "") { problems.Add($"{Path.GetFileName(p.Job.Path)}: {p.Error}"); continue; }
            // keys first: if the vault cannot be written, this file stays unread and is tried again
            if (p.Keys.Count > 0) keys += _b.Vault.AddFound(p.Keys);
            using var t = c.BeginTransaction();
            if (!p.Skip && !ignore.Any(x => p.Title.StartsWith(x, StringComparison.OrdinalIgnoreCase))) { int n = Save(c, t, p, touched); msgs += n; }
            using var f = Brain.Cmd(c, "INSERT OR REPLACE INTO files VALUES($p,$s,$m,$o)", ("$p", p.Job.Path), ("$s", p.Job.Size), ("$m", p.Job.Mtime), ("$o", p.Pos)); f.Transaction = t; f.ExecuteNonQuery();
            t.Commit();
        }
        msgs += GptApp(c, seen, touched, ref keys);
        msgs += LunaDb(c, seen, touched);
        if (touched.Count > 0) { Finish(c, touched); new ProjectSorter(_b).Run(c, touched); }
        // Purge any orphaned 0-user automated subagent runs left over from earlier imports
        Brain.Exec(c, "DELETE FROM msgs WHERE chat IN (SELECT id FROM chats c WHERE member='' AND source IN ('Antigravity','Claude','Codex') AND NOT EXISTS(SELECT 1 FROM msgs m WHERE m.chat=c.id AND m.role='user')); DELETE FROM chats WHERE member='' AND source IN ('Antigravity','Claude','Codex') AND NOT EXISTS(SELECT 1 FROM msgs m WHERE m.chat=chats.id AND m.role='user')");
        if (Brain.One(c, "SELECT 1 FROM marks WHERE k='places'") == null) { new ProjectSorter(_b).Run(c); Brain.Exec(c, "INSERT OR REPLACE INTO marks VALUES('places',1)"); } // chats from before there were topics
        Sections.Update(_b, c); Words.Update(c);
        return new(jobs.Count, msgs, keys, problems);
    }

    private static int Save(SqliteConnection c, SqliteTransaction t, Parsed p, HashSet<string> touched, bool protect = false)
    {
        var id = AppPaths.Hash(p.Source + "/" + p.Job.Session, 10); int n = 0;
        int X(string sql, params (string, object?)[] a) { using var q = Brain.Cmd(c, sql, a); q.Transaction = t; return q.ExecuteNonQuery(); }
        if (p.Job.Kind == "note") X("DELETE FROM msgs WHERE chat=$i", ("$i", id));
        if (p.Job.Kind == "agdoc" && p.Msgs.Count > 0) X("DELETE FROM msgs WHERE k=$k OR k LIKE $k||'#c%'", ("$k", p.Msgs[0].Key));
        foreach (var m0 in p.Msgs)
        {
            var m = m0;
            // the list of files grows with the chat; what was already on it stays
            if (!protect && m.Key.StartsWith("files/"))
            {
                using var had = Brain.Cmd(c, "SELECT text FROM msgs WHERE k=$k AND text<>$l", ("$k", m.Key), ("$l", Sections.Locked)); had.Transaction = t;
                if (had.ExecuteScalar() is string old) { var sum = MergeLists(old, m.Text); if (sum == old) continue; m = m with { Text = sum }; X("DELETE FROM msgs WHERE k=$k", ("$k", m.Key)); }
            }
            if (X("INSERT OR IGNORE INTO msgs(chat,role,ts,text,k) VALUES($i,$r,$t,$x,$k)", ("$i", id), ("$r", m.Role), ("$t", Brain.D(m.Ts)), ("$x", protect ? Sections.Locked : m.Text), ("$k", m.Key)) == 0) continue;
            n++;
            if (!protect) continue;
            X("INSERT OR REPLACE INTO sec SELECT id,chat,'personal','user' FROM msgs WHERE k=$k", ("$k",m.Key));
            X("INSERT OR REPLACE INTO sealed VALUES($k,$i,$b)", ("$k",m.Key), ("$i",id), ("$b",Sections.Shut(m.Text)));
        }
        foreach (var r in p.Repos) X("INSERT OR IGNORE INTO repos VALUES($i,$r)", ("$i", id), ("$r", r));
        Steps.Save(c, t, id, p.Steps);
        if (n > 0 || p.Title != "")
        {
            X("INSERT OR IGNORE INTO chats(id,source,session,title,project,cwd,started,updated) VALUES($i,$s,$e,'','Unsorted','','','')", ("$i", id), ("$s", p.Source), ("$e", p.Job.Session));
            if (protect)
            {
                if (p.Title != "") X("INSERT OR REPLACE INTO sealed VALUES('title/'||$i,$i,$b)", ("$i",id), ("$b",Sections.Shut(p.Title)));
                X("UPDATE chats SET title=$t WHERE id=$i AND title IN ('',$l)", ("$i",id), ("$t",Sections.LockedTitle), ("$l",Sections.LockedTitle));
            }
            else if (p.Title != "") X("UPDATE chats SET title=$t WHERE id=$i", ("$i", id), ("$t", p.Title));
            if (p.Cwd != "") X("UPDATE chats SET cwd=$c WHERE id=$i AND cwd=''", ("$i", id), ("$c", p.Cwd));
            touched.Add(id);
        }
        return n;
    }

    private static string MergeLists(string old, string now)
    {
        var o = new List<(string Head, List<string> Items, string Sep)>();
        foreach (var line in (old + "\n" + now).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int at = line.IndexOf(": "); if (at < 0) continue; var head = line[..at]; var sep = head.StartsWith("Artifact") ? " | " : ", "; var items = line[(at + 2)..].Split(sep, StringSplitOptions.RemoveEmptyEntries);
            int i = o.FindIndex(x => x.Head == head); if (i < 0) { o.Add((head, new(), sep)); i = o.Count - 1; } foreach (var x in items) if (o[i].Items.Count < 400 && !o[i].Items.Contains(x, StringComparer.OrdinalIgnoreCase)) o[i].Items.Add(x);
        }
        return string.Join("\n", o.Select(x => $"{x.Head}: {string.Join(x.Sep, x.Items)}"));
    }

    /// <summary>Dates, titles and summaries come from the messages, not from file dates. Chats without a single user message are automatic runs and are dropped.</summary>
    private static void Finish(SqliteConnection c, HashSet<string> touched)
    {
        using var t = c.BeginTransaction();
        foreach (var id in touched)
        {
            var rows = new List<(string Role, string Ts, string Text)>();
            using (var q = Brain.Cmd(c, "SELECT role,ts,substr(text,1,400) FROM msgs WHERE chat=$i ORDER BY ts,id", ("$i", id))) { q.Transaction = t; using var r = q.ExecuteReader(); while (r.Read()) rows.Add((r.GetString(0), r.GetString(1), r.GetString(2))); }
            var first = rows.FirstOrDefault(r => r.Role is "user" or "note").Text;
            using var u = first == null
                ? Brain.Cmd(c, "DELETE FROM msgs WHERE chat=$i; DELETE FROM chats WHERE id=$i", ("$i", id))
                : Brain.Cmd(c, "UPDATE chats SET n=$n, started=$a, updated=$z, summary=$s, title=CASE WHEN title='' THEN $t ELSE title END WHERE id=$i",
                    ("$i", id), ("$n", rows.Count), ("$a", rows.Where(r => !r.Ts.StartsWith("0001")).Select(r => r.Ts).DefaultIfEmpty("").First()), ("$z", rows[^1].Ts), ("$s", Brain.First(first, 220)), ("$t", TitleFrom(rows.Where(r => r.Role is "user" or "note").Select(r => r.Text))));
            u.Transaction = t; u.ExecuteNonQuery();
        }
        t.Commit();
    }

    private static string TitleFrom(IEnumerable<string> user)
    {
        string best = "";
        foreach (var s in user.Take(4))
        {
            var x = Regex.Replace(s, @"@?\[[^\]]*\]|['""]?[A-Za-z]:[\\/][^\s'""]*(?:\s[^\s'""\\/]+\.\w{2,4})?['""]?|https?://\S+|[`#*>]", " ");
            x = Brain.First(x, 80); if (best == "") best = x; if (x.Length >= 12) return x;
        }
        return best == "" ? "Untitled chat" : best;
    }

    private int LunaDb(SqliteConnection c, Dictionary<string, (long, long, long)> seen, HashSet<string> touched)
    {
        var db = Environment.GetEnvironmentVariable("ITACHI_DB") is { Length: > 0 } env ? env : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Itachi", "itachi.db");
        if (AppPaths.IsTest && Environment.GetEnvironmentVariable("ITACHI_DB") == null) return 0;
        var fi = new FileInfo(db); if (!fi.Exists) return 0;
        long m = fi.LastWriteTimeUtc.Ticks;
        if (seen.TryGetValue(db, out var s) && s.Item1 == fi.Length && s.Item2 == m) return 0;
        int added = 0;
        try
        {
            using var src = Read(db);
            using var q = Brain.Cmd(src, "SELECT id,at,who,text FROM turns WHERE COALESCE(session,'')<>'screen' ORDER BY id");
            using var r = q.ExecuteReader();
            var byDay = new Dictionary<string, Parsed>();
            while (r.Read())
            {
                long id = r.GetInt64(0); var at = Time(r.GetValue(1).ToString() ?? ""); var who = r.GetString(2); var text = r.GetString(3);
                if (string.IsNullOrWhiteSpace(text)) continue;
                var day = at.ToString("yyyy-MM-dd");
                if (!byDay.TryGetValue(day, out var p))
                {
                    p = new Parsed { Job = new("luna", db, "luna-" + day, fi.Length, m, 0), Source = "Luna", Title = $"Luna · {at:d MMM yyyy}" };
                    byDay[day] = p;
                }
                Add(p, who == "owner" ? "user" : "ai", at, text, $"luna:{id}");
            }
            using var t = c.BeginTransaction();
            foreach (var p in byDay.Values) if (p.Msgs.Count > 0) added += Save(c, t, p, touched);
            using var f = Brain.Cmd(c, "INSERT OR REPLACE INTO files VALUES($p,$s,$m,$o)", ("$p", db), ("$s", fi.Length), ("$m", m), ("$o", fi.Length)); f.Transaction = t; f.ExecuteNonQuery();
            t.Commit();
        }
        catch (Exception e) when (e is SqliteException or IOException) { Log.Write(e); }
        return added;
    }

    // ---- reading ----

    private Parsed Parse(Job j)
    {
        var p = new Parsed { Job = j, Pos = j.Size };
        try
        {
            switch (j.Kind)
            {
                case "claude": p.Source = "Claude"; p.Pos = Lines(j, l => Claude(l, p)); AppendArtifactDigest(p); break;
                case "codex": p.Source = "Codex"; p.Pos = Lines(j, l => Codex(l, p)); AppendArtifactDigest(p); break;
                case "antigravity": p.Source = "Antigravity"; AntigravityLog(j, p); CollectBrainMedia(j.Path, p); AppendArtifactDigest(p); break;
                case "agdb": p.Source = "Antigravity"; AntigravityDb(j, p); break;
                case "agidx": p.Source = "Antigravity"; AntigravitySearch(j, p); break;
                case "agdoc":
                    p.Source = "Antigravity";
                    var md = Path.GetFileNameWithoutExtension(j.Path).Replace('_', ' ') + "\n\n" + File.ReadAllText(j.Path);
                    RecordTouched(p, md);
                    Add(p, "ai", File.GetLastWriteTime(j.Path), md, j.Session + "/" + Path.GetFileName(j.Path)); p.Skip = p.Msgs.Count == 0; break;
                case "note": Note(j, p); break;
            }
        }
        catch (Exception e) { p.Error = e.Message; }
        return p;
    }

    private static readonly byte[][] Wanted = { "\"text\""u8.ToArray(), "\"user\""u8.ToArray(), "itle\""u8.ToArray(), "\"session_meta\""u8.ToArray(), "\"USER_INPUT\""u8.ToArray(), "\"PLANNER_RESPONSE\""u8.ToArray(), "\"Cwd\""u8.ToArray(), "\"file_path\""u8.ToArray(), "\"tool_use\""u8.ToArray(), "\"thinking\""u8.ToArray(), "*** Begin Patch"u8.ToArray(), "\"turn_context\""u8.ToArray(), "\"attachment\""u8.ToArray(), "\"custom_tool_call\""u8.ToArray(), "\"function_call\""u8.ToArray() };

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> Roots = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The Git project a file or folder belongs to, or empty.</summary>
    public static string Repo(string path, bool file = false)
    {
        try
        {
            if (path.Length < 4 || !Path.IsPathFullyQualified(path) || path.StartsWith(@"\\")) return ""; var d = Path.GetFullPath(path); if (file) d = Path.GetDirectoryName(d) ?? "";
            return Roots.GetOrAdd(d, x => { for (var i = new DirectoryInfo(x); i != null; i = i.Parent) { if (i.FullName.TrimEnd('\\', '/').Equals(AppPaths.Home.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return ""; if (Directory.Exists(Path.Combine(i.FullName, ".git")) || File.Exists(Path.Combine(i.FullName, ".git"))) return i.FullName; } return ""; });
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { return ""; }
    }
    private static void Worked(Parsed p, string path, bool file = false) { if (path != "" && Repo(path, file) is { Length: > 0 } r) p.Repos.Add(r); }

    /// <summary>Streams whole lines as bytes. An unfinished last line is left for the next run.</summary>
    private static long Lines(Job j, Action<JsonElement> each)
    {
        using var f = new FileStream(j.Path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan);
        f.Position = j.Pos; long pos = j.Pos; var buf = ArrayPool<byte>.Shared.Rent(1 << 20); int have = 0, scanned = 0;
        try
        {
            while (true)
            {
                if (have == buf.Length) { if (buf.Length > 1 << 29) throw new InvalidDataException("one line is larger than 512 MB"); var nb = ArrayPool<byte>.Shared.Rent(buf.Length * 2); Buffer.BlockCopy(buf, 0, nb, 0, have); ArrayPool<byte>.Shared.Return(buf); buf = nb; }
                int got = f.Read(buf, have, buf.Length - have); if (got == 0) break; have += got;
                int start = 0, nl;
                while ((nl = buf.AsSpan(scanned, have - scanned).IndexOf((byte)'\n')) >= 0)
                {
                    int end = scanned + nl; var line = new ReadOnlyMemory<byte>(buf, start, end - start); pos += end - start + 1; start = scanned = end + 1;
                    if (line.Length < 3) continue;
                    bool ok = false; foreach (var w in Wanted) if (line.Span.IndexOf(w) >= 0) { ok = true; break; }
                    if (!ok) continue;
                    try { using var d = JsonDocument.Parse(line); if (d.RootElement.ValueKind == JsonValueKind.Object) each(d.RootElement); } catch (JsonException) { }
                }
                have -= start; if (start > 0) Buffer.BlockCopy(buf, start, buf, 0, have); scanned = have;
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buf); }
        return pos;
    }

    private static string S(JsonElement e, string n) => e.ValueKind == JsonValueKind.Object && e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";
    private static bool B(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
    private static DateTime Time(string s) => DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var t) ? t.ToLocalTime() : default;
    private static string Text(JsonElement content)
    {
        if (content.ValueKind == JsonValueKind.String) return content.GetString() ?? "";
        if (content.ValueKind != JsonValueKind.Array) return "";
        return string.Join("\n", content.EnumerateArray().Where(x => S(x, "type") is "text" or "input_text" or "output_text").Select(x => S(x, "text")));
    }

    private static readonly Regex FileRefRx = new(@"(?<![A-Za-z0-9_])(?:[A-Za-z]:)?[A-Za-z0-9_./\\-]+\.(?:cs|xaml|py|ts|tsx|js|jsx|java|kt|go|rs|ps1|sh|cmd|json|yml|yaml|toml|md|sql|css|scss|html|pdf|png|jpg|jpeg|webp|svg|apk|exe|csv|mp4|mov|mkv|mp3|wav)\b", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex CodeExtRx = new(@"\.(?:cs|xaml|py|ts|tsx|js|jsx|java|kt|go|rs|ps1|sh|cmd|sql)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex MediaExtRx = new(@"\.(?:png|jpg|jpeg|webp|pdf|html|svg|apk|exe|csv|mp4|mov|mkv|mp3|wav)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private static void RecordTouched(Parsed p, string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return;
        foreach (Match m in FileRefRx.Matches(raw))
        {
            var tok = m.Value.Trim('"', '\'', ',', ';', ')', '(', '[', ']');
            if (tok.Length < 4 || tok.Contains("node_modules", StringComparison.OrdinalIgnoreCase) || tok.Contains("://") || tok.Contains("docs.", StringComparison.OrdinalIgnoreCase)) continue;
            var cleaned = AppPaths.P(tok.Replace('/', '\\'));
            if (MediaExtRx.IsMatch(tok) && Path.IsPathFullyQualified(tok)) p.Media.Add(cleaned);
            var leaf = Path.GetFileName(cleaned);
            if (string.IsNullOrEmpty(leaf) || leaf.StartsWith('.') || !leaf.Contains('.')) continue;
            if (CodeExtRx.IsMatch(leaf)) p.Scripts.Add(leaf);
            else p.Files.Add(leaf);
        }
    }

    private static void CollectBrainMedia(string logPath, Parsed p)
    {
        try
        {
            var brainDir = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(logPath)));
            if (string.IsNullOrEmpty(brainDir) || !Directory.Exists(brainDir)) return;
            foreach (var f in Directory.EnumerateFiles(brainDir, "*", SearchOption.AllDirectories)
                .Where(x => !x.Contains(".system_generated", StringComparison.OrdinalIgnoreCase) && !x.Contains("node_modules", StringComparison.OrdinalIgnoreCase) && MediaExtRx.IsMatch(x))
                .OrderByDescending(File.GetLastWriteTimeUtc).Take(16))
                p.Media.Add(AppPaths.P(f));
        }
        catch { }
    }

    private static void CollectClaudeSubagentRefs(Job j, Parsed p)
    {
        try
        {
            var subDir = Path.Combine(Path.GetDirectoryName(j.Path) ?? "", j.Session, "subagents");
            if (!Directory.Exists(subDir)) return;
            foreach (var sf in Directory.EnumerateFiles(subDir, "*.jsonl", SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).Take(60))
            {
                if (new FileInfo(sf).Length > 24_000_000) continue;
                var agentName = Path.GetFileNameWithoutExtension(sf);
                var findings = new List<(DateTime Ts, string Body, string Id)>();
                foreach (var raw in File.ReadLines(sf))
                {
                    if (raw.Length < 40 || !raw.Contains("\"assistant\"", StringComparison.Ordinal)) continue;
                    RecordTouched(p, raw);
                    try
                    {
                        using var doc = JsonDocument.Parse(raw);
                        var o = doc.RootElement;
                        if (S(o, "type") != "assistant" || B(o, "isMeta")) continue;
                        if (!o.TryGetProperty("message", out var msg) || !msg.TryGetProperty("content", out var cont)) continue;
                        var txt = Text(cont).Trim();
                        if (txt.Length < 120) continue;
                        findings.Add((Time(S(o, "timestamp")), txt, S(o, "uuid")));
                    }
                    catch { }
                }
                int idx = 0;
                foreach (var f in findings.TakeLast(3))
                {
                    var key = $"sub/{j.Session}/{agentName}/{(f.Id != "" ? f.Id : idx++.ToString())}";
                    Add(p, "ai", f.Ts, $"[Subagent {agentName} findings]\n" + f.Body, key, 18000);
                }
            }
        }
        catch { }
    }

    private static void AppendArtifactDigest(Parsed p)
    {
        // a live chat grows in small steps, and most of them hold only the AI's answer. Whole automatic runs are dropped in Finish
        if (p.Job.Pos == 0 && !p.Msgs.Any(m => m.Role == "user")) { p.Skip = true; return; } if (p.Msgs.Count == 0) return;
        if (p.Job.Kind == "claude") CollectClaudeSubagentRefs(p.Job, p);
        if (p.Scripts.Count == 0 && p.Files.Count == 0 && p.Media.Count == 0) return;
        var sb = new StringBuilder();
        if (p.Scripts.Count > 0) sb.AppendLine("Code and script files referenced: " + string.Join(", ", p.Scripts.Take(100)));
        if (p.Files.Count > 0) sb.AppendLine("Other files referenced: " + string.Join(", ", p.Files.Take(40)));
        if (p.Media.Count > 0) sb.AppendLine("Artifact and screenshot locations: " + string.Join(" | ", p.Media.Take(16)));
        var ts = p.Msgs.Max(m => m.Ts);
        Add(p, "note", ts, sb.ToString().Trim(), $"files/{p.Source}/{p.Job.Session}", 24000);
    }

    private static void Claude(JsonElement o, Parsed p)
    {
        var title = S(o, "customTitle"); if (title == "") title = S(o, "aiTitle"); if (title != "") p.Title = Scrubber.Clean(title);
        var type = S(o, "type");
        if (type == "attachment") { RecordTouched(p, o.GetRawText()); return; }
        bool compact = B(o, "isCompactSummary");
        if (type is not ("user" or "assistant") || B(o, "isMeta") || B(o, "isSidechain")) return;
        var cwd = S(o, "cwd"); if (p.Cwd == "") p.Cwd = cwd; Worked(p, cwd);
        if (o.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.Object && m.TryGetProperty("content", out var x))
        {
            if (x.ValueKind == JsonValueKind.Array)
            {
                foreach (var u in x.EnumerateArray())
                {
                    var ut = S(u, "type");
                    if (ut == "tool_use" && u.TryGetProperty("input", out var q))
                    {
                        var tname = S(u, "name");
                        if (tname is "Edit" or "Write" or "MultiEdit" or "NotebookEdit") Worked(p, S(q, "file_path"), true);
                        RecordTouched(p, q.GetRawText());
                    }
                    else if (ut == "tool_result") RecordTouched(p, u.GetRawText());
                }
            }
            if (x.ValueKind == JsonValueKind.Array && type == "assistant") { int i = 0; var at = Time(S(o, "timestamp")); foreach (var u in x.EnumerateArray()) { var k = $"{S(o, "uuid")}/{i++}"; if (S(u, "type") == "thinking") Steps.Think(p.Steps, at, k, S(u, "thinking")); else if (S(u, "type") == "tool_use" && u.TryGetProperty("input", out var ti)) Steps.Tool(p.Steps, at, k, S(u, "name"), ti); } }
            var body = Text(x);
            RecordTouched(p, body);
            if (compact) RecordTouched(p, x.GetRawText());
            Add(p, compact || type == "assistant" ? "ai" : "user", Time(S(o, "timestamp")), compact ? "[Session summary]\n" + body : body, S(o, "uuid"));
        }
    }

    private static void Codex(JsonElement o, Parsed p)
    {
        if (!o.TryGetProperty("payload", out var q) || q.ValueKind != JsonValueKind.Object) return;
        if (S(o, "type") is "session_meta" or "turn_context") Worked(p, S(q, "cwd"));
        if (S(o, "type") == "session_meta")
        {
            if (p.Cwd == "") p.Cwd = S(q, "cwd");
            // automatic reviewers and sub-agents are not the user's chats
            if ((q.TryGetProperty("source", out var s) && s.ValueKind == JsonValueKind.Object) || S(q, "thread_source").Contains("guardian")) p.Skip = true;
        }
        if (S(q, "type") is "custom_tool_call" or "function_call" && (q.TryGetProperty("input", out var ci) || q.TryGetProperty("arguments", out ci))) { RecordTouched(p, ci.GetRawText()); Steps.Tool(p.Steps, Time(S(o, "timestamp")), S(q, "call_id") is { Length: > 0 } cid ? cid : AppPaths.Hash(q.GetRawText(), 20), S(q, "name"), ci); }
        if (S(q, "type") != "message" || S(q, "role") is not ("user" or "assistant") || !q.TryGetProperty("content", out var x)) return;
        var text = Text(x); if (text.TrimStart().StartsWith("# AGENTS.md")) return;
        RecordTouched(p, text);
        var ts = S(o, "timestamp"); var id = S(q, "id");
        Add(p, S(q, "role") == "user" ? "user" : "ai", Time(ts), text, id != "" ? id : "cx" + AppPaths.Hash(ts + text, 20));
    }

    private static readonly Regex Work1 = new(@"""(?:Cwd|SearchPath|DirectoryPath|TargetFile|AbsolutePath)""\s*:\s*""((?:[^""\\]|\\.)+)""", RegexOptions.Compiled);
    private static void AntigravityLog(Job j, Parsed p)
    {
        var dirs = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        p.Pos = Lines(j, o =>
        {
            if (o.TryGetProperty("tool_calls", out var tc))
            {
                RecordTouched(p, tc.GetRawText());
                foreach (Match m in Work1.Matches(tc.GetRawText()))
                {
                    var w = Regex.Replace(m.Groups[1].Value.Replace("\\\"", "").Trim('"').Replace('/', '\\'), @"\\+", "\\");
                    if (w.Contains(".gemini", StringComparison.OrdinalIgnoreCase) || w.Length < 4) continue;
                    Worked(p, AppPaths.P(w)); Worked(p, AppPaths.P(w), true); var k = string.Join('\\', w.Split('\\').Take(5)); dirs[k] = dirs.GetValueOrDefault(k) + 1;
                }
            }
            var type = S(o, "type"); if (type is not ("USER_INPUT" or "PLANNER_RESPONSE")) return;
            var step = o.TryGetProperty("step_index", out var si) ? si.GetRawText() : "";
            if (type != "USER_INPUT")
            {
                var at = Time(S(o, "created_at")); var k = $"{j.Session}/{step}"; Steps.Think(p.Steps, at, k + "/t", S(o, "thinking")); int i = 0;
                if (tc.ValueKind == JsonValueKind.Array) foreach (var u in tc.EnumerateArray()) if (u.TryGetProperty("args", out var ta) || u.TryGetProperty("arguments", out ta)) Steps.Tool(p.Steps, at, $"{k}/{i++}", S(u, "name"), ta);
            }
            int had = p.Msgs.Count; Add(p, type == "USER_INPUT" ? "user" : "ai", Time(S(o, "created_at")), S(o, "content"), $"{j.Session}/{step}/{type[0]}");
            // a first message can be only a picture; without it the chat would look like an automatic run and be dropped
            if (type == "USER_INPUT" && p.Msgs.Count == had && j.Pos == 0 && S(o, "source") == "USER_EXPLICIT" && !p.Msgs.Any(m => m.Role == "user") && Tags.Replace(Wrap.Replace(S(o, "content"), ""), "").Trim() == "") Add(p, "user", Time(S(o, "created_at")), "(message without text, perhaps a picture)", $"{j.Session}/{step}/{type[0]}");
        });
        if (dirs.Count > 0) p.Cwd = dirs.MaxBy(d => d.Value).Key;
        if (j.Pos == 0 && !p.Msgs.Any(m => m.Role == "user")) p.Skip = true;
    }

    // Older Antigravity chats: SQLite files with protobuf inside.
    private static void AntigravityDb(Job j, Parsed p)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = j.Path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()); c.Open();
        using var q = Brain.Cmd(c, "SELECT idx,step_type,step_payload FROM steps WHERE step_type IN (14,15) ORDER BY idx"); using var r = q.ExecuteReader();
        while (r.Read())
        {
            if (r.IsDBNull(2)) continue; var b = (byte[])r[2]; bool user = r.GetInt32(1) == 14;
            var sec = Proto.Num(b, 5, 1, 1); var s = user ? Proto.Str(b, 19, 2) is { Length: > 0 } a ? a : Proto.Str(b, 19, 3, 1) : Proto.Str(b, 20, 1);
            Add(p, user ? "user" : "ai", sec is > 1_600_000_000 and < 2_500_000_000 ? DateTimeOffset.FromUnixTimeSeconds(sec).LocalDateTime : File.GetLastWriteTime(j.Path), s, $"{j.Session}/{r.GetInt64(0)}/{(user ? 'U' : 'P')}");
        }
    }
    private static SqliteConnection Read(string db) { var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = db, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString()); c.Open(); return c; }
    /// <summary>A chat from Antigravity's own search file: one long text for each side, with the places where each step begins.</summary>
    private static void AntigravitySearch(Job j, Parsed p)
    {
        using var c = Read(j.Path[..j.Path.LastIndexOf('#')]); var end = new DateTime(j.Mtime, DateTimeKind.Local); var l = new List<(long Step, bool User, string Text)>();
        using (var q = Brain.Cmd(c, "SELECT title,workspace_uris FROM conversation_summaries WHERE conversation_id=$i", ("$i", j.Session))) using (var r = q.ExecuteReader()) if (r.Read()) { p.Title = Scrubber.Clean(r.IsDBNull(0) ? "" : r.GetString(0)); if (Regex.Match(r.IsDBNull(1) ? "" : r.GetString(1), @"file:///([^""\],]+)") is { Success: true } m) { p.Cwd = AppPaths.P(Uri.UnescapeDataString(m.Groups[1].Value).Replace('/', '\\')); Worked(p, p.Cwd); } }
        using (var q = Brain.Cmd(c, "SELECT user_body,user_step_byte_offsets,agent_body,agent_step_byte_offsets FROM conversations_fts WHERE conversation_id=$i AND chunk_index>=0 ORDER BY chunk_index", ("$i", j.Session))) using (var r = q.ExecuteReader()) while (r.Read()) for (int k = 0; k < 4; k += 2)
        {
            if (r.IsDBNull(k) || r.IsDBNull(k + 1)) continue; var b = Encoding.UTF8.GetBytes(r.GetValue(k) as string ?? ""); var at = r.GetValue(k + 1) is byte[] x ? Encoding.UTF8.GetString(x) : r.GetValue(k + 1) as string ?? ""; if (b.Length == 0 || !at.StartsWith('[')) continue;
            using var d = JsonDocument.Parse(at); var o = d.RootElement.EnumerateArray().Select(e => (Step: e[0].GetInt64(), From: e[1].GetInt32())).ToList(); for (int i = 0; i < o.Count; i++) { int from = o[i].From, to = i + 1 < o.Count ? o[i + 1].From : b.Length; if (from >= 0 && to <= b.Length && to > from) l.Add((o[i].Step, k == 0, Encoding.UTF8.GetString(b, from, to - from).Trim())); }
        }
        // the file has only the time of the last step, so the others are put before it in their order
        long last = l.Count == 0 ? 0 : l.Max(x => x.Step); foreach (var x in l.OrderBy(x => x.Step)) if (x.Text != "") Add(p, x.User ? "user" : "ai", end.AddSeconds(x.Step - last), x.Text, $"{j.Session}/{x.Step}/{(x.User ? 'U' : 'P')}"); p.Skip = !p.Msgs.Any(m => m.Role == "user");
    }
    private static class Proto
    {
        private static bool Var(ReadOnlySpan<byte> b, ref int i, out ulong v) { v = 0; for (int s = 0; s < 64 && i < b.Length; s += 7) { var x = b[i++]; v |= (ulong)(x & 127) << s; if (x < 128) return true; } return false; }
        private static bool Field(ReadOnlySpan<byte> b, int want, out ReadOnlySpan<byte> bytes, out long num)
        {
            bytes = default; num = 0; int i = 0;
            while (i < b.Length && Var(b, ref i, out var tag))
            {
                int f = (int)(tag >> 3), w = (int)(tag & 7);
                if (w == 0) { if (!Var(b, ref i, out var v)) return false; if (f == want) { num = (long)v; return true; } }
                else if (w is 1 or 5) i += w == 1 ? 8 : 4;
                else if (w == 2) { if (!Var(b, ref i, out var n) || n > (ulong)(b.Length - i)) return false; if (f == want) { bytes = b.Slice(i, (int)n); return true; } i += (int)n; }
                else return false;
            }
            return false;
        }
        public static string Str(ReadOnlySpan<byte> b, params int[] path) { foreach (var f in path) if (!Field(b, f, out b, out _)) return ""; try { return new UTF8Encoding(false, true).GetString(b); } catch { return ""; } }
        public static long Num(ReadOnlySpan<byte> b, params int[] path) { long n = 0; foreach (var f in path) if (!Field(b, f, out b, out n)) return 0; return n; }
    }

    private static void Note(Job j, Parsed p)
    {
        p.Source = "Notes"; var text = Regex.Replace(File.ReadAllText(j.Path).TrimStart('\uFEFF'), @"\A---.*?\n---\s*\n", "", RegexOptions.Singleline);
        var name = Path.GetFileNameWithoutExtension(j.Path); var d = Regex.Match(name, @"20\d\d-\d\d-\d\d");
        var ts = d.Success && DateTime.TryParse(d.Value, out var t) ? t : File.GetLastWriteTime(j.Path);
        name = Regex.Replace(name, @"[-_]?20\d\d-\d\d-\d\d[a-z]?$", "").Replace('-', ' ').Replace('_', ' ').Trim();
        if (name.Length > 0) p.Title = char.ToUpper(name[0]) + name[1..];
        var dir = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(j.Path))) ?? ""; p.Cwd = dir.Length > 3 && dir[1..3] == "--" ? dir : "";
        Add(p, "note", ts, text, "note/" + j.Session, 20000); p.Skip = p.Msgs.Count == 0;
    }

    private static readonly Regex Tags = new(@"<(USER_SETTINGS_CHANGE|system-reminder|local-command-stdout|local-command-stderr|local-command-caveat|command-message|command-args|command-name|task-notification|environment_context|ADDITIONAL_METADATA|EPHEMERAL_MESSAGE|user_instructions|INSTRUCTIONS|ide_opened_file|ide_selection|uploaded_files|in-app-browser-context|permissions instructions|skill|app-context|agent-message|side-sessions-event|ci-monitor-event)\b[^>]*>.*?</\1[^>]*>", RegexOptions.Compiled | RegexOptions.Singleline);
    private static readonly Regex Wrap = new(@"</?(?:USER_REQUEST|pasted_content)[^>]*>", RegexOptions.Compiled);
    private static readonly Regex Noise = new(@"\A\s*(?:The following (?:tools|skills) (?:just became|are)|The following is a <SYSTEM_MESSAGE>|This session is being continued from|Caveat: The messages below|\[Request interrupted|Tool loaded\.|\[SYSTEM NOTIFICATION|Base directory for this skill:|API Error:|Please run /login|No response requested)", RegexOptions.Compiled);

    private static void Add(Parsed p, string role, DateTime ts, string text, string key, int max = Max)
    {
        if (string.IsNullOrWhiteSpace(text) || key == "") return;
        var s = Wrap.Replace(Tags.Replace(text, ""), "").Trim(); if (s == "" || Noise.IsMatch(s)) return;
        // secrets are taken out of the full text first, so a cut can never leave half a key behind
        if (s.Length > 400_000) s = s[..400_000];
        s = Scrubber.Clean(s, p.Keys, p.Source, ts);
        s = Regex.Replace(s, @"\n{3,}", "\n\n");
        if (s.Length <= max) { p.Msgs.Add(new(role, ts, s, key)); return; }
        // Keep full searchable content by chunking long messages to <=6000 chars instead of dropping the middle
        int chunkSize = Math.Min(max, 5800), idx = 0;
        for (int pos = 0; pos < s.Length && idx < 80; idx++)
        {
            int len = Math.Min(chunkSize, s.Length - pos);
            if (pos + len < s.Length && s.LastIndexOfAny(new[] { '\n', ' ' }, pos + len - 1, Math.Min(400, len / 2)) is var br && br > pos) len = br - pos + 1;
            p.Msgs.Add(new(role, ts, s.Substring(pos, len).Trim(), idx == 0 ? key : $"{key}#c{idx}"));
            pos += len;
        }
    }
}

/// <summary>Puts each chat in one project: your own move wins, then the folder, then names and words, then the folder name.</summary>
public class ProjectSorter
{
    private readonly Brain _b; public ProjectSorter(Brain b) => _b = b;
    private static readonly HashSet<string> Plain = new(StringComparer.OrdinalIgnoreCase) { "users", "desktop", "downloads", "documents", "music", "pictures", "videos", "onedrive", "appdata", "local", "temp", "tmp", "scratch", "scratchpad", "src", "app", "projects", "code", "repos", "source", "program files", "windows", "system32", "home", "androidstudioprojects", "new folder", "playground", "work", "dev", "git", "github", "workspace", "workspaces", "development", "programming", "coding", "my projects", "test", "chatgpt" };

    public void Run(SqliteConnection c, IEnumerable<string>? only = null)
    {
        var rules = _b.Rules().Select(r => (R: r, Folders: r.Folders.Concat(r.Words).Select(f => f.Replace('/', '\\').ToLowerInvariant()).ToList(),
            Words: r.Words.Count == 0 ? null : new Regex(@"(?<![\p{L}\p{N}])(?:" + string.Join('|', r.Words.Select(w => Regex.Escape(w).Replace(@"\ ", @"[\s_-]?"))) + @")(?![\p{L}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))).ToList();
        var ids = only?.ToList() ?? _b.List("c.source NOT IN ('GitHub','LinkedIn')").Select(x => x.Id).ToList(); using var t = c.BeginTransaction();
        foreach (var id in ids)
        {
            string title = "", cwd = ""; using (var q = Brain.Cmd(c, "SELECT title,cwd FROM chats WHERE id=$i AND fixed=0 AND member=''", ("$i", id))) { q.Transaction = t; using var r = q.ExecuteReader(); if (!r.Read()) continue; title = r.GetString(0); cwd = r.GetString(1); }
            var body = ""; if (rules.Any(r => r.Words != null)) { using var q = Brain.Cmd(c, "SELECT group_concat(x,' ') FROM (SELECT substr(text,1,1500) x FROM msgs WHERE chat=$i AND role IN('user','note') ORDER BY ts,id LIMIT 60)", ("$i", id)); q.Transaction = t; body = q.ExecuteScalar() as string ?? ""; }
            var low = cwd.Replace('/', '\\').ToLowerInvariant(); var flat = Regex.Replace(low, @"[\\:\s_]", "-");
            var best = rules.Select(r => (r.R.Name, S: Place(r.R, r.Folders, low, flat)
                + (r.Words == null ? 0 : (r.Words.IsMatch(title) ? 14 : 0) + Math.Min(12, r.Words.Matches(body).Count * 1.5)))).OrderByDescending(x => x.S).FirstOrDefault();
            if (best.S < 3 && rules.Any(r => r.Words != null))
            {
                // the user may never name the project; a long answer usually does
                using var q = Brain.Cmd(c, "SELECT group_concat(x,' ') FROM (SELECT substr(text,1,1200) x FROM msgs WHERE chat=$i AND role='ai' ORDER BY ts,id LIMIT 120)", ("$i", id)); q.Transaction = t; var ai = q.ExecuteScalar() as string ?? "";
                var top = rules.Where(r => r.Words != null).Select(r => (r.R.Name, S: (double)r.Words!.Matches(ai).Count)).OrderByDescending(x => x.S).Take(2).ToList();
                if (top.Count > 0 && top[0].S >= 12 && (top.Count < 2 || top[0].S >= 3 * top[1].S)) best = (top[0].Name, 3);
            }
            bool word = best.Name != null && best.S >= 3; var name = word ? best.Name! : Folder(cwd);
            name = rules.FirstOrDefault(r => r.R.Aliases.Contains(name, StringComparer.OrdinalIgnoreCase)).R?.Name ?? name;
            // only words speak for this place, so the local AI may correct it; a folder is certain
            bool weak = name == Brain.Unsorted || word && best.S < 30 && !rules.Any(r => r.R.Name == best.Name && r.Words?.IsMatch(title) == true); if (name == Brain.Unsorted) name = Topics.Of(title, body != "" ? body : First(c, t, id));
            using (var o = Brain.Cmd(c, "SELECT t FROM topics WHERE chat=$i AND by='ai'", ("$i", id))) { o.Transaction = t; if (weak && o.ExecuteScalar() is string said) name = rules.FirstOrDefault(r => r.R.Aliases.Contains(said)).R?.Name ?? said; }
            using (var o = Brain.Cmd(c, "INSERT INTO topics VALUES($i,$p,'word',0,$w) ON CONFLICT(chat) DO UPDATE SET weak=excluded.weak, t=CASE WHEN by='ai' THEN t ELSE excluded.t END", ("$i", id), ("$p", name), ("$w", weak ? 1 : 0))) { o.Transaction = t; o.ExecuteNonQuery(); }
            using var u = Brain.Cmd(c, "UPDATE chats SET project=$p WHERE id=$i", ("$p", name), ("$i", id)); u.Transaction = t; u.ExecuteNonQuery();
        }
        t.Commit();
    }

    /// <summary>How surely a folder belongs to a project: a folder the user chose, then a folder with the project's own name, then a part of the path.</summary>
    private static double Place(ProjectRule r, List<string> folders, string low, string flat)
    {
        if (low == "") return 0; static string N(string s) => Regex.Replace(s, @"[\s_-]+", " ").Trim().ToLowerInvariant();
        if (folders.Any(f => f.Contains(":\\") && (low + "\\").StartsWith(f.TrimEnd('\\') + "\\", StringComparison.Ordinal))) return 60;
        var name = N(r.Name); if (!Plain.Contains(name) && low.Split('\\', StringSplitOptions.RemoveEmptyEntries).Any(p => N(p) == name)) return 45;
        return folders.Any(f => !f.Contains(":\\") && (low.Contains(f) || flat.Contains(Regex.Replace(f, @"[\\:\s_]", "-")))) ? 30 : 0;
    }
    private static string First(SqliteConnection c, SqliteTransaction t, string id) { using var q = Brain.Cmd(c, "SELECT group_concat(x,' ') FROM (SELECT substr(text,1,500) x FROM msgs WHERE chat=$i AND role IN('user','note') ORDER BY ts,id LIMIT 4)", ("$i", id)); q.Transaction = t; return q.ExecuteScalar() as string ?? ""; }

    private static string Folder(string cwd)
    {
        if (cwd == "" || cwd.Contains("scratch-workspaces", StringComparison.OrdinalIgnoreCase) || Regex.Replace(cwd, @"[\\/]+", "\\").Contains(@"\Temp\", StringComparison.OrdinalIgnoreCase)) return Brain.Unsorted;
        if (cwd.Length > 3 && cwd[1..3] == "--") return Brain.Unsorted;
        var parts = Regex.Replace(cwd, @"[\\/]+", "\\").TrimEnd('\\').Split('\\'); int from = parts.Length > 2 && (parts[1].Equals("Users", StringComparison.OrdinalIgnoreCase) || parts[0] == "" && parts[1] == "home") ? 3 : 1;
        // a Git folder is a project of its own, however deep it sits
        for (int i = parts.Length; i > from; i--) { var d = string.Join(Path.DirectorySeparatorChar, parts.Take(i)); if (!Plain.Contains(parts[i - 1]) && (Directory.Exists(Path.Combine(d, ".git")) || File.Exists(Path.Combine(d, ".git")))) return Regex.Replace(parts[i - 1], "[-_]+", " ").Trim(); }
        for (int i = from; i < parts.Length; i++)
            if (!Plain.Contains(Regex.Replace(parts[i], @"\s*\(\d+\)$", "")) && !parts[i].StartsWith('.') && parts[i].Length > 1 && !Regex.IsMatch(parts[i], @"^[0-9a-f-]{8,}$|\.\w{1,5}$", RegexOptions.IgnoreCase))
                return Regex.Replace(parts[i], "[-_]+", " ").Trim();
        return Brain.Unsorted;
    }
}
