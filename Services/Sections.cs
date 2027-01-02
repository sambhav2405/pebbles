using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Pebbles.Services;

/// <summary>
/// Sorts every question, with the answers after it, into a part of life. Rules do it at once and without an AI; the local AI and the user can correct it.
/// What the rules are not sure about stays "unsure", and an AI app with limits does not get it.
/// </summary>
public static class Sections
{
    public const string Technical = "technical", Professional = "professional", Personal = "personal", Study = "study", Unsure = "unsure";
    public static readonly string[] All = { Technical, Professional, Study, Personal };
    /// <summary>What stands in the database in place of a locked text.</summary>
    public const string Locked = "[Personal, locked]", LockedTitle = "Personal chat";
    /// <summary>Goes up when the rules change, so old chats are sorted again. What the AI or the user decided stays.</summary>
    private const int Version = 3;

    private const RegexOptions O = RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string Me = @"(?:\b(?:my|mine|i|me|i'm|mera|meri|mere|mujhe|mujhko|main|hamare|hamari|apni)\b|मेरा|मेरी|मेरे|मुझे|मैं|हमारे|हमारी)";
    // these are about somebody's life whatever stands around them
    private static readonly Regex Life = new(@"\b(?:my|meri|mere|mera|hamare|hamari|our)\s+(?:own\s+|chhot[aie]\s+|bad[aie]\s+)?(?:mom|mum|mother|dad|father|parents?|brother|sister|wife|husband|girlfriend|boyfriend|gf|bf|son|daughter|uncle|aunt|cousin|family|mummy|papa|behen|bahan|bhaiya|didi|pati|patni|biwi|relationship|marriage|shaadi|shadi|birthday|health|aadhaa?r|pan card|passport|home address|ghar ka address|salary|loan|emi|bank account|diary)\b|\b(?:mummy|mumma)\b|\b(?:gharwal[eo]|ghar wal[eo])\b|(?:मेरे|मेरी|मेरा|हमारे|हमारी)\s+(?:मम्मी|पापा|माँ|मां|पिता|भाई|बहन|दीदी|भैया|परिवार|घरवाल|शादी|जन्मदिन|तबीयत|सेहत|सैलरी|लोन|आधार|डायरी)|मम्मी|घरवाल[ेोा]", O);
    // these only when the person speaks of themselves close by
    private static readonly Regex Body = new(@"\b(?:fever|bukhaa?r|headache|sar dard|sir dard|pet dard|stomach|doctor|hospital|medicine|dawai|dawa|pimples?|acne|hair ?fall|weight (?:loss|gain)|diet plan|anxiety|depress(?:ed|ion)|breakup|crush|insurance|rent|kundli|horoscope|train ticket|flight ticket|hotel room|haircut|beard)\b|बुखार|सिरदर्द|डॉक्टर|अस्पताल|दवाई|बीमार|तबीयत|कुंडली|किराया", O);
    private static readonly Regex Self = new(Me, O);
    private static readonly Regex Work = new(@"\b(?:linkedin|resume|c\.?v\.?|portfolio|internship|job|interview|hiring|recruiter|clients?|invoice|quotation|pitch|startup|co-?founder|business|marketing|freelanc\w*|proposal|investors?|funding|revenue|pricing|sales|naukri|cold email|cover letter|hackathon)\b|नौकरी|कंपनी|बिज़नेस|बिजनेस|क्लाइंट|लिंक्डइन|इंटरव्यू|रिज्यूमे", O);
    private static readonly Regex Learn = new(@"\b(?:exams?|gate|semester|sem|assignment|syllabus|homework|lecture notes|notes for|viva|mid ?term|sessional|college|university|professor|marks|padhai|explain (?:the )?concept|important questions|previous year|pyq|dsa|dbms|bcd|k-?map)\b|परीक्षा|कॉलेज|पढ़ाई|सिलेबस|सेमेस्टर", O);
    private static readonly Regex Tech = new(@"\b(?:code|app|apis?|bugs?|errors?|fix|deploy\w*|server|github|git|build|android|kotlin|java|python|react|node|npm|database|sql\w*|cloudflare|workers?|apk|install\w*|driver|gpu|cpu|ram|game|godot|unreal|unity|website|site|page|login|html|css|javascript|js|script|files?|folder|zip|path|models?|ai|llm|mcp|ui|ux|button|screen|docker|bot|telegram|firebase|supabase|backend|frontend|terminal|command|cmd|laptop|windows|chrome|extension|link|token|prompt|dashboard|engine|dataset|json|pdf|upload\w*|download\w*|update|feature|version|release|test\w*|crash|lag|video|animation|animate|shorts|youtube|reel|reels|thumbnail|banner|poster|brochure|logo|ffmpeg|tts|audio|render|studio|channel|voiceover)\b|कोड|ऐप|एप|सर्वर|वेबसाइट|साइट|गेम|फाइल|फ़ाइल|बग|लैपटॉप|डाटाबेस|डेटाबेस|इंस्टॉल|डाउनलोड|अपलोड|फीचर|मॉडल|लिंक|पेज|बटन|टोकन|गिटहब|अपडेट|एरर|फोल्डर|इंजन|स्क्रिप्ट|वीडियो|एनिमेशन|यूट्यूब|बैनर|पोस्टर|लोगो|रेंडर|थंबनेल|चैनल|[;{}]\s*$|</\w+>|^\s*(?:import|def|class|public|const|#include)\b", O | RegexOptions.Multiline);

