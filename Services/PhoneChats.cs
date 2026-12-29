using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>
/// One chat can reach Pebbles three times: read from the phone's screen, shared from the phone, and saved by the browser or an export.
/// They are recognised by their own words and kept as one chat. The browser and the export are exact, so their text stays; the phone only
/// fills in what they do not have. Everything from the phone stays locked as Personal.
/// </summary>
internal static class PhoneChats
{
    /// <summary>Role is "" when the phone could not tell who wrote it.</summary>
    internal sealed class Item
    {
        public string Role = "", Text = "", Key = ""; public DateTime Ts; public long Id;
        private string? _n; public string N => _n ??= Letters(Text);
        private List<string>? _l; public List<string> Lines => _l ??= Text.Split('\n').Select(Letters).Where(x => x != "").ToList();
        public bool Phone => Key.StartsWith("usb/", StringComparison.Ordinal);
    }

    internal static string Letters(string s) { if (!s.IsNormalized()) s = s.Normalize(); var b = new StringBuilder(s.Length); foreach (var ch in s) if (ch < 128 ? char.IsAsciiLetterOrDigit(ch) : char.IsLetterOrDigit(ch) || char.GetUnicodeCategory(ch) is System.Globalization.UnicodeCategory.NonSpacingMark or System.Globalization.UnicodeCategory.SpacingCombiningMark && ch < 0xFE00) b.Append(char.ToLowerInvariant(ch)); return b.ToString(); }
    private const int Long = 25; // letters that make a line telling enough to recognise a chat by
    internal static string Web(string source) => source == "Claude" ? "Claude.ai" : source;

    // ---- what the phone sends ----

    /// <summary>roles has one letter for each line of the text: u the person, a the AI, - not known.</summary>
    internal static List<Item> Read(string text, string? roles, bool share)
    {
        text = text.Replace("\r", ""); if (share) return new() { new() { Text = text.Trim() } };
        var lines = text.Split('\n'); if (roles != null && roles.Length != lines.Length) roles = null;
        if (roles == null) return Clean(lines).Select(x => new Item { Text = x }).ToList();
        var l = new List<Item>(); var now = "";
        for (int i = 0; i < lines.Length; i++)
        {
            if (lines[i].Trim() == "") continue; var r = roles[i] switch { 'u' => "user", 'a' => "ai", _ => now }; now = r;
            if (l.Count > 0 && l[^1].Role == r) l[^1] = new() { Role = r, Text = l[^1].Text + "\n" + lines[i].Trim() }; else l.Add(new() { Role = r, Text = lines[i].Trim() });
        }
        foreach (var x in l) x.Text = string.Join("\n", Clean(x.Text.Split('\n')));
        return l;
    }
    /// <summary>While an answer is being written its beginning is seen many times. Only the longest one is kept.</summary>
    internal static List<string> Clean(IEnumerable<string> lines)
    {
        var l = lines.Select(x => x.Trim()).Where(x => x != "").Select(x => (T: x, N: Letters(x))).ToList(); var o = new List<string>();
        for (int i = 0; i < l.Count; i++)
        {
            var n = l[i].N; if (n.Length >= 6 && l.Where((x, k) => k != i && x.N.StartsWith(n, StringComparison.Ordinal) && (x.N.Length > n.Length || n.Length >= Long && k < i)).Any()) continue;
            o.Add(l[i].T);
        }
        return o;
    }

    // ---- is it the same chat ----

