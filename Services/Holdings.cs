using System.Globalization;
using System.Text.RegularExpressions;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>What Pebbles has: which AI app, how many chats, from when to when, and which months are empty. Counted, never guessed by an AI.</summary>
public static class Holdings
{
    public record Row(string App, int Chats, int Messages, DateTime From, DateTime To, List<string> Gaps, string How)
    {
        public string Dates => From.Date == To.Date ? $"{From:d MMM yyyy}" : $"{From:d MMM yyyy} to {(To.Date == DateTime.Today ? "today" : To.ToString("d MMM yyyy", CultureInfo.InvariantCulture))}"; public string Counts => $"{Chats:N0} {(Chats == 1 ? "chat" : "chats")}, {Messages:N0} messages";
        public string GapText => Gaps.Count == 0 ? "" : "Nothing from " + string.Join(", ", Gaps); public string About => How + (Gaps.Count == 0 ? "" : ". " + GapText);
    }
    private static readonly Regex Place = new(@"[\\/]\.gemini[\\/](antigravity(?:-ide)?)[\\/](?:brain|conversations)[\\/]([0-9a-f-]{36})|[\\/]\.gemini[\\/](antigravity(?:-ide)?)[\\/][^\\/#]+#([0-9a-f-]{36})$|[\\/]\.claude[\\/]projects[\\/].*[\\/]([^\\/]+)\.jsonl$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex Session = new("[0-9a-f]{8}-[0-9a-f-]{27}", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>The app each chat really came from. Antigravity and its editor keep their chats in two folders, and Claude Code is not the Claude website.</summary>
    private static Dictionary<string, string> Origins(Microsoft.Data.Sqlite.SqliteConnection c, List<ChatPlaces.Place> added)
    {
        var o = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); using var q = Brain.Cmd(c, "SELECT path FROM files"); using var r = q.ExecuteReader();
        while (r.Read())
        {
            var path = r.GetString(0);
            if (added.FirstOrDefault(p => p.Kind == "claude" && path.StartsWith(p.Dir, StringComparison.OrdinalIgnoreCase)) != null) { if (path.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase)) o[System.IO.Path.GetFileNameWithoutExtension(path)] = "Claude Code"; continue; }
            if (added.FirstOrDefault(p => p.Kind == "antigravity" && path.StartsWith(p.Dir, StringComparison.OrdinalIgnoreCase)) is { } own) { if (Session.Match(path[own.Dir.Length..]) is { Success: true } n) o.TryAdd(n.Value, own.App); continue; }
            if (Place.Match(path) is { Success: true } m) { if (m.Groups[5].Success) o[m.Groups[5].Value] = "Claude Code"; else { var (dir, id) = m.Groups[1].Success ? (m.Groups[1].Value, m.Groups[2].Value) : (m.Groups[3].Value, m.Groups[4].Value); if (dir.EndsWith("-ide", StringComparison.OrdinalIgnoreCase)) o.TryAdd(id, "Antigravity IDE"); else o[id] = "Antigravity"; } }
        }
        return o;
    }
    private static string App(string source, string session, Dictionary<string, string> from) => from.TryGetValue(session, out var a) ? a : source == "Claude" ? "Claude website" : source == "Gemini" ? "Gemini website" : source;
    private static string Way(string app) => app switch { "Claude Code" or "Codex" or "Antigravity" or "Antigravity IDE" => "Read by itself from this PC", "Gemini website" or "ChatGPT" or "Claude website" => "From your export file and the browser extension", _ => "From the browser extension" };

    public static List<Row> All(Brain b)
    {
        using var c = b.Open(); var from = Origins(c, ChatPlaces.All(b)); var l = new List<(string App, int N, DateTime A, DateTime Z)>();
        using (var q = Brain.Cmd(c, "SELECT source,session,n,started,updated FROM chats WHERE member='' AND pending=0 AND n>0 AND source NOT IN ('Notes','GitHub','LinkedIn','Messages')")) using (var r = q.ExecuteReader()) while (r.Read()) if (Brain.Time(r.GetString(3), out var a) && Brain.Time(r.GetString(4), out var z)) l.Add((App(r.GetString(0), r.GetString(1), from), r.GetInt32(2), a, z));
        return l.GroupBy(x => x.App).Select(g => { var a = g.Min(x => x.A); var z = g.Max(x => x.Z); return new Row(g.Key, g.Count(), g.Sum(x => x.N), a, z, Gaps(g.Select(x => (x.A, x.Z)), a, z), Way(g.Key)); }).OrderByDescending(x => x.Messages).ToList();
    }
    private static List<string> Gaps(IEnumerable<(DateTime A, DateTime Z)> chats, DateTime from, DateTime to)
    {
        var has = new HashSet<int>(); foreach (var (a, z) in chats) for (int m = a.Year * 12 + a.Month; m <= z.Year * 12 + z.Month; m++) has.Add(m); var o = new List<string>(); static string N(int m) => new DateTime((m - 1) / 12, (m - 1) % 12 + 1, 1).ToString("MMM yyyy", CultureInfo.InvariantCulture);
        for (int m = from.Year * 12 + from.Month, end = to.Year * 12 + to.Month; m <= end; m++) if (!has.Contains(m)) { int s = m; while (m + 1 <= end && !has.Contains(m + 1)) m++; o.Add(s == m ? N(s) : $"{N(s)} to {N(m)}"); }
        return o;
    }
    public record Lang(string Name, int Projects, long Lines);
    /// <summary>Languages of the code in the person's own project folders.</summary>
    public static List<Lang> Languages(Brain b)
    {
        using var c = b.Open(); using var q = Brain.Cmd(c, "SELECT lang,COUNT(DISTINCT project_root),SUM(lines) FROM code_files GROUP BY lang"); using var r = q.ExecuteReader(); var l = new List<Lang>(); while (r.Read()) l.Add(new(r.GetString(0) switch { "js" => "JavaScript", "ts" => "TypeScript", "python" => "Python", "csharp" => "C#", "cpp" => "C++", "java" => "Java", "go" => "Go", "sql" => "SQL", "powershell" => "PowerShell", "kotlin" => "Kotlin", "rust" => "Rust", "xaml" => "XAML", var x => x.ToUpperInvariant() }, r.GetInt32(1), r.IsDBNull(2) ? 0 : r.GetInt64(2)));
        return l.Where(x => x.Lines > 100).OrderByDescending(x => x.Projects).ThenByDescending(x => x.Lines).ToList();
    }
    /// <summary>A few lines the local AI gets with every question, so it never says a chat is missing only because no note shows it.</summary>
    public static string Brief(Brain b) => string.Join("\n", All(b).Select(x => $"{x.App}: chats from {x.From:MMM yyyy} to {x.To:MMM yyyy}")) + (Languages(b) is { Count: > 0 } l ? $"\nCode in their project folders: {string.Join(", ", l.Take(6).Select(x => $"{x.Name} in {x.Projects}"))}" : "");

    // ---- questions about the data itself ----
    private const string L = @"(?<![\p{L}\p{M}])", R = @"(?![\p{L}\p{M}])";
    private static readonly Regex Data = new($@"{L}(?:chats?|conversations?|data|deta|history|histry|chaat|चैट[ोंस]*|डेटा|डाटा|हिस्ट्री){R}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Extent = new($@"{L}(?:kitn[aei]|how (?:many|much|old|far)|since when|kab (?:se|tak|ka|ki)|kaha+n? tak|puran[aei]|oldest|earliest|first|sabse pehl[aei]|(?:tumhare|tumhre|aapke|apke|tere|iske) (?:pa+s+|p)|do you (?:have|know)|have you|mil[aei]|mil ga?yi?|कितन[ाीे]|कब (?:से|तक)|कहाँ तक|पुरान[ाीे]|(?:तुम्हारे|आपके|इसके) पास|मिल[ाीे]?){R}", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Speech = new($@"{L}(?:coding|coa?ding|code|program\w*|कोडिंग|प्रोग्रामिंग).{{0,14}}(?:languages?|lang|langu\w+|bhasha|भाषा|लैंग्वेज){R}|{L}(?:which|kaun ?si|konsi|kis|कौन ?सी|किस) (?:programming |coding |code )?(?:languages?|भाषा|लैंग्वेज){R}.*(?:use|code|likh|यूज|लिख)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    // what is left after these words is a topic, and then the question is not about the data
    private static readonly Regex Filler = new($@"{L}(?:antigra?vi?ty|anti ?gra?vity|gemini|chat ?gpt|gpt|claude|cloude?|codex|browser|bowser|broser|website|web|site|app|apps|ide|ai|tool|2\.0|version|wal[aei]|ye|yeh|unme|usme|isme|inme|unki|uski|iski|tumhe|tumhare|tumhre|tumko|aapke|apke|info|information|total|sab|sabse|sari|saari|pura|poora|poori|puri|purani|kuch|batao|btao|btana|batana|bta|bata|na|to|h|hai|hain|or|aur|and|kya|se|tak|ka|ki|ke|kab|time|date|details?|save|saved|stored|store|have|got|you|there|from|with|find|found|nikal[aei]?|nikali|dikhao|pas|paas|pass|mili|mila|mile|gayi|gyi|gai|gaya|sahi|abhi|now|old|new|naya|nayi|first|last|oldest|earliest|newest|many|much|how|far|long|back|go|goes|since|when|is|are|do|does|the|your|all|every|pebbles|kitna|kitni|kitne|purana|purane|kaha|kahan|जेमिनी|जैमिनी|एंटीग्रेविटी|एंटी|ग्रेविटी|क्लाउड|क्लॉड|चैट|जीपीटी|कोडेक्स|ब्राउज़र|ब्राउजर|में|के|की|का|है|हैं|पास|तुम्हारे|आपके|इसके|कितना|कितनी|कितने|पुराना|पुरानी|पुराने|कब|से|तक|और|सब|सारी|सारा|इन्फॉर्मेशन|बताओ|मिली|मिला|वाला|वाली|उनमें|तुम्हें|क्या){R}|[\d.]+", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly (string Word, string App)[] Names = { (@"anti ?gra?vi?ty|एंटी ?ग्रेविटी", "Antigravity"), (@"gemini|ज[ेै]मिन[ीि]", "Gemini"), (@"chat ?gpt|\bgpt\b|जीपीटी", "ChatGPT"), (@"claude|\bcloude?\b|क्ल[ाॉ]?उ?ड", "Claude"), (@"codex|कोडेक्स", "Codex") };

    /// <summary>The answer when a question is about the data itself, or null. No AI is needed for it, so it is there at once and exact.</summary>
    public static string? Reply(Brain b, string q)
    {
        bool hindi = Regex.IsMatch(q, @"[\u0900-\u097F]"), hinglish = !hindi && Regex.IsMatch(q, $@"{L}(?:kya|hai|h|kab|kitn[aei]|mujhe|mere|meri|btao|batao|tumhare|puran[aei]|konsi|kaunsi|krta|karta|ka|ki){R}", RegexOptions.IgnoreCase); string T(string en, string hl, string hi) => hindi ? hi : hinglish ? hl : en;
        if (Speech.IsMatch(q) && Languages(b) is { Count: > 0 } langs)
        {
            var known = Languages(b).Take(6).ToList(); var top = known.Take(2).Select(x => x.Name).ToList(); var list = string.Join("\n", known.Select(x => T($"- {x.Name}: {x.Projects} {(x.Projects == 1 ? "project" : "projects")}, about {Round(x.Lines)} lines", $"- {x.Name}: {x.Projects} project, lagbhag {Round(x.Lines)} lines", $"- {x.Name}: {x.Projects} project, लगभग {Round(x.Lines)} lines")));
            return T($"Mostly {string.Join(" and ", top)}. Counted in your project folders on this PC:\n{list}", $"Sabse zyada {string.Join(" aur ", top)}. Ye aapke laptop ke project folders se gina hai:\n{list}", $"सबसे ज़्यादा {string.Join(" और ", top)}। यह आपके laptop के project folders से गिना है:\n{list}");
        }
        if (!Data.IsMatch(q) || !Extent.IsMatch(q)) return null; var rest = Regex.Matches(Filler.Replace(Data.Replace(Extent.Replace(q, " "), " "), " "), @"[\p{L}\p{M}]{3,}").Select(m => m.Value.ToLowerInvariant()).Where(w => b.Terms(w).Count > 0).ToList(); if (rest.Count > 0) return null;
        var rows = All(b); if (rows.Count == 0) return null; var app = Names.Where(n => Regex.IsMatch(q, n.Word, RegexOptions.IgnoreCase)).Select(n => n.App).ToList(); var show = app.Count == 0 ? rows : rows.Where(x => app.Any(a => x.App.StartsWith(a, StringComparison.Ordinal))).ToList();
        if (show.Count == 0) return T($"I have no {string.Join(" or ", app)} chats yet. Settings, Website chats shows how to add them.", $"{string.Join(" ya ", app)} ki koi chat abhi mere paas nahi hai. Settings, Website chats me jodne ka tarika hai.", $"{string.Join(" या ", app)} की कोई chat अभी मेरे पास नहीं है। Settings, Website chats में जोड़ने का तरीका है।");
        string D(DateTime d) => d.Date == DateTime.Today ? T("today", "aaj", "आज") : d.ToString("d MMM yyyy", CultureInfo.InvariantCulture); string Line(Row x) => T($"{x.App}: {x.Counts}, {(x.From.Date == x.To.Date ? "on " + D(x.From) : $"from {D(x.From)} to {D(x.To)}")}", $"{x.App}: {x.Counts}, {(x.From.Date == x.To.Date ? D(x.From) + " ko" : $"{D(x.From)} se {D(x.To)} tak")}", $"{x.App}: {x.Counts}, {(x.From.Date == x.To.Date ? D(x.From) + " को" : $"{D(x.From)} से {D(x.To)} तक")}") + (x.Gaps.Count > 0 ? T($". Nothing from {string.Join(", ", x.Gaps)}", $". Inme kuch nahi: {string.Join(", ", x.Gaps)}", $"। इनमें कुछ नहीं: {string.Join(", ", x.Gaps)}") : "");
        var s = show.Count == 1 ? T("Yes. ", "Haan. ", "हाँ। ") + Line(show[0]) + (hindi ? "।" : ".") : T("This is what I have:", "Mere paas itna data hai:", "मेरे पास इतना data है:") + "\n" + string.Join("\n", show.Select(x => "- " + Line(x)));
        if (app.Count > 0 && About(b, show.Select(x => x.App).ToHashSet()) is { Count: > 0 } about) s += "\n\n" + T("Most of it is about: ", "Sabse zyada baat in par hui: ", "सबसे ज़्यादा बात इन पर हुई: ") + string.Join(", ", about) + (hindi ? "।" : ".") + "\n" + T("Ask about one of them to hear more.", "Inme se kisi ek ke baare me poochiye to main detail bataunga.", "इनमें से किसी एक के बारे में पूछिए, मैं detail बताऊँगा।"); return s;
    }
    private static string Round(long n) => n >= 10000 ? $"{n / 1000:N0},000" : n >= 1000 ? $"{n / 100 * 100:N0}" : n.ToString();
    private static List<string> About(Brain b, HashSet<string> apps)
    {
        using var c = b.Open(); var from = Origins(c, ChatPlaces.All(b)); var n = new Dictionary<string, int>(); using var q = Brain.Cmd(c, "SELECT source,session,project FROM chats WHERE member='' AND pending=0 AND n>0"); using var r = q.ExecuteReader();
        while (r.Read()) if (r.GetString(2) != Brain.Unsorted && apps.Contains(App(r.GetString(0), r.GetString(1), from))) n[r.GetString(2)] = n.GetValueOrDefault(r.GetString(2)) + 1; return n.OrderByDescending(x => x.Value).Take(7).Select(x => $"{x.Key} ({x.Value:N0})").ToList();
    }
}