    private static int Hits(Regex r, string s) { var h = new HashSet<string>(StringComparer.OrdinalIgnoreCase); for (var m = r.Match(s); m.Success && h.Count < 12; m = m.NextMatch()) h.Add(m.Value); return h.Count; }
    /// <param name="code">The chat ran in a code folder.</param><param name="before">Where the question before it went.</param>
    public static string Of(string text, bool code = false, string before = Unsure)
    {
        var s = text.Length > 3000 ? text[..3000] : text; int life = Hits(Life, s), tech = Hits(Tech, s), work = Hits(Work, s), learn = Hits(Learn, s);
        for (var m = Body.Match(s); m.Success; m = m.NextMatch()) { int a = Math.Max(0, m.Index - 45); if (Self.IsMatch(s.Substring(a, Math.Min(s.Length - a, m.Index - a + m.Length + 45)))) life++; }
        // somebody's life, with a lot of technical talk around it, may be an app about it: too close to call
        if (life > 0) return tech >= 4 && tech > life * 3 ? Unsure : Personal;
        // inside a project folder "invoice" or "cron job" is mostly a part of the program
        if (code && work + learn > 0 && (work + learn == 1 || tech >= work + learn)) return Technical;
        if (work > learn && work * 2 > tech) return Professional; if (learn > 0 && learn >= work && learn * 2 > tech) return Study;
        if (tech > 0) return tech > work + learn ? Technical : work > learn ? Professional : Study;
        // "yes, do that" belongs to what was said before
        if (s.Trim().Length < 160 && before != Unsure) return before;
        return code ? Technical : Unsure;
    }

    // a sign of somebody's own life, body, money or papers. One is enough to keep the lock
    private static readonly Regex Private = new(@"\b(?:famil\w*|mom|mum|mumm\w*|mother|dad|papa|father|parents?|brother|sister|bhai|bhaiya|behen|bahan|didi|wife|husband|girlfriend|boyfriend|gf|bf|son|daughter|uncle|aunt\w*|cousin|dost|friends?|marriage|shaadi|shadi|wedding|birthday|love|pyaar|crush|breakup|ladki|ladka|bank|debit|credit card|card number|upi|ifsc|loan|emi|salary|insurance|rent|aadhaa?r|pan (?:card|number)|passport|gst\w*|licen[cs]e|address|ghar|health|doctor|medicine|hospital|dawai|fever|skin|face|hair|body|weight|diet|selfie|bindi|saree|lehenga|my (?:photo|picture|name|age|life)|mera naam|meri (?:photo|umar|life)|whatsapp image|img_\d+|diary|password|otp|ticket|hotel|trip|kundli|god|mandir|pray\w*)\b|परिवार|फैमिली|मम्मी|पापा|माँ|मां|पिता|भाई|बहन|दीदी|भैया|दोस्त|पत्नी|पति|शादी|जन्मदिन|प्यार|लड़की|लड़का|बैंक|डेबिट|क्रेडिट|कार्ड|लोन|सैलरी|किराया|आधार|पैन|पासपोर्ट|घर|पता मेरा|सेहत|तबीयत|डॉक्टर|दवा|बुखार|चेहरा|फेस|बाल|तिल|बिंदी|साड़ी|मेरा नाम|मेरी फोटो|डायरी|पासवर्ड|मंदिर|भगवान", O);
    private static readonly Regex Attached = new(@"Attached \d+ files?\.[\s\S]*$|\d+ generated images?\.[\s\S]*$|https?://\S+|\S+\.(?:jpe?g|png|webp|heic|mp4|mov|pdf|docx?|zip)\b", O);
    private static readonly Regex Anywhere = new(@"\b(?:files?|page|link|image|video|ai|update|laptop|game|channel|button|screen|app|pdf|download\w*|upload\w*|site)\b|फाइल|फ़ाइल|वीडियो|लिंक|पेज|अपडेट|लैपटॉप|गेम|मॉडल|चैनल|ऐप|एप|डाउनलोड|अपलोड|साइट", O);
    /// <summary>True only when a text is plainly about building something and has no sign of private life. The local AI's "personal" is set aside for nothing less.</summary>
    public static string? SurelyWork(string text, bool code)
    {
        if (text.Length == 0 || text == Locked || Private.IsMatch(text)) return null; var s = Attached.Replace(text, " "); if (s.Length > 3000) s = s[..3000];
        if (Of(s, code) is not (Technical or Study) || Of(s, code) is not { } part) return null;
        int all = Hits(part == Study ? Learn : Tech, s), loose = Hits(Anywhere, s), real = all - Math.Min(all, loose);
        return real >= (code ? 1 : 2) || code && all >= 2 ? part : null;
    }