    /// <summary>How much of a is found in b, from 0 to 1.</summary>
    private static double Share(Item a, Item b)
    {
        if (a.N == "" || b.N == "") return 0; if (a.N == b.N) return 1;
        if (a.Role == "ai" && b.Role == "ai" && Math.Min(a.N.Length, b.N.Length) >= 8 && (a.N.StartsWith(b.N, StringComparison.Ordinal) || b.N.StartsWith(a.N, StringComparison.Ordinal))) return a.N.Length < b.N.Length ? 1 : 0.6;
        if (a.N.Length < Long) return a.Role == "" && a.N.Length >= 12 && b.N.Contains(a.N, StringComparison.Ordinal) ? 1 : 0;
        int all = 0, hit = 0; foreach (var x in a.Lines) { all += x.Length; if (b.N.Contains(x, StringComparison.Ordinal)) hit += x.Length; }
        return Math.Max((double)hit / Math.Max(1, all), b.N.Length >= Long && a.N.Contains(b.N, StringComparison.Ordinal) ? 0.6 : 0);
    }
    private static bool Same(Item p, Item e) => (p.Role == "" || e.Role == "note" || p.Role == e.Role) && Share(p, e) >= 0.6;

    /// <summary>For each part from the phone the message it belongs to, or -1. The order of both is kept.</summary>
    private static int[] Align(List<Item> p, List<Item> e)
    {
        int a = p.Count, b = e.Count; var f = new double[a + 1, b + 1]; var how = new byte[a + 1, b + 1]; var same = new bool[a + 1, b + 1];
        for (int i = 1; i <= a; i++) for (int j = 1; j <= b; j++)
        {
            f[i, j] = f[i, j - 1]; how[i, j] = 1; if (f[i - 1, j] > f[i, j]) { f[i, j] = f[i - 1, j]; how[i, j] = 2; }
            if (!Same(p[i - 1], e[j - 1])) continue; var w = 0.1 + Math.Min(p[i - 1].N.Length, 200) / 200.0;
            // several parts may lie in one message, so the message stays open for the next part
            double from = f[i - 1, j - 1]; bool stay = same[i - 1, j] && f[i - 1, j] >= from; if (stay) from = f[i - 1, j];
            if (from + w > f[i, j]) { f[i, j] = from + w; how[i, j] = (byte)(stay ? 4 : 3); same[i, j] = true; }
        }
        var m = Enumerable.Repeat(-1, a).ToArray();
        for (int i = a, j = b; i > 0 && j > 0;) switch (how[i, j]) { case 1: j--; break; case 2: i--; break; case 3: m[--i] = --j; break; default: m[--i] = j - 1; break; }
        return m;
    }

    /// <summary>0 when these are different chats, otherwise how sure it is.</summary>
    private static double Score(List<Item> p, List<Item> e, int[] m, bool share)
    {
        if (share) return m[0] >= 0 && p[0].N.Length >= Long && e.Any(x => Share(p[0], x) >= 0.95) ? 1000 + p[0].N.Length : 0;
        double all = 0, hit = 0; int anchors = 0, best = 0, clash = 0, answers = 0;
        for (int i = 0; i < p.Count; i++)
        {
            int n = p[i].N.Length; if (n < Long) continue; all += n;
            if (m[i] >= 0) { hit += n; anchors += p[i].Role == "" ? 1 : Math.Max(1, p[i].Lines.Count(x => x.Length >= Long)); best = Math.Max(best, n); if (p[i].Role == "ai") answers++; }
            // the same question with another answer is another chat
            else if (p[i].Role == "ai" && i > 0 && m[i - 1] >= 0 && m[i - 1] + 1 < e.Count && e[m[i - 1] + 1] is { Role: "ai" } other && other.N.Length >= Long && !m.Contains(m[i - 1] + 1)) clash++;
        }
        if (all == 0 || clash > answers) return 0; var known = p.All(x => x.Role != ""); var part = hit / all;
        // without names one line is enough only where one piece ends and the other goes on
        bool Joins() { var a = p.Where(x => x.N != "").ToList(); var b = e.SelectMany(x => x.Lines).ToList(); return b.Count > 0 && (b[^1] == a[0].N || a[^1].N == b[0]); }
        return anchors >= 2 && part >= 0.15 || known && anchors == 1 && best >= 60 && part >= 0.25 && clash == 0 || !known && anchors == 1 && best >= 40 && Joins() ? hit : 0;
    }

