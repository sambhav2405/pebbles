using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>The local database: chats, messages and a word index that handles Hindi, Hinglish and English.</summary>
public class Brain
{
    public const string Unsorted = "Unsorted";
    public static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly string _cs;
    public VaultService Vault { get; } = new();
    public string MePath { get; } = AppPaths.File("me.md");

    public Brain()
    {
        Directory.CreateDirectory(AppPaths.Data);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(AppPaths.Data, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); // other people on this computer may not read it
        _cs = new SqliteConnectionStringBuilder { DataSource = AppPaths.File("pebbles.db"), DefaultTimeout = 20 }.ToString();
        using var c = Open();
        Exec(c, @"PRAGMA journal_mode=WAL;
CREATE TABLE IF NOT EXISTS files(path TEXT PRIMARY KEY, size INTEGER, mtime INTEGER, pos INTEGER);
CREATE TABLE IF NOT EXISTS chats(id TEXT PRIMARY KEY, source TEXT, session TEXT, title TEXT, project TEXT, fixed INTEGER DEFAULT 0, cwd TEXT, started TEXT, updated TEXT, n INTEGER DEFAULT 0, member TEXT DEFAULT '', summary TEXT DEFAULT '', pending INTEGER DEFAULT 0);
CREATE TABLE IF NOT EXISTS msgs(id INTEGER PRIMARY KEY, chat TEXT, role TEXT, ts TEXT, text TEXT, k TEXT UNIQUE);
CREATE TABLE IF NOT EXISTS words(w TEXT PRIMARY KEY, n INTEGER) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS marks(k TEXT PRIMARY KEY, v INTEGER);
CREATE TABLE IF NOT EXISTS vecs(m INTEGER PRIMARY KEY, chat TEXT, v BLOB);
CREATE TABLE IF NOT EXISTS repos(chat TEXT, root TEXT, PRIMARY KEY(chat,root)) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS sums(chat TEXT PRIMARY KEY, text TEXT, at TEXT, maker TEXT);
CREATE TABLE IF NOT EXISTS code_projects(root TEXT PRIMARY KEY, name TEXT, kind TEXT, branch TEXT, files INTEGER DEFAULT 0, symbols INTEGER DEFAULT 0, chat_count INTEGER DEFAULT 0, scanned_at TEXT, summary TEXT DEFAULT '');
CREATE TABLE IF NOT EXISTS code_files(project_root TEXT, path TEXT, mtime INTEGER, size INTEGER, lang TEXT, lines INTEGER, PRIMARY KEY(project_root,path));
CREATE TABLE IF NOT EXISTS code_symbols(project_root TEXT, path TEXT, name TEXT, kind TEXT, signature TEXT, line INTEGER, refs INTEGER DEFAULT 0);
CREATE TABLE IF NOT EXISTS chat_facts(chat_id TEXT PRIMARY KEY, updated TEXT, techs TEXT, highlight TEXT);
CREATE INDEX IF NOT EXISTS msgs_chat ON msgs(chat,id);
CREATE INDEX IF NOT EXISTS chats_updated ON chats(updated);
CREATE INDEX IF NOT EXISTS code_sym_name ON code_symbols(project_root, name);
CREATE INDEX IF NOT EXISTS code_sym_path ON code_symbols(project_root, path);
CREATE VIRTUAL TABLE IF NOT EXISTS fts USING fts5(text, content='msgs', content_rowid='id', tokenize=""unicode61 remove_diacritics 0 categories 'L* N* M* Co'"");
CREATE TRIGGER IF NOT EXISTS msgs_ai AFTER INSERT ON msgs BEGIN INSERT INTO fts(rowid,text) VALUES(new.id,new.text); END;
CREATE TRIGGER IF NOT EXISTS msgs_ad AFTER DELETE ON msgs BEGIN INSERT INTO fts(fts,rowid,text) VALUES('delete',old.id,old.text); END;");
        try { Exec(c, "ALTER TABLE code_projects ADD COLUMN summary TEXT DEFAULT ''"); } catch { }
        Exec(c, Services.Steps.Table);
        try { Exec(c, "ALTER TABLE chats ADD COLUMN team TEXT DEFAULT ''"); } catch (SqliteException) { } // there already
        Exec(c, Sections.Table); Exec(c, Story.Table); Exec(c, Relay.Table); Exec(c, Topics.Table); Exec(c, Meaning.Table);
        Exec(c, "CREATE TABLE IF NOT EXISTS ask_sessions(id TEXT PRIMARY KEY, title TEXT, updated TEXT, turns_json TEXT);");
        KnowledgeGraph.Init(c);
        ProjectHierarchy.Init(c);
        ExecutionMap.Init(c);
        BundleSync.Init(c);
        ArtifactEngine.Init(c);
        JourneyService.Init(c);
        if (One(c, "SELECT 1 FROM marks WHERE k='clock'") == null)
        {
            using var t = c.BeginTransaction(); foreach (var x in new[] { "msgs.ts", "chats.started", "chats.updated", "steps.ts", "chat_facts.updated", "facts.at", "refined.at", "reads.at", "sums.at", "code_projects.scanned_at" }.Select(x => x.Split('.')))
            { using var q = Cmd(c, $"UPDATE {x[0]} SET {x[1]}=replace({x[1]},'.',':') WHERE {x[1]} GLOB '????-??-?? ??.*'"); q.Transaction = t; q.ExecuteNonQuery(); }
            using (var q = Cmd(c, "INSERT OR REPLACE INTO marks VALUES('clock',1)")) { q.Transaction = t; q.ExecuteNonQuery(); } t.Commit();
        }
    }

    // ---- what a reader may see ----
    /// <summary>The parts this reader may see. Null is the user's own window, which sees everything except locked personal texts.</summary>
    public HashSet<string>? Parts { get; private set; }
    public bool AllowContacts { get; private set; }
    public HashSet<string> LockedProjects { get; private set; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The same memory, seen only in the given parts. With all parts the reader sees everything, also what is not sorted yet.</summary>
    public Brain For(IEnumerable<string> parts) { var b = (Brain)MemberwiseClone(); b.Parts = parts.ToHashSet(); b._words = null; return b; }
    public Brain WithContacts(bool allow) { var b = (Brain)MemberwiseClone(); b.AllowContacts = allow; return b; }
    public Brain WithProjectLocks(IEnumerable<string> locked) { var b = (Brain)MemberwiseClone(); b.LockedProjects = locked.ToHashSet(StringComparer.OrdinalIgnoreCase); return b; }
    public bool MayProject(string? project) => string.IsNullOrWhiteSpace(project) || !LockedProjects.Contains(project.Trim());
    private bool Limited => Parts != null && !Sections.All.All(Parts.Contains);
    private bool OpenPersonal => Parts?.Contains(Sections.Personal) == true;
    private string In => Parts!.Count == 0 ? "('')" : "('" + string.Join("','", Parts.Where(Sections.All.Contains)) + "')";
    private string MayMsg(string m) => Limited ? $" AND EXISTS(SELECT 1 FROM sec s WHERE s.m={m} AND s.s IN {In})" : "";
    private string MayChat => Limited ? $" AND EXISTS(SELECT 1 FROM sec s WHERE s.chat=c.id AND s.s IN {In})" : "";
    /// <summary>For short texts that belong to no message, such as a title or a project's description.</summary>
    public bool May(string text) => !Limited || Sections.Of(text) is var s && (s == Sections.Unsure || Parts!.Contains(s));

    public SqliteConnection Open() { var c = new SqliteConnection(_cs); c.Open(); Exec(c, "PRAGMA synchronous=NORMAL"); return c; }

    /// <summary>Creates a safe SQLite backup copy in backups\ and keeps the last 3 automatic copies. A copy that would be the same as the newest one is not kept twice.</summary>
    public string BackupDb()
    {
        var dir = AppPaths.File("backups");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"pebbles_{DateTime.Now:yyyyMMdd_HHmmss}.db");
        using (var src = Open())
        using (var dst = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString()))
        {
            dst.Open();
            src.BackupDatabase(dst);
        }
        SqliteConnection.ClearAllPools(); // lets go of the new file
        var before = new DirectoryInfo(dir).GetFiles("pebbles_*.db").Where(f => f.Name != Path.GetFileName(path)).OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
        if (before != null && before.Length == new FileInfo(path).Length && Sum(before.FullName) == Sum(path)) { File.Delete(path); File.SetLastWriteTimeUtc(before.FullName, DateTime.UtcNow); path = before.FullName; }
        var old = new DirectoryInfo(dir).GetFiles("pebbles_*.db").OrderByDescending(f => f.LastWriteTimeUtc).Skip(3).ToList();
        foreach (var f in old) try { f.Delete(); } catch { }
        return path;
    }