    public const string Table = @"
CREATE TABLE IF NOT EXISTS sec(m INTEGER PRIMARY KEY, chat TEXT, s TEXT, by TEXT);
CREATE INDEX IF NOT EXISTS sec_chat ON sec(chat,s);
CREATE TABLE IF NOT EXISTS sealed(k TEXT PRIMARY KEY, chat TEXT, b BLOB) WITHOUT ROWID;
CREATE TABLE IF NOT EXISTS facts(id INTEGER PRIMARY KEY, chat TEXT, s TEXT, text TEXT, b BLOB, at TEXT);
CREATE INDEX IF NOT EXISTS facts_chat ON facts(chat);
CREATE TABLE IF NOT EXISTS refined(chat TEXT PRIMARY KEY, upto INTEGER, at TEXT, maker TEXT);
CREATE TABLE IF NOT EXISTS reads(id INTEGER PRIMARY KEY, at TEXT, app TEXT, tool TEXT, what TEXT, n INTEGER);";

    /// <summary>A folder made for one thing. The home folder, the desktop and the like hold everything, so they say nothing.</summary>
    private static bool Folder(string cwd)
    {
        var d = cwd.Replace('/', '\\').TrimEnd('\\'); var home = AppPaths.Home.Replace('/', '\\').TrimEnd('\\'); var leaf = d[(d.LastIndexOf('\\') + 1)..].ToLowerInvariant();
        return d.Length > 3 && !d.Equals(home, StringComparison.OrdinalIgnoreCase) && leaf is not ("desktop" or "documents" or "downloads" or "onedrive" or "pictures" or "videos" or "temp" or "tmp" or "users");
    }