    // ---- reading and writing ----

    private static Item Row(SqliteDataReader r)
    {
        var text = r.GetString(4); if (text == Sections.Locked && !r.IsDBNull(6)) text = Sections.Read((byte[])r[6]);
        return new() { Id = r.GetInt64(0), Role = r.GetString(2), Ts = Brain.T(r.GetString(3)), Text = text, Key = r.GetString(5) };
    }
    private const string Cols = "SELECT m.id,m.chat,m.role,m.ts,m.text,m.k,s.b FROM msgs m LEFT JOIN sealed s ON s.k=m.k ";
    internal static List<Item> Load(SqliteConnection c, string chat) { var l = new List<Item>(); using var q = Brain.Cmd(c, Cols + "WHERE m.chat=$i ORDER BY m.ts,m.id", ("$i", chat)); using var r = q.ExecuteReader(); while (r.Read()) l.Add(Row(r)); return l; }

    private static List<string> Probes(List<Item> p) => p.SelectMany(x => x.Lines).Where(x => x.Length >= Long).Select(x => x[..Math.Min(40, x.Length)]).Distinct().Take(60).ToList();
    private static List<(string Chat, string N)> Words(SqliteConnection c, string source, string except, bool? recent)
    {
        var l = new List<(string, string)>(); using var q = Brain.Cmd(c, Cols + "JOIN chats h ON h.id=m.chat WHERE h.source IN ($a,$b) AND h.member='' AND h.id<>$x" + (recent == null ? "" : recent == true ? " AND h.updated>=$d" : " AND h.updated<$d"), ("$a", Web(source)), ("$b", "Phone " + source), ("$x", except), ("$d", Brain.D(DateTime.Now.AddDays(-4))));
        using var r = q.ExecuteReader(); while (r.Read()) l.Add((r.GetString(1), Row(r).N)); return l;
    }

    /// <summary>The chat these words already belong to, if there is one.</summary>
    private static (string Chat, List<Item> Items, int[] Map)? Find(SqliteConnection c, string source, List<Item> p, bool share, string except, List<(string Chat, string N)>? known = null)
    {
        var probes = Probes(p); if (probes.Count == 0) return null;
        // new chats first, because an old one is seldom opened again
        foreach (var words in known != null ? new[] { () => known } : new[] { () => Words(c, source, except, true), () => Words(c, source, except, false) })
        {
            var hits = new Dictionary<string, int>(); foreach (var (chat, n) in words()) { if (chat == except) continue; int k = probes.Count(x => n.Contains(x, StringComparison.Ordinal)); if (k > 0) hits[chat] = hits.GetValueOrDefault(chat) + k; }
            (string, List<Item>, int[])? best = null; double top = 0;
            foreach (var chat in hits.OrderByDescending(x => x.Value).Take(6).Select(x => x.Key)) { var e = Load(c, chat); if (e.Count == 0) continue; var m = Align(p, e); var s = Score(p, e, m, share); if (s > top) { top = s; best = (chat, e, m); } }
            if (best != null) return best;
        }
        return null;
    }

