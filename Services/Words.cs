using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Pebbles.Services;

/// <summary>Every word used in the chats, so a search can forgive a wrong spelling, a missing space, or Hindi letters for an English name.</summary>
public class Words
{
    private static readonly Regex Word = new(@"(?<![\p{L}\p{M}\p{N}])\p{L}[\p{L}\p{M}\p{N}]{2,23}(?![\p{L}\p{M}\p{N}])", RegexOptions.Compiled);
    public static IEnumerable<string> Of(string text) => Word.Matches(Clean(text)).Select(m => m.Value).Where(w => w.Count(char.IsDigit) < 3);

    /// <summary>Lower case, one way of writing each letter. Text cut in the middle of an emoji is repaired first.</summary>
    public static string Clean(string s)
    {
        try { return s.Normalize().ToLowerInvariant(); } catch (ArgumentException) { }
        s = Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(s)); s = Regex.Replace(s, @"[\uFDD0-\uFDEF\uFFFE\uFFFF]", " ");
        try { return s.Normalize().ToLowerInvariant(); } catch (ArgumentException) { return s.ToLowerInvariant(); }
    }

    /// <summary>Adds the words of new messages to the list. Runs after each import; only the first time reads everything.</summary>
    public static void Update(SqliteConnection c)
    {
        while (true)
        {
            long from = Last(c), to = from; var n = new Dictionary<string, int>(); int rows = 0;
            using (var q = Brain.Cmd(c, "SELECT id,text FROM msgs WHERE id>$i ORDER BY id LIMIT 4000", ("$i", from))) using (var r = q.ExecuteReader())
                while (r.Read()) { rows++; to = r.GetInt64(0); foreach (var w in Of(r.GetString(1)).ToHashSet()) CollectionsMarshal.GetValueRefOrAddDefault(n, w, out _)++; }
            if (rows == 0) return;
            using var t = c.BeginTransaction(); using var u = Brain.Cmd(c, "INSERT INTO words VALUES($w,$n) ON CONFLICT(w) DO UPDATE SET n=n+excluded.n", ("$w", ""), ("$n", 0)); u.Transaction = t; u.Prepare();
            foreach (var (w, k) in n) { u.Parameters[0].Value = w; u.Parameters[1].Value = k; u.ExecuteNonQuery(); }
            using var m = Brain.Cmd(c, "INSERT OR REPLACE INTO marks VALUES('words',$i)", ("$i", to)); m.Transaction = t; m.ExecuteNonQuery(); t.Commit();
        }
    }
    public static long Last(SqliteConnection c) => Convert.ToInt64(Brain.One(c, "SELECT v FROM marks WHERE k='words'") ?? 0L);

    private readonly Dictionary<string, int> _n = new(); private readonly string[] _all; private readonly Dictionary<string, List<string>> _sound = new();
    public long Mark { get; }
    public Words(SqliteConnection c, IEnumerable<string> names)
    {
        Mark = Last(c); using (var q = Brain.Cmd(c, "SELECT w,n FROM words")) using (var r = q.ExecuteReader()) while (r.Read()) _n[r.GetString(0)] = r.GetInt32(1);
        foreach (var w in names.SelectMany(Of)) _n.TryAdd(w, 1);
        _all = _n.Keys.ToArray(); Array.Sort(_all, string.CompareOrdinal);
        foreach (var w in _all) { var s = Sound(w); if (s.Length < 3) continue; if (!_sound.TryGetValue(s, out var l)) _sound[s] = l = new(); l.Add(w); }
    }

    /// <summary>How often words that begin like this were used.</summary>
    /// <summary>True when some chat has a word that starts like this.</summary>
    public bool Known(string w) => Uses(w) > 0;
    private int Uses(string start)
    {
        int i = Array.BinarySearch(_all, start, StringComparer.Ordinal), n = 0; if (i < 0) i = ~i;
        for (; i < _all.Length && _all[i].StartsWith(start, StringComparison.Ordinal); i++) n += _n[_all[i]]; return n;
    }
    private static bool Hindi(string w) => w[0] is >= '\u0900' and <= '\u097f';

    /// <summary>Other spellings worth searching for this word, best first. Empty when the word is fine.</summary>
    public List<string> Like(string w)
    {
        var found = new Dictionary<string, double>(); int uses = Uses(w), len = w.Length; bool hindi = Hindi(w);
        if (_sound.TryGetValue(Sound(w), out var same))
        {
            // few consonants match too many words, so then the vowels must agree as well
            var spoken = Sound(w, true); int most = Sound(w).Length > 3 ? 3 : 1;
            foreach (var x in same)
            {
                if (x == w) continue;
                if (Hindi(x) != hindi) { int d = Far(spoken, Sound(x, true), most); if (d <= most) found[x] = Math.Log2(1 + _n[x]) + 3 - d; }
                else if (Better(x, uses) && Far(w, x, 3) <= 3) found[x] = Math.Log2(1 + _n[x]) + 2;
            }
        }
        if (len >= 4 && !w.Any(char.IsDigit))
        {
            int max = len >= 7 ? 2 : 1;
            foreach (var x in _all)
            {
                if (x.Length < len - max || Hindi(x) != hindi || x.StartsWith(w, StringComparison.Ordinal) || !Better(x, uses)) continue;
                int d = Far(w, x, max); if (d > max) continue; bool first = x[0] == w[0];
                if (!first && (len < 6 || d > 1)) continue;
                var s = Math.Log2(1 + _n[x]) - d * 3 - (first ? 0 : 2) - (x.Length > len + 1 ? 1.5 : 0); if (!found.TryGetValue(x, out var o) || s > o) found[x] = s;
            }
        }
        return found.OrderByDescending(x => x.Value).ThenBy(x => x.Key, StringComparer.Ordinal).Take(4).Select(x => x.Key).ToList();
    }
    // a misspelling may itself be in an old chat, so the other word must be much more common
    private bool Better(string x, int uses) => _n[x] >= Math.Max(1, uses * 5);

    /// <summary>"campus b" for CampusBee: two words that people also write as one.</summary>
    public List<string> Joined(string a, string b)
    {
        var w = a + b; if (w.Length < 5) return new(); if (Uses(w) > 0) return new() { w };
        return Like(w).Where(x => x.Length >= w.Length - 1).ToList();
    }
    /// <summary>"facedetection" for face detection: one word that people also write as two.</summary>
    public string? Split(string w)
    {
        int uses = Uses(w); if (w.Length < 7 || uses > 2) return null; string? best = null; int top = uses;
        for (int i = 3; i <= w.Length - 3; i++) { int n = Math.Min(_n.GetValueOrDefault(w[..i]), _n.GetValueOrDefault(w[i..])); if (n > top) { top = n; best = w[..i] + " " + w[i..]; } }
        return best;
    }

    /// <summary>Letters to change, add, drop or swap to get from the typed word to the other, or to its beginning when the typed word is long enough.</summary>
    private static int Far(string a, string b, int max)
    {
        int m = a.Length, n = Math.Min(b.Length, m + max); if (m > 30) return 99; Span<int> p2 = stackalloc int[n + 1], p = stackalloc int[n + 1], q = stackalloc int[n + 1];
        for (int j = 0; j <= n; j++) p[j] = j;
        for (int i = 1; i <= m; i++)
        {
            q[0] = i; int low = i;
            for (int j = 1; j <= n; j++)
            {
                int v = Math.Min(Math.Min(q[j - 1], p[j]) + 1, p[j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) v = Math.Min(v, p2[j - 2] + 1);
                q[j] = v; low = Math.Min(low, v);
            }
            if (low > max) return 99; p.CopyTo(p2); q.CopyTo(p);
        }
        int whole = b.Length <= m + max ? p[n] : 99; if (m < 6) return whole;
        int start = 99; for (int j = Math.Max(1, m - 1); j <= n; j++) start = Math.Min(start, p[j]); return Math.Min(whole, start <= 1 ? start : 99);
    }

    private static readonly Dictionary<char, char> Deva = "कkखkगgघgचcछcजjझjटtठtडdढdणnतtथtदdधdनnपpफfबbभbमnयyरrलlवvशsषsसsहhंnँnङnञn".Chunk(2).ToDictionary(x => x[0], x => x[1]);
    private static readonly Dictionary<char, char> Matra = "ाaिiीiुuूuेeैeोoौoॉoइiईiउuऊuएeऐeओoऔoआaअa".Chunk(2).ToDictionary(x => x[0], x => x[1]);
    /// <summary>The consonants as they sound, the same for both scripts: campus and कैंपस both give knps.</summary>
    public static string Sound(string w, bool vowels = false)
    {
        var s = new StringBuilder(); void Put(char c) { if (s.Length == 0 || s[^1] != c) s.Append(c); }
        if (Hindi(w))
        {
            for (int i = 0; i < w.Length; i++) if (Deva.TryGetValue(w[i], out var c)) Put(c); else if (i == 0 && w[i] is >= '\u0905' and <= '\u0914') Put('a'); else if (vowels && Matra.TryGetValue(w[i], out var v)) Put(v);
            return s.ToString();
        }
        for (int i = 0; i < w.Length; i++)
        {
            char c = w[i], next = i + 1 < w.Length ? w[i + 1] : ' ', last = i > 0 ? w[i - 1] : ' ';
            if (c is 'a' or 'e' or 'i' or 'o' or 'u') { if (vowels) Put(c); else if (i == 0) Put('a'); continue; }
            if ((c is 't' or 's') && string.CompareOrdinal(w, i + 1, "ion", 0, 3) == 0) { Put('s'); continue; } // detection, डिटेक्शन
            if (c == 'p' && next == 'h') { Put('f'); continue; }
            if (c == 'h' && (last is 's' or 'k' or 'g' or 'j' or 't' or 'd' or 'b' or 'c' or 'p')) continue;
            if ((c is 'y' or 'h') && next is not ('a' or 'e' or 'i' or 'o' or 'u')) continue;
            if (c == 'x') { Put('k'); Put('s'); continue; }
            Put(c switch { 'c' => next == 'h' && last != 's' ? 'c' : next is 'e' or 'i' or 'y' ? 's' : 'k', 'q' => 'k', 'w' => 'v', 'z' => 'j', 'm' => 'n', _ => c });
        }
        return s.ToString();
    }
}