    /// <summary>Sorts what is new, or the given chats. Runs after every import, before anything else can read the new text.</summary>
    public static void Update(Brain b, SqliteConnection c)
    {
        if (Convert.ToInt32(Brain.One(c, "SELECT v FROM marks WHERE k='sec'") ?? 0) != Version) { Brain.Exec(c, "DELETE FROM sec WHERE by='rule' AND s<>'personal'"); }
        var chats = new List<(string Id, bool Code, string Fixed)>();
        // a chat the user placed by hand stays there; LinkedIn is work and GitHub is code whatever the words are
        using (var q = Brain.Cmd(c, "SELECT c.id, c.cwd<>'' AND EXISTS(SELECT 1 FROM repos r WHERE r.chat=c.id) OR c.source IN ('Claude','Codex') AND c.cwd<>'', c.cwd, COALESCE((SELECT s FROM sec s WHERE s.chat=c.id AND s.by='user' LIMIT 1), CASE c.source WHEN 'LinkedIn' THEN 'professional' WHEN 'GitHub' THEN 'technical' WHEN 'Messages' THEN 'technical' ELSE '' END) FROM chats c WHERE EXISTS(SELECT 1 FROM msgs m WHERE m.chat=c.id AND NOT EXISTS(SELECT 1 FROM sec s WHERE s.m=m.id))")) using (var r = q.ExecuteReader()) while (r.Read()) chats.Add((r.GetString(0), r.GetInt64(1) != 0 && Folder(r.GetString(2)), r.GetString(3)));
        foreach (var part in chats.Chunk(40))
        {
            using var t = c.BeginTransaction(); using var put = Brain.Cmd(c, "INSERT OR REPLACE INTO sec VALUES($m,$c,$s,$b)", ("$m", 0L), ("$c", ""), ("$s", ""), ("$b", "")); put.Transaction = t;
            foreach (var (id, code, hand) in part)
            {
                using var q = Brain.Cmd(c, "SELECT m.id,m.role,CASE WHEN m.role='ai' THEN '' ELSE substr(m.text,1,3000) END,COALESCE(s.s,'') FROM msgs m LEFT JOIN sec s ON s.m=m.id WHERE m.chat=$i ORDER BY m.ts,m.id", ("$i", id)); q.Transaction = t;
                var rows = new List<(long M, string Role, string Text, string S)>(); using (var r = q.ExecuteReader()) while (r.Read()) rows.Add((r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3)));
                string now = Unsure;
                string fallback = rows.FirstOrDefault(x => x.Role != "ai" && x.S is not ("" or Unsure or Personal)).S is { Length: > 0 } k0
                    ? k0
                    : rows.FirstOrDefault(x => x.S is not ("" or Unsure or Personal)).S is { Length: > 0 } k1 ? k1 : Unsure;
                foreach (var x in rows)
                {
                    if (x.S != "") { if (x.Role != "ai") now = x.S; continue; }
                    if (hand != "") now = hand; else if (x.Role != "ai") now = Of(x.Text, code, now);
                    var sec = x.Role == "ai" && hand == "" && now == Unsure ? fallback : now;
                    put.Parameters["$m"].Value = x.M; put.Parameters["$c"].Value = id; put.Parameters["$s"].Value = sec; put.Parameters["$b"].Value = hand != "" ? "user" : "rule"; put.ExecuteNonQuery();
                }
            }
            t.Commit();
        }
        Brain.Exec(c, $"INSERT OR REPLACE INTO marks VALUES('sec',{Version}); DELETE FROM sec WHERE m NOT IN (SELECT id FROM msgs); DELETE FROM sealed WHERE k NOT LIKE 'title/%' AND k NOT IN (SELECT k FROM msgs)");
        Brain.Exec(c, "PRAGMA secure_delete=ON"); Brain.Exec(c, Steps.Tidy); Seal(c);
    }

    /// <summary>The user's own choice for a whole chat. Nothing changes it later.</summary>
    public static void Set(Brain b, string chat, string section) { using var c = b.Open(); Brain.Exec(c, "INSERT OR REPLACE INTO sec SELECT id,chat,$s,'user' FROM msgs WHERE chat=$c", ("$s", section), ("$c", chat)); Brain.Exec(c, Steps.Tidy); if (section != Personal) Open(c, chat); Seal(c); }
    /// <summary>What a chat is mostly about, for showing it.</summary>
    public static string Mostly(Brain b, string chat) { using var c = b.Open(); return Brain.One(c, "SELECT s FROM sec WHERE chat=$c GROUP BY s ORDER BY COUNT(*) DESC LIMIT 1", ("$c", chat)) as string ?? Unsure; }
    public static Dictionary<string, int> Count(Brain b) { using var c = b.Open(); using var q = Brain.Cmd(c, "SELECT s.s,COUNT(*) FROM sec s JOIN msgs m ON m.id=s.m JOIN chats h ON h.id=m.chat WHERE m.role<>'ai' AND h.member='' GROUP BY 1"); using var r = q.ExecuteReader(); var d = new Dictionary<string, int>(); while (r.Read()) d[r.GetString(0)] = r.GetInt32(1); return d; }

    /// <summary>Re-evaluates AI 'personal' classifications that clearly match deterministic technical rules (with zero Life/Body personal signals) and unseals them safely.</summary>
    public static int UnsealFalsePositives(SqliteConnection c)
    {
        var fixes = new List<(long Id, string Chat, string Text, string RulePart)>();
        using (var q = Brain.Cmd(c, "SELECT m.id,m.chat,s2.b,EXISTS(SELECT 1 FROM repos r WHERE r.chat=m.chat) FROM msgs m JOIN sec s ON s.m=m.id JOIN sealed s2 ON s2.k=m.k WHERE s.by='ai' AND s.s='personal' AND m.role<>'ai'"))
        using (var r = q.ExecuteReader())
            while (r.Read())
            {
                try
                {
                    var plain = Read((byte[])r[2]);
                    if (SurelyWork(plain, r.GetInt64(3) != 0) is { } rule) fixes.Add((r.GetInt64(0), r.GetString(1), plain, rule));
                }
                catch { }
            }
        if (fixes.Count == 0) return 0;
        int restored = 0;
        foreach (var part in fixes.Chunk(100))
        {
            using var t = c.BeginTransaction();
            foreach (var f in part)
            {
                using (var q = Brain.Cmd(c, "UPDATE sec SET s=$s, by='rule' WHERE by='ai' AND chat=$c AND m>=$m AND m<COALESCE((SELECT MIN(id) FROM msgs WHERE chat=$c AND role<>'ai' AND id>$m),9223372036854775807)", ("$s", f.RulePart), ("$c", f.Chat), ("$m", f.Id)))
                { q.Transaction = t; q.ExecuteNonQuery(); }
            }
            var chatIds = part.Select(x => x.Chat).Distinct().ToList();
            foreach (var cid in chatIds)
            {
                var sealedRows = new List<(long Id, string Role, string Ts, string K, byte[] B)>();
                using (var q = Brain.Cmd(c, "SELECT m.id,m.role,m.ts,m.k,sl.b FROM msgs m JOIN sec s ON s.m=m.id JOIN sealed sl ON sl.k=m.k WHERE m.chat=$c AND s.s<>'personal'", ("$c", cid)))
                { q.Transaction = t; using var r = q.ExecuteReader(); while (r.Read()) sealedRows.Add((r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), (byte[])r[4])); }
                foreach (var sr in sealedRows)
                {
                    try
                    {
                        var plain = Read(sr.B);
                        using var u = Brain.Cmd(c, "CREATE TEMP TABLE IF NOT EXISTS back AS SELECT * FROM msgs WHERE 0; DELETE FROM back; INSERT INTO back SELECT * FROM msgs WHERE k=$k; DELETE FROM msgs WHERE k=$k; INSERT INTO msgs(id,chat,role,ts,text,k) SELECT id,chat,role,ts,$t,k FROM back; DELETE FROM sealed WHERE k=$k", ("$k", sr.K), ("$t", plain));
                        u.Transaction = t; u.ExecuteNonQuery(); restored++;
                    }
                    catch { }
                }
            }
            t.Commit();
        }
        return restored;
    }

    /// <summary>The lock on personal texts: encrypted for this user of the computer.</summary>
    private static readonly byte[] Salt = Encoding.UTF8.GetBytes("pebbles personal 1"); private static byte[]? _key; private static readonly object L = new();
    private static byte[] Key()
    {
        lock (L)
        {
            if (_key != null) return _key; var p = AppPaths.File("personal.key"); byte[]? k = null; Exception? err = null;
            if (!AppPaths.Locked("personal", 10000, () =>
            {
                try
                {
                    if (File.Exists(p)) k = ProtectedData.Unprotect(File.ReadAllBytes(p), Salt, DataProtectionScope.CurrentUser);
                    else { k = RandomNumberGenerator.GetBytes(32); AppPaths.SafeWrite(p, ProtectedData.Protect(k, Salt, DataProtectionScope.CurrentUser)); }
                }
                catch (Exception e) { err = e; }
            }) || k == null) throw new InvalidOperationException("The lock for personal chats could not be opened, so nothing was changed.", err);
            return _key = k;
        }
    }
    public static byte[] Shut(string text) { var n = RandomNumberGenerator.GetBytes(12); var plain = Encoding.UTF8.GetBytes(text); var o = new byte[28 + plain.Length]; n.CopyTo(o, 0); using var g = new AesGcm(Key(), 16); g.Encrypt(n, plain, o.AsSpan(28), o.AsSpan(12, 16)); return o; }
    public static string Read(byte[] b) { var o = new byte[b.Length - 28]; using var g = new AesGcm(Key(), 16); g.Decrypt(b.AsSpan(0, 12), b.AsSpan(28), b.AsSpan(12, 16), o); return Encoding.UTF8.GetString(o); }

    private static void Seal(SqliteConnection c)
    {
        Brain.Exec(c, "PRAGMA secure_delete=ON"); int n = 0;
        var rows = new List<(long Id, string Chat, string Role, string Ts, string Text, string K)>();
        using (var q = Brain.Cmd(c, "SELECT m.id,m.chat,m.role,m.ts,m.text,m.k FROM msgs m JOIN sec s ON s.m=m.id WHERE s.s='personal' AND m.text<>$l", ("$l", Locked))) using (var r = q.ExecuteReader()) while (r.Read()) rows.Add((r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetString(5)));
        foreach (var part in rows.Chunk(200))
        {
            using var t = c.BeginTransaction(); int X(string sql, params (string, object?)[] a) { using var q = Brain.Cmd(c, sql, a); q.Transaction = t; return q.ExecuteNonQuery(); }
            foreach (var x in part)
            {
                X("INSERT OR REPLACE INTO sealed VALUES($k,$c,$b)", ("$k", x.K), ("$c", x.Chat), ("$b", Shut(x.Text)));
                // taken out and put back, so the word index forgets the text too
                X("DELETE FROM msgs WHERE id=$i", ("$i", x.Id)); X("INSERT INTO msgs(id,chat,role,ts,text,k) VALUES($i,$c,$r,$t,$l,$k)", ("$i", x.Id), ("$c", x.Chat), ("$r", x.Role), ("$t", x.Ts), ("$l", Locked), ("$k", x.K)); X("DELETE FROM vecs WHERE chat=$c; " + Meaning.Forget, ("$c", x.Chat)); n++;
            }
            t.Commit();
        }
        // a title or a summary made from a personal message says too much as well
        var names = new List<(string Id, string Title, string Sum, string Long)>();
        using (var q = Brain.Cmd(c, "SELECT c.id,c.title,c.summary,COALESCE((SELECT text FROM sums u WHERE u.chat=c.id),'') FROM chats c WHERE (SELECT s.s FROM msgs m JOIN sec s ON s.m=m.id WHERE m.chat=c.id AND m.role<>'ai' ORDER BY m.ts,m.id LIMIT 1)='personal' AND c.title<>$t", ("$t", LockedTitle))) using (var r = q.ExecuteReader()) while (r.Read()) names.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3)));
        foreach (var x in names) { Brain.Exec(c, "INSERT OR REPLACE INTO sealed VALUES('title/'||$i,$i,$b); UPDATE chats SET title=$t, summary='' WHERE id=$i; DELETE FROM sums WHERE chat=$i; DELETE FROM chat_facts WHERE chat_id=$i", ("$i", x.Id), ("$t", LockedTitle), ("$b", Shut(x.Title))); n++; }
        Brain.Exec(c, "DELETE FROM sums WHERE chat IN (SELECT chat FROM sec WHERE s='personal'); UPDATE chats SET summary='' WHERE summary=$l", ("$l", Locked));
        // words that came from a text locked only now must not turn up as a spelling hint
        if (rows.Any(x => x.Id <= Words.Last(c))) Brain.Exec(c, "DELETE FROM words; DELETE FROM marks WHERE k='words'");
        if (n > 0) try { Brain.Exec(c, "INSERT INTO fts(fts) VALUES('optimize'); PRAGMA wal_checkpoint(TRUNCATE)"); } catch (SqliteException) { } // busy: the next import does it
    }
    private static void Open(SqliteConnection c, string chat)
    {
        var rows = new List<(string K, byte[] B)>(); using (var q = Brain.Cmd(c, "SELECT k,b FROM sealed WHERE chat=$c", ("$c", chat))) using (var r = q.ExecuteReader()) while (r.Read()) rows.Add((r.GetString(0), (byte[])r[1]));
        using var t = c.BeginTransaction();
        foreach (var (k, b) in rows)
        {
            var text = Read(b);
            using var q = k.StartsWith("title/") ? Brain.Cmd(c, "UPDATE chats SET title=$t WHERE id=$c", ("$t", text), ("$c", chat))
                : Brain.Cmd(c, "CREATE TEMP TABLE IF NOT EXISTS back AS SELECT * FROM msgs WHERE 0; DELETE FROM back; INSERT INTO back SELECT * FROM msgs WHERE k=$k; DELETE FROM msgs WHERE k=$k; INSERT INTO msgs(id,chat,role,ts,text,k) SELECT id,chat,role,ts,$t,k FROM back", ("$k", k), ("$t", text)); q.Transaction = t; q.ExecuteNonQuery();
        }
        using (var q = Brain.Cmd(c, "DELETE FROM sealed WHERE chat=$c", ("$c", chat))) { q.Transaction = t; q.ExecuteNonQuery(); } t.Commit();
    }
    /// <summary>The locked texts of a chat. Call only after the user has shown their Windows PIN, face or fingerprint.</summary>
    public static Dictionary<string, string> Unlocked(Brain b, string chat) { using var c = b.Open(); using var q = Brain.Cmd(c, "SELECT k,b FROM sealed WHERE chat=$c", ("$c", chat)); using var r = q.ExecuteReader(); var d = new Dictionary<string, string>(); while (r.Read()) d[r.GetString(0)] = Read((byte[])r[1]); return d; }
}