    private static int X(SqliteConnection c, SqliteTransaction t, string sql, params (string, object?)[] a) { using var q = Brain.Cmd(c, sql, a); q.Transaction = t; return q.ExecuteNonQuery(); }
    private static void Put(SqliteConnection c, SqliteTransaction t, string chat, string role, DateTime ts, string text, string key)
    {
        if (X(c, t, "INSERT OR IGNORE INTO msgs(chat,role,ts,text,k) VALUES($i,$r,$t,$l,$k)", ("$i", chat), ("$r", role == "" ? "note" : role), ("$t", Brain.D(ts)), ("$l", Sections.Locked), ("$k", key)) == 0) return;
        X(c, t, "INSERT OR REPLACE INTO sec SELECT id,chat,'personal','user' FROM msgs WHERE k=$k", ("$k", key)); X(c, t, "INSERT OR REPLACE INTO sealed VALUES($k,$i,$b)", ("$k", key), ("$i", chat), ("$b", Sections.Shut(text)));
    }
    private static void Drop(SqliteConnection c, SqliteTransaction t, string key) { foreach (var sql in new[] { "DELETE FROM sec WHERE m IN (SELECT id FROM msgs WHERE k=$k)", "DELETE FROM vecs WHERE m IN (SELECT id FROM msgs WHERE k=$k)", "DELETE FROM bits WHERE m IN (SELECT id FROM msgs WHERE k=$k)", "DELETE FROM sealed WHERE k=$k", "DELETE FROM msgs WHERE k=$k" }) X(c, t, sql, ("$k", key)); }
    private static void Count(SqliteConnection c, SqliteTransaction t, string chat) => X(c, t, "UPDATE chats SET n=(SELECT COUNT(*) FROM msgs WHERE chat=$i), updated=MAX(updated,(SELECT MAX(ts) FROM msgs WHERE chat=$i)) WHERE id=$i AND EXISTS(SELECT 1 FROM msgs WHERE chat=$i)", ("$i", chat));

    /// <summary>Adds only what the chat does not have yet, in its place. Returns how many messages came in or grew.</summary>
    private static int Merge(SqliteConnection c, SqliteTransaction t, string chat, List<Item> p, List<Item> e, int[] m, DateTime at)
    {
        int n = 0;
        // two pieces without names are woven line by line
        if (e.Count == 1 && e[0] is { Role: "note", Phone: true } one && p.All(x => x.Role == ""))
        {
            var text = string.Join("\n", Clean(Weave(one.Text.Split('\n').ToList(), p.SelectMany(x => x.Text.Split('\n')).ToList()))); if (Letters(text) == one.N) return 0;
            Drop(c, t, one.Key); Put(c, t, chat, "note", one.Ts, text, one.Key); return 1;
        }
        var all = e.ToList();
        for (int i = 0; i < p.Count;)
        {
            if (m[i] >= 0)
            {
                var old = e[m[i]];
                // two looks at one message: each may hold lines the other does not
                if (old.Phone && old.Role == p[i].Role && string.Join("\n", Clean(Weave(old.Text.Split('\n').ToList(), p[i].Text.Split('\n').ToList()))) is var text && Letters(text).Length > old.N.Length) { Drop(c, t, old.Key); Put(c, t, chat, old.Role, old.Ts, text, old.Key); n++; }
                i++; continue;
            }
            int z = i; while (z < p.Count && m[z] < 0) z++; var add = p.Skip(i).Take(z - i).Where(x => x.N != "").ToList();
            if (add.Count > 0 && add.All(x => x.Role == "")) add = new() { new() { Text = string.Join("\n", add.Select(x => x.Text)) } };
            var prev = i > 0 ? all.IndexOf(e[m[i - 1]]) : -1; var next = z < p.Count ? all.IndexOf(e[m[z]]) : -1;
            int pos = next >= 0 ? next : at >= all[^1].Ts ? all.Count : prev + 1; bool end = pos == all.Count;
            var when = end ? at : next >= 0 && pos == 0 ? all[0].Ts.AddSeconds(-add.Count) : all[pos - 1].Ts; int k = 0;
            foreach (var x in add) all.Insert(pos + k++, new() { Role = x.Role, Text = x.Text, Ts = pos == 0 && !end ? when.AddSeconds(k - 1) : when, Key = "" });
            i = z;
        }
        // rows are read by time and then by number, so a time moves on by a second where the order would be wrong
        DateTime last = DateTime.MinValue; long id = 0, fresh = long.MaxValue / 2;
        foreach (var x in all)
        {
            var mine = x.Key == "" ? fresh++ : x.Id; var ts = x.Ts < last ? last : x.Ts; if (ts == last && mine < id) ts = ts.AddSeconds(1);
            if (x.Key == "") { Put(c, t, chat, x.Role, ts, x.Text, $"usb/{chat}/{AppPaths.Hash(x.Role + x.N + Brain.D(ts), 16)}"); n++; } else if (ts != x.Ts) X(c, t, "UPDATE msgs SET ts=$t WHERE k=$k", ("$t", Brain.D(ts)), ("$k", x.Key));
            last = ts; id = mine;
        }
        Count(c, t, chat); return n;
    }