    private static string Sum(string file) { using var f = File.OpenRead(file); return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(f)); }

    /// <summary>Restores the newest backup copy into pebbles.db after backing up the current file.</summary>
    public string RestoreLatestBackup()
    {
        var dir = AppPaths.File("backups");
        if (!Directory.Exists(dir)) throw new InvalidOperationException("No backups found yet.");
        var latest = new DirectoryInfo(dir).GetFiles("pebbles_*.db").OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault()
            ?? throw new InvalidOperationException("No backup files found.");
        SqliteConnection.ClearAllPools();
        var livePath = AppPaths.File("pebbles.db");
        using (var src = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = latest.FullName }.ToString()))
        using (var dst = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = livePath }.ToString()))
        {
            src.Open();
            dst.Open();
            src.BackupDatabase(dst);
        }
        return latest.Name;
    }
    public static int Exec(SqliteConnection c, string sql, params (string, object?)[] p) { using var q = Cmd(c, sql, p); return q.ExecuteNonQuery(); }
    public static object? One(SqliteConnection c, string sql, params (string, object?)[] p) { using var q = Cmd(c, sql, p); return q.ExecuteScalar(); }
    public static SqliteCommand Cmd(SqliteConnection c, string sql, params (string, object?)[] p)
    {
        var q = c.CreateCommand(); q.CommandText = sql;
        foreach (var (n, v) in p) q.Parameters.AddWithValue(n, v ?? "");
        return q;
    }
    public static string D(DateTime t) => t.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
    /// <summary>Reads a stored or received time. Versions before 2.19 wrote 02.36.08 on PCs whose region uses dots.</summary>
    public static bool Time(string? s, out DateTime t) { if (s is { Length: > 15 } && s[13] == '.') s = s[..11] + s[11..].Replace('.', ':'); return DateTime.TryParse(s, System.Globalization.CultureInfo.InvariantCulture, out t); }
    public static DateTime T(string s) => Time(s, out var t) ? t : default;

    private string Cols => "c.id,c.source,c.session,c.title,c.project,c.cwd,c.started,c.updated,c.n,c.member,c.summary," + (Limited
        // the title and the first words come from the first question, so they follow its part
        ? $"COALESCE((SELECT s.s FROM msgs m JOIN sec s ON s.m=m.id WHERE m.chat=c.id AND m.role<>'ai' ORDER BY m.ts,m.id LIMIT 1) IN {In},0)" : "1");
    private Chat Row(SqliteDataReader r)
    {
        var h = new Chat
        {
            Id = r.GetString(0), Source = r.GetString(1), Session = r.GetString(2), Title = r.GetString(3), Project = r.GetString(4), Cwd = r.GetString(5),
            Started = T(r.GetString(6)), Updated = T(r.GetString(7)), Count = r.GetInt32(8), Member = r.GetString(9), Summary = r.GetString(10)
        };
        if (r.GetInt64(11) == 0) { h.Title = HiddenTitle; h.Summary = ""; } else if (!May(h.Title)) h.Title = HiddenTitle;
        return h;
    }
    public const string HiddenTitle = "Chat with a locked title";

    public List<Chat> List(string where = "1", int limit = 100000, params (string, object?)[] p)
    {
        using var c = Open(); using var q = Cmd(c, $"SELECT {Cols} FROM chats c WHERE c.pending=0 AND ({where}){MayChat} ORDER BY c.updated DESC LIMIT {limit}", p); var l = new List<Chat>();
        using (var r = q.ExecuteReader()) while (r.Read()) { var row = Row(r); if (MayProject(row.Project)) l.Add(row); }
        if (OpenPersonal) foreach (var h in l.Where(h => h.Title == Sections.LockedTitle)) if (One(c, "SELECT b FROM sealed WHERE k='title/'||$i", ("$i", h.Id)) is byte[] b) h.Title = Sections.Read(b);
        return l;
    }
    public List<Chat> Pending()
    {
        using var c = Open(); using var q = Cmd(c, $"SELECT {Cols} FROM chats c WHERE c.pending=1 ORDER BY c.updated DESC");
        using var r = q.ExecuteReader(); var l = new List<Chat>(); while (r.Read()) l.Add(Row(r)); return l;
    }
    public Chat? Get(string id) => List("c.id=$i", 1, ("$i", id)).FirstOrDefault();
    /// <summary>What the AI did in a chat. An app that may not read every message of it gets nothing.</summary>
    public List<Step> Steps(string id)
    {
        using var c = Open(); if (One(c, $"SELECT 1 FROM msgs m WHERE m.chat=$i AND m.text=$l{(Limited ? $" OR m.chat=$i AND NOT EXISTS(SELECT 1 FROM sec s WHERE s.m=m.id AND s.s IN {In})" : "")} LIMIT 1", ("$i", id), ("$l", Sections.Locked)) != null) return new();
        using var q = Cmd(c, "SELECT kind,ts,file,text FROM steps WHERE chat=$i ORDER BY ts,rowid", ("$i", id)); using var r = q.ExecuteReader(); var l = new List<Step>(); while (r.Read()) l.Add(new() { Kind = r.GetString(0), Ts = r.GetString(1), File = r.GetString(2), Text = r.GetString(3) }); return l;
    }
    /// <summary>Intermediate AI tool steps (edits, commands, file reads, searches) matching keywords in unlocked non-personal chats.</summary>
    internal List<(Chat Chat, Step Step, string Key)> SearchSteps(IEnumerable<string> words, string project = "", string source = "", int take = 40)
    {
        var keys = words.Select(w => w.Trim().ToLowerInvariant()).Where(w => w.Length >= 3).Distinct().OrderByDescending(w => w.Length).Take(8).ToList();
        if (keys.Count == 0) return new();
        using var c = Open();
        var like = string.Join(" OR ", keys.Select((_, i) => $"lower(st.file||' '||st.text) LIKE $w{i}"));
        var args = new List<(string, object?)> { ("$l", Sections.Locked), ("$p", project), ("$s", source), ("$n", take * 4) };
        for (int i = 0; i < keys.Count; i++) args.Add(($"$w{i}", "%" + keys[i].Replace("%", "") + "%"));
        var sql = $"SELECT {Cols}, st.k, st.kind, st.ts, st.file, st.text FROM steps st JOIN chats c ON c.id=st.chat " +
                  $"WHERE c.pending=0{(project != "" ? " AND c.project=$p COLLATE NOCASE" : "")}{(source != "" ? " AND c.source=$s COLLATE NOCASE" : "")}{MayChat} " +
                  $"AND NOT EXISTS(SELECT 1 FROM msgs m WHERE m.chat=c.id AND (m.text=$l{(Limited ? $" OR NOT EXISTS(SELECT 1 FROM sec s WHERE s.m=m.id AND s.s IN {In})" : "")})) " +
                  $"AND ({like}) ORDER BY st.ts DESC LIMIT $n";
        using var q = Cmd(c, sql, args.ToArray()); using var r = q.ExecuteReader(); var o = new List<(Chat, Step, string)>();
        while (r.Read())
        {
            var ch = Row(r); if (!MayProject(ch.Project) || ch.Title == HiddenTitle) continue;
            o.Add((ch, new() { Kind = r.GetString(13), Ts = r.GetString(14), File = r.GetString(15), Text = r.GetString(16) }, r.GetString(12)));
            if (o.Count >= take) break;
        }
        return o;
    }
    public List<Msg> Messages(string id)
    {
        using var c = Open(); using var q = Cmd(c, $"SELECT role,ts,text,k FROM msgs m WHERE chat=$i{MayMsg("m.id")} ORDER BY ts,id", ("$i", id));
        var l = new List<Msg>(); using (var r = q.ExecuteReader()) while (r.Read()) l.Add(new(r.GetString(0), T(r.GetString(1)), r.GetString(2), r.GetString(3)));
        if (OpenPersonal && l.Any(m => m.Text == Sections.Locked)) { var u = Sections.Unlocked(this, id); l = l.Select(m => m.Text == Sections.Locked && u.TryGetValue(m.Key, out var t) ? m with { Text = t } : m).ToList(); }
        return l;
    }
    /// <summary>The first messages the person ever wrote, in one app or in all of them, one per chat.</summary>
    public List<(Chat C, Msg M)> Firsts(string? app, int n)
    {
        var l = new List<(Chat, Msg)>(); foreach (var c in List("c.member='' AND c.source NOT IN ('GitHub','LinkedIn','Notes')" + (app == null ? "" : " AND c.source=$s"), 100000, ("$s", app ?? "")).OrderBy(c => c.Started).Take(n * 5))
            if (l.Count < n && Messages(c.Id).FirstOrDefault(m => m.Role == "user" && m.Text != Sections.Locked && m.Text.Trim().Length > 2) is { } m) l.Add((c, m));
        return l.OrderBy(x => x.Item2.Ts).ToList();
    }
    /// <summary>What was asked before an answer, or how the AI ended after a question.</summary>
    public string? Beside(string chat, Msg m)
    {
        using var c = Open(); if (One(c, "SELECT id FROM msgs WHERE chat=$c AND k=$k", ("$c", chat), ("$k", m.Key)) is not long id) return null; (string, object?)[] a = { ("$c", chat), ("$i", id) }; var may = MayMsg("m.id");
        return One(c, m.Role == "ai" ? $"SELECT text FROM msgs m WHERE chat=$c AND id<$i AND role<>'ai'{may} ORDER BY id DESC LIMIT 1" : $"SELECT text FROM msgs m WHERE chat=$c AND id>$i AND role='ai' AND id<COALESCE((SELECT MIN(id) FROM msgs WHERE chat=$c AND id>$i AND role<>'ai'),9e18){may} ORDER BY id DESC LIMIT 1", a) as string;
    }
    /// <summary>Which of these chats hold locked messages this reader may open.</summary>
    public HashSet<string> Locked(List<string> chats)
    {
        var o = new HashSet<string>(); if (!OpenPersonal || chats.Count == 0) return o; using var c = Open(); using var q = Cmd(c, "SELECT DISTINCT chat FROM sealed WHERE k NOT LIKE 'title/%' AND chat IN (" + string.Join(",", chats.Select(x => "'" + x.Replace("'", "") + "'")) + ")"); using var r = q.ExecuteReader(); while (r.Read()) o.Add(r.GetString(0)); return o;
    }
    /// <summary>How many messages each project got in a time, the busiest first.</summary>
    public List<(string Project, int Messages)> Work(DateTime from, DateTime to)
    {
        using var c = Open(); using var q = Cmd(c, $"SELECT c.project,COUNT(*) FROM msgs m JOIN chats c ON c.id=m.chat WHERE c.pending=0 AND c.member='' AND c.source NOT IN ('GitHub','LinkedIn','Notes') AND m.ts>=$a AND m.ts<$z{MayChat} GROUP BY 1 ORDER BY 2 DESC", ("$a", D(from)), ("$z", D(to))); using var r = q.ExecuteReader(); var l = new List<(string, int)>(); while (r.Read()) l.Add((r.GetString(0), r.GetInt32(1))); return l;
    }
    public List<ProjectInfo> Projects()
    {
        using var c = Open(); using var q = Cmd(c, $"SELECT project,COUNT(*),MAX(updated) FROM chats c WHERE pending=0{MayChat} GROUP BY project ORDER BY MAX(updated) DESC");
        using var r = q.ExecuteReader(); var l = new List<ProjectInfo>(); while (r.Read()) l.Add(new(r.GetString(0), r.GetInt32(1), T(r.GetString(2)))); return l.OrderBy(p => p.Name == Unsorted ? 2 : Topics.Is(p.Name) ? 1 : 0).ToList(); // real projects first, then topics
    }
    public (int Chats, int Msgs) Totals()
    {
        using var c = Open();
        return (Convert.ToInt32(One(c, "SELECT COUNT(*) FROM chats WHERE pending=0")), Convert.ToInt32(One(c, "SELECT COUNT(*) FROM msgs")));
    }

    private static readonly HashSet<string> Stop = new("a an the is are was were be to of in on for and or my me i we what who how why when which did do does about with it this that ka ki ke ko kya hai h me mein se ne aur kaise kaun kab था है का की के को में से क्या और ने हैं कैसे".Split(' '));

    internal static bool IsStop(string w) => Stop.Contains(w);
    private Words? _words;
    /// <summary>The word list, read again only after new chats came in. The first import builds it; until then searches use exact words.</summary>
    private Words? WordList(SqliteConnection c, List<Chat> all)
    {
        var w = _words; long last = Words.Last(c); if (last == 0) return null;
        return w?.Mark == last ? w : _words = new Words(c, all.Select(x => x.Title + " " + x.Project));
    }

    /// <summary>Gets the word list ready, so the first search is quick too.</summary>
    public void Warm() { using var c = Open(); WordList(c, List()); }

    /// <summary>Best chats first. Exact words count most; then other spellings, joined words and the same sound in Hindi or English letters. If no chat has all words, any word may match.</summary>
    public List<Chat> Search(string query, int limit = 60, string project = "") => Search(query, limit, project, out _);
    /// <param name="also">Other spellings that were searched too, to show to the person or the AI.</param>
    public List<Chat> Search(string query, int limit, string project, out List<string> also)
    {
        also = new(); var typed = Regex.Matches(Words.Clean(query), @"[\p{L}\p{N}\p{M}]+").Select(m => m.Value).Take(12).ToList();
        var words = typed.Distinct().ToList(); var useful = words.Where(w => !Stop.Contains(w)).ToList(); if (useful.Count > 0) words = useful;
        var near = new Dictionary<string, (double S, long Msg)>(); if (words.Count == 0) return project == "" ? List(limit: limit) : List("c.project=$p", limit, ("$p", project));
        using var c = Open(); var all = List(); var list = WordList(c, all); var score = new Dictionary<string, (double S, string Snip, long Id, string Match)>();
        static string Q(string w) => w.Length > 2 ? $"\"{w}\"*" : $"\"{w}\"";
        void Look(string match, double weight)
        {
            using var q = Cmd(c, @"SELECT m.chat, f.s, m.id, m.role FROM (SELECT rowid AS i,rank AS s FROM fts WHERE fts MATCH $q ORDER BY rank LIMIT " + (Limited ? 4000 : 400) + ") f JOIN msgs m ON m.id=f.i WHERE 1" + MayMsg("m.id") + " ORDER BY f.s LIMIT 400", ("$q", match)); using var r = q.ExecuteReader();
            while (r.Read())
            {
                var id = r.GetString(0); double s = -r.GetDouble(1) * (r.GetString(3) == "user" ? 1.25 : 1) * weight;
                // a chat that mentions the words often beats one lucky mention, with falling weight
                score[id] = score.TryGetValue(id, out var o) ? (Math.Max(o.S, s) + Math.Min(o.S, s) * 0.12, "", s > o.S ? r.GetInt64(2) : o.Id, s > o.S ? match : o.Match) : (s, "", r.GetInt64(2), match);
            }
        }
        var forms = words.ToDictionary(w => w, _ => new List<string>()); var joined = new List<(string A, string B, List<string> Forms)>();
        if (list != null)
        {
            foreach (var w in words) { forms[w] = list.Like(w); if (list.Split(w) is { } two) forms[w].Insert(0, two); }
            for (int i = 0; i + 1 < typed.Count; i++) if (typed[i].Length > 2 && list.Joined(typed[i], typed[i + 1]) is { Count: > 0 } l) joined.Add((typed[i], typed[i + 1], l));
        }
        Look(string.Join(" AND ", words.Select(Q)), 1);
        // "campus b": a lone letter says little, so the joined word counts more than the two apart
        foreach (var (a, b, l) in joined) Look(string.Join(" AND ", words.Where(w => w != a && w != b).Select(Q).Prepend("(" + string.Join(" OR ", l.Select(Q)) + ")")), Math.Min(a.Length, b.Length) < 3 ? 1.6 : 1.1);
        if (forms.Values.Any(f => f.Count > 0)) Look(string.Join(" AND ", words.Select(w => "(" + string.Join(" OR ", forms[w].Prepend(w).Select(Q)) + ")")), 0.8);
        if (score.Count < 5 && words.Count > 1) Look(string.Join(" OR ", words.SelectMany(w => forms[w].Prepend(w)).Select(Q)), 0.5);
        // chats about the same thing in other words. Gibberish is near to something too, so one real word is needed
        if (list != null && words.Any(w => list.Known(w) || forms[w].Count > 0) && MeaningHost.Near(this, query, 40) is { } alike)
            foreach (var x in alike) if (x.How > 0.32 && near.Count < 8) near[x.Chat] = (Math.Min(1, (x.How - 0.22) / 0.25), x.Msg);
        if (Limited) foreach (var (k, v) in near.ToList()) if (One(c, $"SELECT 1 FROM sec WHERE m=$m AND s IN {In}", ("$m", v.Msg)) == null) near.Remove(k);
        // locked texts are not in the word index, so they are opened and read one by one, only for a reader who may see them
        if (OpenPersonal)
        {
            using var q = Cmd(c, "SELECT chat,b FROM sealed WHERE k NOT LIKE 'title/%'"); using var r = q.ExecuteReader(); double best = score.Count == 0 ? 5 : score.Values.Max(v => v.S);
            while (r.Read()) { var t = Regex.Replace(Sections.Read((byte[])r[1]), @"\s+", " "); var low = Words.Clean(t); if (!words.All(low.Contains)) continue; int at = Math.Max(0, Math.Min(low.IndexOf(words[0], StringComparison.Ordinal), t.Length - 1) - 40); score[r.GetString(0)] = (best, First(t[at..], 160), 0, ""); }
        }
        also = joined.SelectMany(j => j.Forms).Concat(forms.Values.SelectMany(f => f)).Distinct().Take(5).ToList();

        double top = score.Count == 0 ? 5 : score.Values.Max(v => v.S); var res = new List<(Chat C, double S)>();
        bool historical = Regex.IsMatch(query, @"\b(?:jan|feb|mar|apr|may|jun|jul|aug|sep|oct|nov|dec|202\d|last\s+month|pichle|june|july|august)\b", RegexOptions.IgnoreCase);
        var bm25Ranks = score.OrderByDescending(kv => kv.Value.S).Select((kv, idx) => (kv.Key, idx + 1)).ToDictionary(x => x.Key, x => x.Item2);
        var vecRanks = near.OrderByDescending(kv => kv.Value.S).Select((kv, idx) => (kv.Key, idx + 1)).ToDictionary(x => x.Key, x => x.Item2);
        foreach (var ch in all)
        {
            var name = $"{ch.Title} {ch.Project} {ch.Member}".ToLowerInvariant(); var tight = name.Replace(" ", "");
            double hit = words.Sum(w => name.Contains(w) ? 1 : forms[w].Any(name.Contains) ? 0.8 : 0) / words.Count;
            if (joined.Any(j => j.Forms.Any(tight.Contains))) hit = Math.Max(hit, 1);
            bool body = score.TryGetValue(ch.Id, out var v);
            bool same = near.TryGetValue(ch.Id, out var nr); if (!body && !same && hit < 0.79) continue;
            if (project != "" && !ch.Project.Equals(project, StringComparison.OrdinalIgnoreCase)) continue;
            ch.Snippet = body ? v.Snip : same ? "Similar: " + First(One(c, "SELECT substr(text,1,300) FROM msgs WHERE id=$i", ("$i", nr.Msg)) as string ?? "", 180) : "";
            double recency = historical ? 1.0 : (1.0 + 0.20 * Math.Exp(-Math.Max(0, (DateTime.Now - ch.Updated).TotalDays) / 120.0));
            // Hybrid BM25 + semantic Reciprocal Rank Fusion boost so multi-word & paraphrases surface cleanly
            double rrf = (bm25Ranks.TryGetValue(ch.Id, out var br) ? 1.0 / (60.0 + br) : 0.0) + (vecRanks.TryGetValue(ch.Id, out var vr) ? 1.0 / (60.0 + vr) : 0.0);
            res.Add((ch, ((body ? v.S : 0) + top * 0.6 * hit + (ch.Source == "Notes" ? top * 0.12 : 0) + (same ? top * 0.45 * nr.S : 0) + top * 18.0 * rrf) * recency));
        }
        // the words around the hit are read only for the chats that are shown
        var top60 = res.OrderByDescending(x => x.S).Take(limit).Select(x => x.C).ToList();
        foreach (var ch in top60) if (score.TryGetValue(ch.Id, out var v) && v.Id > 0) ch.Snippet = Regex.Replace(One(c, "SELECT snippet(fts,0,'','','…',22) FROM fts WHERE fts MATCH $q AND rowid=$i", ("$q", v.Match), ("$i", v.Id)) as string ?? "", @"\s+", " ");
        return top60;
    }

    /// <summary>One word of a question with its other spellings. Rare words say more than common ones.</summary>
    public record Term(List<string> Forms, double Weight);
    // words that only shape a question; looking for them finds chats about nothing
    private static readonly HashSet<string> Asking = new("up next kab kaba whenever quantity amount kitni much coming upcoming get got now when which what who whose whom where why how many much did does do is are was were am will would can could should have has had tell show give find know about any all kab kya kaun kaunsa kaunsi kaise kyu kyun kahan kitna kitne kitni konsa konsi mera meri mere mujhe maine mai main hai hain tha thi the ho hoga hogi batao bata karo kar raha rahi rahe wala wali date day tarikh कब क्या कौन कौनसा कौनसी कौन सा कैसे क्यों कहाँ कहां कितना कितने कितनी मेरा मेरी मेरे मुझे मैंने मैं है हैं था थी थे हो होगा होगी बताओ बता करो कर रहा रही रहे का की के को में से पर और ये यह वो वह तारीख".Split(' '));
    public List<Term> Terms(string query)
    {
        var typed = Regex.Matches(Words.Clean(query), @"[\p{L}\p{N}\p{M}]+").Select(m => m.Value).Distinct().Take(16).ToList(); var useful = typed.Where(w => !Stop.Contains(w) && !Asking.Contains(w) && w.Length > 1).ToList(); if (useful.Count == 0) return new();
        using var c = Open(); var list = WordList(c, List()); return useful.Select(w => { var f = (list?.Like(w) ?? new()).Prepend(w).Distinct().Take(5).ToList(); int n = Convert.ToInt32(One(c, "SELECT COALESCE(SUM(n),0) FROM words WHERE w=$w", ("$w", w)) ?? 0); return new Term(f, Math.Max(0.4, Math.Log(30000.0 / (n + 5)))); }).ToList();
    }
    /// <summary>The same, for things that each have several names, like brother, bhai and भाई. Any of the names counts as the thing.</summary>
    public List<Term> Things(List<List<string>> things)
    {
        using var c = Open(); var list = WordList(c, List()); var o = new List<Term>();
        foreach (var t in things)
        {
            var names = t.SelectMany(x => Regex.Matches(Words.Clean(x), @"[\p{L}\p{N}\p{M}]+").Select(m => m.Value)).Where(w => w.Length > 1 && !Stop.Contains(w) && !Asking.Contains(w)).Distinct().Take(8).ToList(); if (names.Count == 0) continue;
            int n = names.Sum(w => Convert.ToInt32(One(c, "SELECT COALESCE(SUM(n),0) FROM words WHERE w=$w", ("$w", w)) ?? 0)); o.Add(new(names.SelectMany(w => (list?.Like(w) ?? new()).Take(2).Prepend(w)).Distinct().Take(12).ToList(), Math.Max(0.4, Math.Log(30000.0 / (n + 5)))));
        }
        return o;
    }
    /// <summary>The messages nearest in meaning, also when they use other words.</summary>
    public List<(string Chat, Msg M, double Near, int At)> Alike(string question, int limit)
    {
        var l = new List<(string, Msg, double, int)>(); if (MeaningHost.Near(this, question, limit, 3) is not { } near) return l; using var c = Open();
        foreach (var x in near.Where((x, i) => x.How > 0.3 || i < 6 && x.How > 0.1)) { using var q = Cmd(c, $"SELECT m.role,m.ts,m.text,m.k FROM msgs m WHERE m.id=$i{MayMsg("m.id")}", ("$i", x.Msg)); using var r = q.ExecuteReader(); if (r.Read()) l.Add((x.Chat, new(r.GetString(0), T(r.GetString(1)), r.GetString(2), r.GetString(3)), x.How, x.At)); }
        return l;
    }
    /// <summary>Single messages that hold the words of a question best, wherever they are.</summary>
    public List<(string Chat, Msg M)> Hits(List<Term> terms, int limit, bool ai = false)
    {
        var l = new List<(string, Msg)>(); if (terms.Count == 0) return l; using var c = Open(); static string Q(string w) => w.Length > 3 ? $"\"{w}\"*" : $"\"{w}\"";
        foreach (var how in new[] { " AND ", " OR " })
        {
            using var q = Cmd(c, $"SELECT m.chat,m.role,m.ts,m.text,m.k FROM (SELECT rowid AS i,rank AS s FROM fts WHERE fts MATCH $q ORDER BY rank LIMIT {(Limited ? 6000 : limit * 5)}) f JOIN msgs m ON m.id=f.i JOIN chats c ON c.id=m.chat WHERE ($ai OR m.role<>'ai') AND length(m.text)<=6100 AND c.pending=0{MayMsg("m.id")} ORDER BY f.s LIMIT {limit}", ("$q", string.Join(how, terms.Select(t => "(" + string.Join(" OR ", t.Forms.Select(Q)) + ")"))), ("$ai", ai));
            using (var r = q.ExecuteReader()) while (r.Read()) l.Add((r.GetString(0), new(r.GetString(1), T(r.GetString(2)), r.GetString(3), r.GetString(4)))); if (l.Count >= limit / 2 || terms.Count == 1) break;
        }
        return l.DistinctBy(x => x.Item2.Key).ToList();
    }
    /// <summary>In how many messages words with this beginning stand.</summary>
    public Dictionary<string, int> Uses(IEnumerable<string> starts) { using var c = Open(); return starts.Distinct().ToDictionary(w => w, w => Convert.ToInt32(One(c, w.Length > 3 ? "SELECT COALESCE(SUM(n),0) FROM words WHERE w>=$w AND w<$w||char(1114111)" : "SELECT COALESCE(SUM(n),0) FROM words WHERE w=$w", ("$w", w)) ?? 0)); }
    public record Passage(Chat Chat, Msg M, double Near);
    /// <summary>Messages that may answer a question, from the word index and by meaning. Long messages count too, and every reader gets only the parts it may see.</summary>
    public List<Passage> Passages(string question, List<Term> terms, string project, string source, int limit = 240)
    {
        var got = new Dictionary<string, Passage>(); if (terms.Count == 0) return new(); using var c = Open(); var guests = project == "" ? new HashSet<string>() : Guests(c, project); var chats = List("c.member=''", 1000000).Where(x => (project == "" || x.Project.Equals(project, StringComparison.OrdinalIgnoreCase) || guests.Contains(x.Id)) && (source == "" || x.Source.Equals(source, StringComparison.OrdinalIgnoreCase))).ToDictionary(x => x.Id);
        if (chats.Count == 0) return new(); static string Q(string w) => w.Length > 3 ? $"\"{w}\"*" : $"\"{w}\""; string Or(Term t) => "(" + string.Join(" OR ", t.Forms.Select(Q)) + ")";
        var strong = terms.OrderByDescending(t => t.Weight).ToList(); var asks = new List<string> { string.Join(" AND ", terms.Select(Or)) };
        // the rarest words in pairs find the answer when the question holds a word the answer does not
        for (int i = 0; i < Math.Min(4, strong.Count); i++) for (int j = i + 1; j < Math.Min(5, strong.Count); j++) asks.Add(Or(strong[i]) + " AND " + Or(strong[j]));
        if (strong.Count > 0) asks.Add(Or(strong[0])); asks.Add(string.Join(" OR ", terms.Select(Or)));
        bool narrow = project != "" || source != ""; string where = narrow ? $" AND m.chat IN (SELECT id FROM chats WHERE ($p='' OR project=$p COLLATE NOCASE{(guests.Count == 0 ? "" : " OR id IN (" + string.Join(',', guests.Select(g => "'" + g.Replace("'", "''") + "'")) + ")")}) AND ($s='' OR source=$s COLLATE NOCASE))" : "";
        foreach (var ask in asks.Distinct())
        {
            using var q = Cmd(c, $"SELECT m.chat,m.role,m.ts,m.text,m.k FROM (SELECT rowid AS i,rank AS s FROM fts WHERE fts MATCH $q ORDER BY rank LIMIT {(Limited || narrow ? 4000 : 400)}) f JOIN msgs m ON m.id=f.i WHERE m.text<>$l{where}{MayMsg("m.id")} ORDER BY f.s LIMIT 60", ("$q", ask), ("$l", Sections.Locked), ("$p", project), ("$s", source));
            using var r = q.ExecuteReader(); while (r.Read()) if (chats.TryGetValue(r.GetString(0), out var ch)) got.TryAdd(r.GetString(0) + r.GetString(4), new(ch, new(r.GetString(1), T(r.GetString(2)), r.GetString(3), r.GetString(4)), 0));
            if (got.Count >= limit) break;
        }
        foreach (var (id, m, near, _) in Alike(question, 40)) if (m.Text != Sections.Locked && chats.TryGetValue(id, out var ch)) got[id + m.Key] = new(ch, m, near);
        // locked texts are not in the word index; only a reader who may open them gets here
        if (OpenPersonal) foreach (var id in Locked(chats.Keys.ToList())) foreach (var m in Messages(id)) if (m.Text != Sections.Locked && terms.Any(t => t.Forms.Any(f => m.Text.Contains(f, StringComparison.OrdinalIgnoreCase)))) got.TryAdd(id + m.Key, new(chats[id], m, 0));
        return got.Values.ToList();
    }
    /// <summary>Chats of other projects in which the user names this one.</summary>
    private HashSet<string> Guests(SqliteConnection c, string project)
    {
        var w = Regex.Matches(project, @"[\p{L}\p{M}\p{N}]+").Select(m => m.Value).ToList(); var o = new HashSet<string>(); if (w.Count == 0 || string.Concat(w).Length < 4 || Topics.Is(project) || project == Unsorted) return o;
        using var q = Cmd(c, "SELECT DISTINCT m.chat FROM fts f JOIN msgs m ON m.id=f.rowid WHERE fts MATCH $q AND m.role='user' LIMIT 300", ("$q", $"\"{string.Join(' ', w)}\" OR \"{string.Concat(w)}\"")); using var r = q.ExecuteReader(); while (r.Read()) o.Add(r.GetString(0)); return o;
    }
    /// <summary>Joined and single facts that hold words of a question, best first, each with its day. What is said about the things they build stands apart from what is said about the person.</summary>
    public List<string> FactsAbout(List<Term> terms, int limit)
    {
        var l = new List<(double S, string Day, string T, bool Made)>(); using var c = Open();
        using var q = Cmd(c, $"SELECT day,text,1.3,project,b,s FROM story WHERE {(OpenPersonal ? "1" : "b IS NULL")}{(Limited ? $" AND s IN {In}" : "")} UNION ALL SELECT substr(c.updated,1,10),f.text,1.0,c.project,f.b,f.s FROM facts f JOIN chats c ON c.id=f.chat WHERE {(OpenPersonal ? "1" : "f.b IS NULL AND f.text<>''")}{(Limited ? $" AND f.s IN {In}" : "")} UNION ALL SELECT substr(valid_from,1,10),fact_text,1.25,project,NULL,section FROM kg_facts WHERE valid_to IS NULL AND invalidated_at IS NULL{(Limited ? $" AND section IN {In}" : "")}"); using var r = q.ExecuteReader();
        while (r.Read()) { var t = r.IsDBNull(4) ? r.GetString(1) : Sections.Read((byte[])r[4]); var p = r.GetString(3); var low = Words.Clean(t); double s = terms.Where(x => x.Forms.Any(f => Holds(low, f))).Sum(x => x.Weight); if (s > 0) l.Add((s * r.GetDouble(2), r.GetString(0), p == "" || Topics.Is(p) || t.Contains(p, StringComparison.OrdinalIgnoreCase) ? t : $"(project {p}) {t}", !Kin.IsMatch(t) && (r.GetString(5) == Sections.Technical || r.GetString(5) == Sections.Study && p != "" && !Topics.Is(p) || Making.IsMatch(t)))); }
        // a fact that shares only a small word with the question would be a distraction
        double top = l.Count == 0 ? 0 : l.Max(x => x.S); l.RemoveAll(x => x.S < top * 0.42);
        var best = l.OrderByDescending(x => x.S).ThenByDescending(x => x.Day).DistinctBy(x => x.T).ToList(); var own = best.Where(x => !x.Made).Take(limit * 2 / 3).ToList(); var made = best.Where(x => x.Made).Take(limit - own.Count).ToList();
        return own.Select(x => $"{x.Day} {x.T}").Concat(made.Count > 0 ? made.Select(x => $"{x.Day} {x.T}").Prepend(MadeHead) : Array.Empty<string>()).ToList();
    }
    /// <summary>Whether a text has a word that starts like this. A short word must stand alone: up is not in upload.</summary>
    public static bool Holds(string low, string w) { for (int i = 0; (i = low.IndexOf(w, i, StringComparison.Ordinal)) >= 0; i++) if ((i == 0 || !char.IsLetterOrDigit(low[i - 1])) && (w.Length > 3 || i + w.Length == low.Length || !char.IsLetter(low[i + w.Length]))) return true; return false; }
    private static readonly Regex Kin = new(@"\buser's (?:own )?(?:brother|sister|father|mother|parents?|family|wife|husband|friend|cousin|uncle|aunt|teacher|home|college|name|birthday|age|laptop|phone)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    public const string MadeHead = "About things they build, not about their own life:";
    private static readonly Regex Making = new(@"\b(?:build|develop|creat|design|launch|sell|market)(?:s|es|ing|ed)?\b.*\b(?:app|platform|website|site|portal|tool|game|product|project|video|database)|\b(?:app|platform|website|portal|database|product)(?:'s)?\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public void MoveChat(string id, string project)
    {
        using var c = Open(); Exec(c, "UPDATE chats SET project=$p, fixed=1 WHERE id=$i", ("$p", project.Trim()), ("$i", id));
    }

    /// <summary>Renames a project, or joins it into another one if that name exists. Remembered for new chats too.</summary>
    public void JoinProject(string from, string to)
    {
        to = to.Trim(); if (to == "" || from == to || Topics.Is(from)) return;
        var rules = Rules();
        var target = rules.FirstOrDefault(r => r.Name.Equals(to, StringComparison.OrdinalIgnoreCase));
        if (target == null) rules.Add(target = new ProjectRule { Name = to }); else to = target.Name;
        if (rules.FirstOrDefault(r => r.Name == from) is { } old && old != target)
        {
            target.Folders.AddRange(old.Folders); target.Words.AddRange(old.Words); target.Aliases.AddRange(old.Aliases);
            if (target.About == "") target.About = old.About;
            rules.Remove(old);
        }
        if (!target.Aliases.Contains(from)) target.Aliases.Add(from);
        SaveRules(rules);
        using var c = Open(); Exec(c, "UPDATE chats SET project=$t WHERE project=$f", ("$t", to), ("$f", from));
    }

    public List<ProjectRule> Rules() => ReadJson<List<ProjectRule>>("projects.json");
    public void SaveRules(List<ProjectRule> r) => AppPaths.SafeWrite(AppPaths.File("projects.json"), JsonSerializer.SerializeToUtf8Bytes(r, Json));
    public static AppSettings SettingsNow() => ReadJson<AppSettings>("settings.json");
    public AppSettings Settings() => ReadJson<AppSettings>("settings.json");
    public void SaveSettings(AppSettings s) => AppPaths.SafeWrite(AppPaths.File("settings.json"), JsonSerializer.SerializeToUtf8Bytes(s, Json));
    private static T ReadJson<T>(string name) where T : new()
    {
        var p = AppPaths.File(name); if (!File.Exists(p)) return new T();
        try { return JsonSerializer.Deserialize<T>(File.ReadAllText(p), Json) ?? new T(); }
        catch (JsonException e) { throw new InvalidOperationException($"{name} in the Pebbles data folder has a mistake in it: {e.Message}"); }
    }

    /// <summary>Written from the whole chat, so a reader gets it only when they may see the whole chat.</summary>
    public string? Summary(string chat) { using var c = Open(); if (Limited && One(c, $"SELECT 1 FROM msgs m LEFT JOIN sec s ON s.m=m.id WHERE m.chat=$i AND (s.s IS NULL OR s.s NOT IN {In}) LIMIT 1", ("$i", chat)) != null) return null; return One(c, "SELECT text FROM sums WHERE chat=$i", ("$i", chat)) as string; }
    public void SaveSummary(string chat, string text, string maker) { using var c = Open(); Exec(c, "INSERT OR REPLACE INTO sums VALUES($i,$t,$d,$m)", ("$i", chat), ("$t", Scrubber.Clean(text)), ("$d", D(DateTime.Now)), ("$m", maker)); }

    public string Me() => File.Exists(MePath) ? File.ReadAllText(MePath) : "";
    public void SaveMe(string text) => AppPaths.SafeWrite(MePath, Encoding.UTF8.GetBytes(text));

    /// <summary>Short profile for an AI: what the user wrote plus one line for each recent project.</summary>
    /// <param name="full">Gives the whole About text, however long it is.</param>
    public string Profile(bool full = false)
    {
        var me = Regex.Replace(Me().TrimStart('\uFEFF'), @"\A---.*?\n---\s*\n", "", RegexOptions.Singleline).Trim();
        if (Limited) me = Visible(me);
        if (me == "") me = Limited && Me().Trim() != "" ? "Nothing in the user's profile is open to this app." : "The user has not written a profile yet.";
        if (me.Length > 2600 && !full) me = me[..2600] + "\n[cut here; call get_profile with full=true for the rest]";
        var about = Rules().Where(r => May(r.About)).GroupBy(r => r.Name).ToDictionary(g => g.Key, g => g.First().About);
        var sb = new StringBuilder(Scrubber.Clean(me)).Append("\n\n## Recent projects\n");
        foreach (var p in Projects().Where(p => p.Name != "GitHub" && !Topics.Is(p.Name)).Take(8))
            sb.Append($"- {p.Name} ({p.Info}, last {p.Updated:yyyy-MM-dd})").AppendLine(about.TryGetValue(p.Name, out var a) && a != "" ? ": " + First(a, 110) : "");
        var story = new Story(this).Lines(Parts == null ? Sections.All.Where(s => s != Sections.Personal).ToList() : Parts.Where(Sections.All.Contains).ToList());
        if (story.Count > 0)
        {
            // the short text takes the first lines of every part, so no part is missing
            sb.AppendLine("\n## Learned from all chats"); foreach (var g in story.GroupBy(x => x.Part))
            {
                sb.AppendLine($"\n### {char.ToUpper(g.Key[0]) + g.Key[1..]}");
                var deduped = g.GroupBy(x => $"{x.Project}|{x.Text}".ToLowerInvariant()).Select(grp => grp.First()).ToList();
                var some = full ? deduped.Take(45).ToList() : g.Key == Sections.Technical ? deduped.GroupBy(x => x.Project).OrderByDescending(p => p.Max(x => x.Day)).Take(6).Select(p => p.First()).ToList() : deduped.Take(7).ToList();
                foreach (var x in some) sb.AppendLine($"- {(x.Project == "" || Topics.Is(x.Project) ? "" : x.Project + ": ")}{x.Text} ({x.Day})");
            }
            if (!full && story.Count > 20) sb.AppendLine("\n[more with full=true]");
        }
        else if (Facts(full ? 60 : 14) is { Count: > 0 } facts) sb.AppendLine("\n## Learned from chats").AppendJoin("\n", facts.Select(f => "- " + f)).AppendLine();
        if (Limited) sb.AppendLine($"\nThe user lets this app see: {(Parts!.Count == 0 ? "nothing" : string.Join(", ", Parts))}. Other parts are locked. They can change this in Pebbles, Settings.");
        return sb.ToString();
    }

    private static readonly Regex Manners = new(@"\b(?:talk|speak|reply|answer|prefer\w*|style|rules?|tone|language|do not|don't|avoid|likes?|always|never|instructions?)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    /// <summary>The lines of the profile that a limited app may read. How to talk to the user is for every app; a line that fits nowhere stays out.</summary>
    private string Visible(string me)
    {
        var o = new List<string>(); string head = "", part = Sections.Unsure; bool manners = false;
        foreach (var line in me.Split('\n').Select(l => l.TrimEnd()))
        {
            if (line.StartsWith('#')) { head = line; manners = Manners.IsMatch(line); part = Sections.Of(line); continue; }
            if (line.Trim() == "") continue; var s = Sections.Of(line, false, part);
            if (!(s == Sections.Unsure ? manners : Parts!.Contains(s) || manners && s == Sections.Technical)) continue;
            if (head != "") { o.Add("\n" + head); head = ""; } o.Add(line);
        }
        return string.Join("\n", o).Trim();
    }

    /// <summary>Short facts the local AI found in the chats, only from the parts this reader may see.</summary>
    public List<string> Facts(int limit)
    {
        using var c = Open(); using var q = Cmd(c, $"SELECT s,text,b FROM facts WHERE {(Limited ? $"s IN {In}" : "1")} ORDER BY at DESC LIMIT {limit}"); using var r = q.ExecuteReader(); var l = new List<string>();
        while (r.Read()) if (!r.IsDBNull(2)) { if (OpenPersonal) l.Add(Sections.Read((byte[])r[2])); } else l.Add(r.GetString(1)); return l.Distinct().ToList();
    }

    public static string First(string s, int n) { s = Regex.Replace(s, @"\s+", " ").Trim(); return s.Length <= n ? s : s[..n].TrimEnd() + "…"; }

    public record ScopeMatch(string Project, bool Ambiguous, List<(string Name, string Reason)> Candidates, string Reason);

    /// <summary>Resolves which project a query or working folder belongs to. Returns Ambiguous=true if two projects fit equally well.</summary>
    public ScopeMatch ResolveScope(string query, string explicitProject = "", string cwd = "")
    {
        var all = Projects().Where(p => p.Name != Unsorted && !Topics.Is(p.Name)).ToList();
        var rules = Rules();
        string? Exact(string s) => all.FirstOrDefault(p => p.Name.Equals(s.Trim(), StringComparison.OrdinalIgnoreCase))?.Name
            ?? rules.FirstOrDefault(r => r.Aliases.Any(a => a.Equals(s.Trim(), StringComparison.OrdinalIgnoreCase)))?.Name;

        if (!string.IsNullOrWhiteSpace(explicitProject))
        {
            if (Exact(explicitProject) is { } ex) return new(ex, false, new(), "explicit project");
            return new(explicitProject.Trim(), false, new(), "explicit project");
        }

        var hits = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!string.IsNullOrWhiteSpace(cwd))
        {
            var norm = Path.GetFullPath(cwd.Trim()).TrimEnd('\\', '/');
            foreach (var r in rules)
                if (r.Folders.Any(f => norm.Contains(f, StringComparison.OrdinalIgnoreCase)))
                    hits.TryAdd(r.Name, $"working folder matches '{norm}'");
            foreach (var p in ProjectScanner.ListProjects(this))
                if (norm.Equals(p.Root.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase) || norm.StartsWith(p.Root.TrimEnd('\\', '/') + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    hits.TryAdd(p.Name, $"codebase folder '{p.Root}'");
        }

        var qLow = query.ToLowerInvariant();
        foreach (var p in all)
        {
            if (p.Name.Length >= 3 && Regex.IsMatch(qLow, $@"(?<![a-z0-9]){Regex.Escape(p.Name.ToLowerInvariant())}(?![a-z0-9])"))
                hits[p.Name] = $"named '{p.Name}' in question";
        }
        foreach (var r in rules)
        {
            foreach (var al in r.Aliases.Where(a => a.Length >= 3))
                if (Regex.IsMatch(qLow, $@"(?<![a-z0-9]){Regex.Escape(al.ToLowerInvariant())}(?![a-z0-9])"))
                    hits.TryAdd(r.Name, $"matched alias '{al}'");
        }

        if (hits.Count == 1)
        {
            var kv = hits.First();
            return new(kv.Key, false, new(), kv.Value);
        }
        if (hits.Count > 1)
        {
            return new("", true, hits.Select(kv => (kv.Key, kv.Value)).ToList(), "multiple projects match");
        }
        return new("", false, new(), "");
    }

    /// <summary>Everything a new AI needs to continue a project, packed inside budgetTokens (default ~2,000 tokens).</summary>
    public string ProjectContext(string name, int budgetTokens = 2000, string cwd = "")
    {
        var all = Projects(); var rules = Rules();
        var hit = all.FirstOrDefault(p => p.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(p => rules.Any(r => r.Name == p.Name && r.Aliases.Concat(r.Words).Any(a => a.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase))))
            ?? all.FirstOrDefault(p => name.Trim().Length > 2 && p.Name.Contains(name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (hit == null) return $"No project called '{name}'. Projects: {string.Join(", ", all.Take(25).Select(p => p.Name))}";

        int maxChars = Math.Clamp(budgetTokens, 400, 12000) * 4;
        var chats = List("c.project=$p", 400, ("$p", hit.Name));
        var sb = new StringBuilder();
        var checkDir = !string.IsNullOrWhiteSpace(cwd) ? cwd : CodeMap.ResolveProject(this, hit.Name)?.Root ?? "";
        if (checkDir != "" && CodeGuard.CheckBeforeWork(this, checkDir) is { Stop: true } cg)
            sb.AppendLine(cg.FirstLine);
        sb.Append($"# {hit.Name}\n{hit.Info}, {(chats.Count > 0 ? chats.Min(c => c.Started).ToString("yyyy-MM-dd") : hit.Updated.ToString("yyyy-MM-dd"))} to {hit.Updated:yyyy-MM-dd}\n");

        var cp = CodeMap.ResolveProject(this, hit.Name);
        if (cp != null)
        {
            sb.AppendLine($"Current codebase: {cp.Root} ({cp.Kind}{(cp.Branch != "" ? ", branch " + cp.Branch : "")}, {cp.Files} files, {cp.Symbols} symbols).");
            // 5.3 Warn about wrong code (older branch or different/behind folder)
            if (!string.IsNullOrWhiteSpace(cwd))
            {
                var normCwd = Path.GetFullPath(cwd.Trim()).TrimEnd('\\', '/');
                var normRoot = Path.GetFullPath(cp.Root.Trim()).TrimEnd('\\', '/');
                if (!normCwd.Equals(normRoot, StringComparison.OrdinalIgnoreCase) && !normCwd.StartsWith(normRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    sb.AppendLine($"WARNING (wrong folder): You are in '{Scrubber.Clean(normCwd)}', but the active codebase for {hit.Name} is '{Scrubber.Clean(normRoot)}' (branch '{cp.Branch}').");
            }
        }

        if (rules.FirstOrDefault(r => r.Name == hit.Name)?.About is { Length: > 0 } ab && May(ab)) sb.AppendLine(Scrubber.Clean(ab));
        var core = KnowledgeGraph.GetCoreMemory(this, hit.Name);
        if (core.Count > 0)
        {
            sb.AppendLine("\n## Core memory");
            foreach (var b in core.Take(3)) sb.AppendLine($"- [{b.BlockKey}] {Scrubber.Clean(First(b.Content, 350))}");
        }

        var dirs = chats.Where(c => c.Cwd != "" && c.Member == "").GroupBy(c => c.Cwd).OrderByDescending(g => g.Count()).Take(3).Select(g => Scrubber.Clean(g.Key)).ToList();
        if (dirs.Count > 0) sb.AppendLine("Folders: " + string.Join(" | ", dirs));
        foreach (var m in chats.Where(c => c.Member != "").GroupBy(c => c.Member)) sb.AppendLine($"Teammate {m.Key}: {m.Count()} shared chats");

        var fps = ExecutionMap.Query(this, hit.Name, limit: 5).Where(f => f.Status == "applied").ToList();
        if (fps.Count > 0)
        {
            sb.AppendLine("\n## Last verified code work");
            foreach (var fp in fps) sb.AppendLine($"- [{fp.Timestamp}] {Scrubber.Clean(First(fp.DiffSummary != "" ? fp.DiffSummary : fp.ToolActionSummary, 160))}");
        }

        var notes = chats.Where(c => c.Source == "Notes").Take(8).ToList();
        if (notes.Count > 0) sb.AppendLine("\n## Decisions & Notes").AppendJoin("\n", notes.Select(n => $"- [{n.Id}] {First(n.Title, 70)}{(n.Member != "" ? " (by " + n.Member + ")" : "")}: {First(n.Summary, 130)}")).AppendLine();

        sb.AppendLine("\n## Latest chats");
        var omitted = new List<string>();
        foreach (var c in chats.Where(c => c.Source != "Notes"))
        {
            var last = Messages(c.Id).LastOrDefault(m => m.Role != "user")?.Text ?? "";
            var line = $"- [{c.Id}] {c.Updated:yyyy-MM-dd} {c.From}: {First(c.Title, 80)}\n  {(Summary(c.Id) is { } sum ? "Summary: " + First(sum, 400) : "Ended with: " + First(last, 220))}";
            if (sb.Length + line.Length + 180 > maxChars)
            {
                omitted.Add(c.Id);
                continue;
            }
            sb.AppendLine(line);
        }
        if (omitted.Count > 0)
            sb.AppendLine($"\nOmitted {omitted.Count} older chats to stay within ~{budgetTokens} tokens. Ask read_chat for ids: {string.Join(", ", omitted.Take(25))}");
        sb.AppendLine("\nUse search_chats for a topic and read_chat with an id for details.");
        return Scrubber.Clean(sb.ToString());
    }

    /// <summary>A new project, before any chat exists. New chats in its folder land in it by themselves.</summary>
    public string NewProject(string name, string about, string folder)
    {
        name = First(name, 60); if (name == "") throw new InvalidOperationException("Write a name for the project."); if (Topics.All.Any(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) || name.Equals(Unsorted, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Choose another name.");
        if (Projects().Any(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) throw new InvalidOperationException($"There is already a project called {name}. Choose it in the list.");
        about = Scrubber.Clean(about.Trim()); var rules = Rules(); var r = rules.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); if (r == null) rules.Add(r = new ProjectRule { Name = name }); name = r.Name; if (about != "") r.About = about;
        if (folder != "" && !r.Folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) r.Folders.Add(folder); SaveRules(rules);
        AddNote($"Project started: {name}{(about == "" ? "" : "\n" + about)}", name, false); return name;
    }

    public string AddNote(string text, string project, bool pending)
    {
        var id = "n" + AppPaths.Hash(Guid.NewGuid().ToString(), 9); var clean = Scrubber.Clean(text.Trim()); var now = D(DateTime.Now);
        var name = Projects().FirstOrDefault(p => p.Name.Equals(project.Trim(), StringComparison.OrdinalIgnoreCase))?.Name ?? (project.Trim() == "" ? Unsorted : First(project, 60));
        using var c = Open(); using var t = c.BeginTransaction();
        using (var q = Cmd(c, "INSERT INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,summary,pending) VALUES($i,'Notes',$i,$t,$p,1,'',$d,$d,1,$s,$w)",
            ("$i", id), ("$t", First(clean, 70)), ("$p", name), ("$d", now), ("$s", First(clean, 220)), ("$w", pending ? 1 : 0))) { q.Transaction = t; q.ExecuteNonQuery(); }
        // pending notes stay out of the word index until approved
        if (!pending) using (var q = Cmd(c, "INSERT INTO msgs(chat,role,ts,text,k) VALUES($i,'note',$d,$x,$i)", ("$i", id), ("$d", now), ("$x", clean))) { q.Transaction = t; q.ExecuteNonQuery(); }
        else using (var q = Cmd(c, "UPDATE chats SET session=$x WHERE id=$i", ("$i", id), ("$x", clean))) { q.Transaction = t; q.ExecuteNonQuery(); }
        t.Commit(); if (!pending) Sections.Update(this, c); return id;
    }
    public void Approve(string id, bool keep)
    {
        using var c = Open();
        if (!keep) { Exec(c, "DELETE FROM chats WHERE id=$i AND pending=1", ("$i", id)); return; }
        var text = One(c, "SELECT session FROM chats WHERE id=$i AND pending=1", ("$i", id)) as string; if (text == null) return;
        Exec(c, "INSERT OR IGNORE INTO msgs(chat,role,ts,text,k) VALUES($i,'note',$d,$x,$i); UPDATE chats SET pending=0, session=id WHERE id=$i", ("$i", id), ("$d", D(DateTime.Now)), ("$x", text)); Sections.Update(this, c);
    }

    // ---- Ask chatbot history ----
    public record AskSessionInfo(string Id, string Title, string Updated, int Turns, string Preview)
    {
        public string Meta => $"{Updated} · {Turns} {(Turns == 1 ? "turn" : "turns")}";
    }
    public record AskSavedSource(string Id, string Title, string Project, string From, DateTime At, string Why, int Sure);
    public record AskSavedTurn(string Q, string A, string From, bool IsWrite, List<AskSavedSource> Sources);

    public void SaveAskSession(string id, string title, List<AskSavedTurn> turns)
    {
        if (turns.Count == 0) return;
        var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        var json = System.Text.Json.JsonSerializer.Serialize(turns);
        using var c = Open();
        using var q = Cmd(c, "INSERT OR REPLACE INTO ask_sessions(id,title,updated,turns_json) VALUES($i,$t,$u,$j)", ("$i", id), ("$t", First(title, 70)), ("$u", now), ("$j", json));
        q.ExecuteNonQuery();
        var chatId = "ask:" + id;
        using var tx = c.BeginTransaction();
        using (var d1 = Cmd(c, "DELETE FROM msgs WHERE chat=$c", ("$c", chatId))) { d1.Transaction = tx; d1.ExecuteNonQuery(); }
        using (var uc = Cmd(c, "INSERT OR REPLACE INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n,member,summary,pending) VALUES($i,'Pebbles',$s,$t,'Pebbles',1,'',$u,$u,$n,'','',0)", ("$i", chatId), ("$s", id), ("$t", First(title, 70)), ("$u", now), ("$n", turns.Count * 2))) { uc.Transaction = tx; uc.ExecuteNonQuery(); }
        for (int k = 0; k < turns.Count; k++)
        {
            using var mu = Cmd(c, "INSERT OR IGNORE INTO msgs(chat,role,ts,text,k) VALUES($c,'user',$t,$x,$k)", ("$c", chatId), ("$t", now), ("$x", turns[k].Q), ("$k", $"{chatId}:{k}:u")); mu.Transaction = tx; mu.ExecuteNonQuery();
            if (turns[k].A != "") { using var ma = Cmd(c, "INSERT OR IGNORE INTO msgs(chat,role,ts,text,k) VALUES($c,'ai',$t,$x,$k)", ("$c", chatId), ("$t", now), ("$x", turns[k].A), ("$k", $"{chatId}:{k}:a")); ma.Transaction = tx; ma.ExecuteNonQuery(); }
        }
        tx.Commit();
    }

    public List<AskSessionInfo> ListAskSessions(int limit = 50)
    {
        var list = new List<AskSessionInfo>();
        using var c = Open();
        using var q = Cmd(c, "SELECT id,title,updated,turns_json FROM ask_sessions ORDER BY updated DESC LIMIT $n", ("$n", limit));
        using var r = q.ExecuteReader();
        while (r.Read())
        {
            var id = r.GetString(0); var title = r.GetString(1); var upd = r.GetString(2); var json = r.GetString(3);
            var turns = new List<AskSavedTurn>();
            try { turns = System.Text.Json.JsonSerializer.Deserialize<List<AskSavedTurn>>(json) ?? new(); } catch { }
            var preview = turns.LastOrDefault(t => t.A != "")?.A ?? turns.LastOrDefault()?.Q ?? "";
            if (DateTime.TryParse(upd, out var dt)) upd = dt.ToString("d MMM, HH:mm");
            list.Add(new(id, title, upd, turns.Count, First(preview, 130)));
        }
        return list;
    }

    public List<AskSavedTurn> LoadAskSession(string id)
    {
        using var c = Open();
        var json = One(c, "SELECT turns_json FROM ask_sessions WHERE id=$i", ("$i", id)) as string;
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return System.Text.Json.JsonSerializer.Deserialize<List<AskSavedTurn>>(json) ?? new(); } catch { return new(); }
    }

    public void DeleteAskSession(string id)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        using (var q1 = Cmd(c, "DELETE FROM ask_sessions WHERE id=$i", ("$i", id))) { q1.Transaction = tx; q1.ExecuteNonQuery(); }
        using (var q2 = Cmd(c, "DELETE FROM msgs WHERE chat=$c", ("$c", "ask:" + id))) { q2.Transaction = tx; q2.ExecuteNonQuery(); }
        using (var q3 = Cmd(c, "DELETE FROM chats WHERE id=$c", ("$c", "ask:" + id))) { q3.Transaction = tx; q3.ExecuteNonQuery(); }
        tx.Commit();
    }
}