/// <summary>Which parts of the memory each AI app may see. A new app starts with technical only. Kept encrypted, so the list is not changed by just editing a file.</summary>
public static class Access
{
    private static readonly byte[] Salt = Encoding.UTF8.GetBytes("pebbles access 1"); private static string PathOf => AppPaths.File("access.dat");
    private static string ContactsPath => AppPaths.File("contacts-access.dat");
    private static string ProjectLocksPath => AppPaths.File("project-access.dat");
    public static readonly string[] Start = { Sections.Technical };
    public static Dictionary<string, List<string>> Load()
    {
        try { return File.Exists(PathOf) ? new(JsonSerializer.Deserialize<Dictionary<string, List<string>>>(ProtectedData.Unprotect(File.ReadAllBytes(PathOf), Salt, DataProtectionScope.CurrentUser))!, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase); }
        catch (Exception e) { Log.Write(e); return new(StringComparer.OrdinalIgnoreCase); } // damaged or changed: everybody is back to technical only
    }
    public static HashSet<string> Of(string app) => (Load().TryGetValue(app, out var l) ? l : Start.ToList()).Where(Sections.All.Contains).ToHashSet();
    public static void Set(string app, IEnumerable<string> parts) => AppPaths.Locked("access", 5000, () => { var d = Load(); d[app] = parts.Distinct().ToList(); AppPaths.SafeWrite(PathOf, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(d), Salt, DataProtectionScope.CurrentUser), false); });
    public static HashSet<string> ContactsApps()
    {
        try { return File.Exists(ContactsPath) ? new(JsonSerializer.Deserialize<List<string>>(ProtectedData.Unprotect(File.ReadAllBytes(ContactsPath), Salt, DataProtectionScope.CurrentUser))!, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase); }
        catch (Exception e) { Log.Write(e); return new(StringComparer.OrdinalIgnoreCase); }
    }
    public static bool ContactsAllowed(string app) => !string.IsNullOrWhiteSpace(app) && ContactsApps().Contains(app);
    public static void SetContacts(string app, bool allowed) => AppPaths.Locked("access", 5000, () => { var c = ContactsApps(); if (allowed) c.Add(app); else c.Remove(app); AppPaths.SafeWrite(ContactsPath, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(c.ToList()), Salt, DataProtectionScope.CurrentUser), false); });
    public static Dictionary<string, List<string>> LoadProjectLocks()
    {
        try { return File.Exists(ProjectLocksPath) ? new(JsonSerializer.Deserialize<Dictionary<string, List<string>>>(ProtectedData.Unprotect(File.ReadAllBytes(ProjectLocksPath), Salt, DataProtectionScope.CurrentUser))!, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase); }
        catch (Exception e) { Log.Write(e); return new(StringComparer.OrdinalIgnoreCase); }
    }
    public static HashSet<string> LockedProjects(string app) => !string.IsNullOrWhiteSpace(app) && LoadProjectLocks().TryGetValue(app, out var list) ? new(list, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase);
    public static void SetProjectLock(string app, string project, bool locked) => AppPaths.Locked("access", 5000, () =>
    {
        if (string.IsNullOrWhiteSpace(app) || string.IsNullOrWhiteSpace(project)) return;
        var d = LoadProjectLocks();
        var set = d.TryGetValue(app, out var cur) ? new HashSet<string>(cur, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase);
        if (locked) set.Add(project.Trim()); else set.Remove(project.Trim());
        if (set.Count == 0) d.Remove(app); else d[app] = set.OrderBy(x => x).ToList();
        AppPaths.SafeWrite(ProjectLocksPath, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(d), Salt, DataProtectionScope.CurrentUser), false);
    });
    /// <summary>Removes an app's saved permissions (Disconnect). If it connects again later, it starts with technical only.</summary>
    public static void Remove(string app) => AppPaths.Locked("access", 5000, () =>
    {
        var d = Load(); if (d.Remove(app)) AppPaths.SafeWrite(PathOf, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(d), Salt, DataProtectionScope.CurrentUser), false);
        var c = ContactsApps(); if (c.Remove(app)) AppPaths.SafeWrite(ContactsPath, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(c.ToList()), Salt, DataProtectionScope.CurrentUser), false);
        var pl = LoadProjectLocks(); if (pl.Remove(app)) AppPaths.SafeWrite(ProjectLocksPath, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(pl), Salt, DataProtectionScope.CurrentUser), false);
    });
    /// <summary>Lists an app that connected for the first time, so the user sees it in Settings.</summary>
    public static void Seen(string app) { if (!Load().ContainsKey(app)) Set(app, Start); }

    /// <summary>The name an app gives itself, in the words Pebbles uses.</summary>
    public static string Name(string client)
    {
        var s = client.Trim().ToLowerInvariant(); foreach (var (k, n) in new[] { ("claude-code", "Claude Code"), ("claude code", "Claude Code"), ("codex", "Codex"), ("antigravity", "Antigravity"), ("gemini", "Antigravity"), ("cursor", "Cursor"), ("claude", "Claude Desktop"), ("luna", "Luna") }) if (s.Contains(k)) return n;
        s = Regex.Replace(client, @"[^\p{L}\p{N} ._-]", "").Trim(); return s == "" ? "Other app" : s.Length > 40 ? s[..40] : s;
    }

    public record Row(DateTime At, string App, string Tool, string What, int Size) { public string When => At.Date == DateTime.Today ? At.ToString("HH:mm") : At.ToString("d MMM, HH:mm"); public string Line => App + (Tool switch { "get_profile" => " read your profile", "search_chats" => " searched chats", "read_chat" => " opened a chat", "get_project_context" or "get_project_dossier" => " read about a project", "find_chats_for_commit" => " looked up a commit", "review_public_profiles" => " read your public profiles", "save_note" => " saved a note", "scan_projects" => " listed your projects", "get_repo_map" => " read a code map", "find_symbol" or "search_code" => " searched code", "read_code_slice" => " read part of a code file", _ => " used " + Tool }) + (What == "" ? "" : ": " + What); }
    public record Telemetry(int Calls, long TokensReturned, long EstimatedRawTokens, double SavedPct, List<(string Tool, int Count, long AvgTok)> TopTools);
    public static Telemetry Stats(Brain b)
    {
        using var c = b.Open();
        using var q = Brain.Cmd(c, "SELECT tool, COUNT(*), SUM(MAX(0, n)) FROM reads GROUP BY tool ORDER BY 2 DESC LIMIT 12");
        using var r = q.ExecuteReader();
        int totalCalls = 0; long charsOut = 0;
        var tops = new List<(string, int, long)>();
        while (r.Read())
        {
            var tool = r.GetString(0); int cnt = r.GetInt32(1); long ch = r.GetInt64(2);
            totalCalls += cnt; charsOut += ch;
            tops.Add((tool, cnt, Math.Max(1, ch / Math.Max(1, cnt) / 4)));
        }
        long tokOut = charsOut / 4;
        long rawBaseline = Math.Max(tokOut, (long)totalCalls * 45000L);
        double pct = totalCalls == 0 || rawBaseline == 0 ? 0.0 : Math.Clamp((1.0 - (double)tokOut / rawBaseline) * 100.0, 0.0, 99.9);
        return new(totalCalls, tokOut, rawBaseline, pct, tops);
    }
    public static void Note(Brain b, string app, string tool, string what, int size) { try { using var c = b.Open(); Brain.Exec(c, "INSERT INTO reads(at,app,tool,what,n) VALUES($a,$p,$t,$w,$n); DELETE FROM reads WHERE id<=(SELECT MAX(id) FROM reads)-3000", ("$a", Brain.D(DateTime.Now)), ("$p", app), ("$t", tool), ("$w", Sections.Of(what) == Sections.Personal ? "personal words, not written down" : Brain.First(Scrubber.Clean(what), 120)), ("$n", size)); } catch (Exception e) { Log.Write(e); } }
    public static List<Row> Reads(Brain b, int limit = 60) { using var c = b.Open(); using var q = Brain.Cmd(c, $"SELECT at,app,tool,what,n FROM reads ORDER BY id DESC LIMIT {limit}"); using var r = q.ExecuteReader(); var l = new List<Row>(); while (r.Read()) l.Add(new(Brain.Time(r.GetString(0), out var t) ? t : default, r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4))); return l; }
}