    /// <summary>The page shows the true order. New messages go where the page has them; what the page does not show stays behind the message it followed.</summary>
    internal static void Order(SqliteConnection c, string chat, List<string> page, HashSet<string> fresh)
    {
        var rows = Load(c, chat); var at = new Dictionary<string, int>(); foreach (var k in page) at.TryAdd(k, at.Count); var behind = new Dictionary<string, List<Item>> { [""] = new() }; var last = "";
        foreach (var x in rows) if (!at.ContainsKey(x.Key)) behind[last].Add(x); else if (!fresh.Contains(x.Key)) behind[last = x.Key] = new();
        var o = behind[""].ToList(); foreach (var x in rows.Where(x => at.ContainsKey(x.Key)).OrderBy(x => at[x.Key])) { o.Add(x); if (behind.TryGetValue(x.Key, out var more)) o.AddRange(more); }
        if (o.Select(x => x.Key).SequenceEqual(rows.Select(x => x.Key))) return;
        for (int i = o.Count - 2; i >= 0; i--) if (fresh.Contains(o[i].Key) && o[i + 1].Ts.Year > 1 && o[i].Ts > o[i + 1].Ts) o[i].Ts = o[i + 1].Ts;
        using var t = c.BeginTransaction(); DateTime was = DateTime.MinValue; long id = 0;
        foreach (var x in o) { var ts = x.Ts < was ? was : x.Ts; if (ts == was && x.Id < id) ts = ts.AddSeconds(1); X(c, t, "UPDATE msgs SET ts=$t WHERE k=$k AND ts<>$t", ("$t", Brain.D(ts)), ("$k", x.Key)); was = ts; id = x.Id; }
        t.Commit();
    }

    /// <summary>Two views of the same text, one after the other, as one. Lines seen in both are kept once.</summary>
    internal static List<string> Weave(List<string> a, List<string> b)
    {
        a = a.Where(x => x.Trim() != "").ToList(); b = b.Where(x => x.Trim() != "").ToList(); var x1 = a.Select(Letters).ToList(); var y1 = b.Select(Letters).ToList(); var f = new int[a.Count + 1, b.Count + 1];
        bool Eq(int i, int j) => x1[i] == y1[j] || x1[i].Length >= 6 && y1[j].Length >= 6 && (x1[i].StartsWith(y1[j], StringComparison.Ordinal) || y1[j].StartsWith(x1[i], StringComparison.Ordinal));
        for (int i = a.Count - 1; i >= 0; i--) for (int j = b.Count - 1; j >= 0; j--) f[i, j] = Math.Max(Math.Max(f[i + 1, j], f[i, j + 1]), Eq(i, j) ? f[i + 1, j + 1] + 1 : 0);
        var o = new List<string>(); int p = 0, q = 0;
        while (p < a.Count && q < b.Count) if (Eq(p, q) && f[p, q] == f[p + 1, q + 1] + 1) { o.Add(a[p].Length >= b[q].Length ? a[p] : b[q]); p++; q++; } else if (f[p + 1, q] >= f[p, q + 1]) o.Add(a[p++]); else o.Add(b[q++]);
        o.AddRange(a.Skip(p)); o.AddRange(b.Skip(q)); return o;
    }

    /// <summary>One packet from the phone. False when Pebbles has all of it already.</summary>
    internal static bool Accept(Brain brain, string source, string text, string? roles, bool share, DateTime at)
    {
        var id = AppPaths.Hash("Phone/" + source + "/" + text, 24); bool added = false; Exception? err = null;
        if (!AppPaths.Locked("import", 20_000, () => { try { added = Now(); } catch (Exception e) { err = e; } })) throw new InvalidOperationException("busy"); if (err != null) throw err; return added;
        bool Now()
        {
            using var c = brain.Open(); if (Brain.One(c, "SELECT 1 FROM chats WHERE id=$i UNION SELECT 1 FROM marks WHERE k='usb-seen/'||$i", ("$i", id)) != null) return false;
            var p = Read(text, roles, share); if (p.Count == 0) return false; var hit = Find(c, source, p, share, id); int n;
            using var t = c.BeginTransaction(); X(c, t, "INSERT OR IGNORE INTO marks VALUES('usb-seen/'||$i,1)", ("$i", id));
            if (hit is { } h) n = share ? 0 : Merge(c, t, h.Chat, p, h.Items, h.Map, at);
            else
            {
                if (p.All(x => x.Role == "")) p = new() { new() { Text = string.Join("\n", p.Select(x => x.Text)) } }; n = p.Count;
                X(c, t, "INSERT INTO chats(id,source,session,title,project,fixed,cwd,started,updated,n) VALUES($i,$s,$i,$l,'Phone',1,'',$t,$t,$n)", ("$i", id), ("$s", "Phone " + source), ("$l", Sections.LockedTitle), ("$t", Brain.D(at)), ("$n", n));
                for (int k = 0; k < p.Count; k++) Put(c, t, id, p[k].Role, at, p[k].Text, k == 0 ? "usb/" + id : $"usb/{id}/{k}");
                var ask = p.FirstOrDefault(x => x.Role == "user")?.Text; X(c, t, "INSERT OR REPLACE INTO sealed VALUES('title/'||$i,$i,$a)", ("$i", id), ("$a", Sections.Shut(ask != null ? Brain.First(Regex.Replace(ask, @"\s+", " "), 80) : source + " · " + at.ToString("yyyy-MM-dd HH:mm"))));
            }
            t.Commit(); return n > 0;
        }
    }

    /// <summary>After the browser or an export brought chats: the phone's copies of the same words go, and what only the phone has moves in.</summary>
    internal static void Settle(SqliteConnection c, IEnumerable<string> chats)
    {
        if (Brain.One(c, "SELECT 1 FROM msgs WHERE k>='usb/' AND k<'usb0' LIMIT 1") == null) return; // nothing ever came from a phone
        var phones = new Dictionary<string, List<(string Id, List<Item> P, List<string> Probes)>>();
        foreach (var chat in chats.ToList())
        {
            var e = Load(c, chat); if (e.Count == 0) continue; var exact = e.Where(x => !x.Phone).ToList();
            var gone = e.Where(x => x.Phone && (x.N.Length >= Long ? exact.Any(w => (x.Role == "note" || w.Role == x.Role) && Share(x, w) >= 0.95) : exact.Count(w => w.N == x.N && w.Role == x.Role) >= e.Count(w => w.Phone && w.N == x.N && w.Role == x.Role))).ToList();
            if (gone.Count > 0) { using var t = c.BeginTransaction(); foreach (var x in gone) Drop(c, t, x.Key); Count(c, t, chat); t.Commit(); }
            if (Brain.One(c, "SELECT source FROM chats WHERE id=$i", ("$i", chat)) is not string source || source.StartsWith("Phone ", StringComparison.Ordinal)) continue;
            if (!phones.TryGetValue(source, out var list)) { list = new(); foreach (var id in Ids(c, "Phone " + (source == "Claude.ai" ? "Claude" : source))) { var p = Parts(Load(c, id)); list.Add((id, p, Probes(p))); } phones[source] = list; }
            foreach (var x in list.ToList())
            {
                if (!x.Probes.Any(w => e.Any(y => y.N.Contains(w, StringComparison.Ordinal)))) continue; var m = Align(x.P, e);
                if (Score(x.P, e, m, false) > 0 || x.P.All(y => y.N.Length >= Long && e.Any(w => Share(y, w) >= 0.95))) { Move(c, x.Id, chat, x.P, e, m); list.Remove(x); e = Load(c, chat); }
            }
        }
    }
    private static List<string> Ids(SqliteConnection c, string source) { var l = new List<string>(); using var q = Brain.Cmd(c, "SELECT id FROM chats WHERE source=$s AND member='' ORDER BY started,id", ("$s", source)); using var r = q.ExecuteReader(); while (r.Read()) l.Add(r.GetString(0)); return l; }
    private static List<Item> Parts(List<Item> l) => l.SelectMany(x => x.Role == "note" ? Clean(x.Text.Split('\n')).Select(s => new Item { Text = s, Ts = x.Ts }) : new[] { x }).ToList();
    private static void Move(SqliteConnection c, string phone, string chat, List<Item> p, List<Item> e, int[] m)
    {
        using var t = c.BeginTransaction(); Merge(c, t, chat, p, e, m, p.Max(x => x.Ts));
        X(c, t, "INSERT OR IGNORE INTO marks SELECT 'usb-pin/'||$n,1 FROM marks WHERE k='usb-pin/'||$o; DELETE FROM marks WHERE k='usb-pin/'||$o; INSERT OR IGNORE INTO marks VALUES('usb-seen/'||$o,1)", ("$n", chat), ("$o", phone));
        X(c, t, "DELETE FROM sec WHERE chat=$o; DELETE FROM vecs WHERE chat=$o; DELETE FROM bits WHERE chat=$o; DELETE FROM sealed WHERE chat=$o; DELETE FROM msgs WHERE chat=$o; DELETE FROM chats WHERE id=$o", ("$o", phone)); t.Commit();
    }

    /// <summary>Pieces an earlier version saved one by one are joined once. No words are lost: what has no twin stays.</summary>
    internal static (int Before, int After) Tidy(Brain brain)
    {
        (int, int) o = (0, 0); Exception? err = null;
        AppPaths.Locked("import", 60_000, () => { try { o = Now(); } catch (Exception e) { err = e; } }); if (err != null) throw err; return o;
        (int, int) Now()
        {
            using var c = brain.Open(); var list = new List<(string Id, string Source)>();
            // the earlier version wrote "user" for everything, although it did not know who had said it
            if (Brain.One(c, "SELECT 1 FROM marks WHERE k='usb-tidy'") == null) Brain.Exec(c, "UPDATE msgs SET role='note' WHERE role='user' AND k='usb/'||chat AND (SELECT COUNT(*) FROM msgs x WHERE x.chat=msgs.chat)=1; INSERT OR REPLACE INTO marks VALUES('usb-tidy',1)"); using (var q = Brain.Cmd(c, "SELECT id,source FROM chats WHERE source LIKE 'Phone %' AND member='' ORDER BY started DESC,id")) using (var r = q.ExecuteReader()) while (r.Read()) list.Add((r.GetString(0), r.GetString(1)[6..]));
int left = list.Count; var known = new Dictionary<string, List<(string Chat, string N)>>();
            foreach (var (id, source) in list)
            {
                var p = Parts(Load(c, id)); if (p.Count == 0) continue; if (!known.TryGetValue(source, out var words)) known[source] = words = Words(c, source, "", null);
                if (Find(c, source, p, false, id, words) is not { } h) continue; Move(c, id, h.Chat, p, h.Items, h.Map); left--;
                words.RemoveAll(x => x.Chat == id || x.Chat == h.Chat); words.AddRange(Load(c, h.Chat).Select(x => (h.Chat, x.N)));
            }
            return (list.Count, left);
        }
    }
}
