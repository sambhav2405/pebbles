using System.Text.RegularExpressions;

namespace Pebbles.Services;

/// <summary>Incremental, zero-token local TF-IDF & extractive fact finder. Scans ALL chats once, then only new/updated chats.</summary>
public static class FactExtractor
{
    private static readonly (string Label, Regex Rx)[] TechPatterns =
    {
        ("C# / .NET", new(@"\b(c#|csharp|dotnet|\.net|wpf|winui|asp\.net)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("Python", new(@"\b(python|fastapi|flask|django|pytest|pandas|pytorch)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("TypeScript / JS", new(@"\b(typescript|javascript|node\.js|nodejs|npm|bun|vite)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("React / Next.js", new(@"\b(react|next\.js|nextjs|tailwind)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("Kotlin / Android", new(@"\b(kotlin|jetpack compose|android studio|gradle|apk|msix)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("Flutter / Dart", new(@"\b(flutter|dart|pubspec)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("SQL / SQLite", new(@"\b(sqlite|postgres|postgresql|mysql|sql|fts5)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("Cloudflare", new(@"\b(cloudflare|wrangler|workers|d1|r2)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("Firebase / Supabase", new(@"\b(firebase|firestore|supabase)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("Docker / Linux", new(@"\b(docker|nginx|linux|ubuntu|ssh|ci/cd|github actions)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("AI / MCP / ONNX", new(@"\b(mcp|onnx|llm|rag|embeddings|ollama|whisper)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("Game Dev (Godot/Unreal)", new(@"\b(godot|unreal|unity|gdscript)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("Java", new(@"\b(java|spring boot|maven)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("Go / Rust", new(@"\b(golang|rust|cargo)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("GATE / CS Core (DSA/OS/CN)", new(@"\b(gate|dsa|data structures|operating system|dbms|computer networks|bcd|ex-or|compiler)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("UPSC / RAS / EdTech", new(@"\b(upsc|ras|mcq|mains|omr|edtech|syllabus)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("AR / 3D / Computer Vision", new(@"\b(arcore|opencv|face recognition|face detection|three\.js|webgl)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
        ("Security / Auth", new(@"\b(oauth|jwt|encryption|dpapi|vault|security)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled)),
    };

    private static readonly Regex ActionVerb = new(@"\b(built|build|created|create|implemented|deployed|deploy|fixed|fix|integrated|launched|launch|published|designed|added|automated|migrated|optimized|shipped|बनाया|जोड़ा|लॉन्च|फिक्स)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex Noise = new(@"(https?://|[{}\[\]<>]{2,}|Traceback|Exception|FAILED\s+4\d\d|at\s+[A-Z]\w+\.\w+\(|\[hidden)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Incrementally indexes ALL chats into chat_facts. First run scans full history; later runs only process new/updated chats.</summary>
    public static void Sync(Brain b)
    {
        using var db = b.Open();
        var pending = new List<(string Id, string Updated, string Title, string Summary, string Text)>();
        using (var cmd = Brain.Cmd(db, @"
            SELECT c.id, c.updated, c.title, c.summary, COALESCE(GROUP_CONCAT(SUBSTR(m.text, 1, 350), ' '), '')
            FROM chats c
            LEFT JOIN msgs m ON m.chat = c.id AND m.role = 'user'
            WHERE c.pending = 0 AND c.member = '' AND c.source NOT IN ('Notes','GitHub','LinkedIn')
              AND NOT EXISTS (SELECT 1 FROM chat_facts f WHERE f.chat_id = c.id AND f.updated = c.updated)
            GROUP BY c.id"))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
                pending.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.IsDBNull(4) ? "" : r.GetString(4)));
        }

        if (pending.Count == 0) return;

        using var tx = db.BeginTransaction();
        foreach (var (id, updated, title, summary, text) in pending)
        {
            var combined = $"{title} {summary} {text}";
            var matched = new List<string>();
            foreach (var (label, rx) in TechPatterns)
                if (rx.IsMatch(combined)) matched.Add(label);

            var hl = PickBestSentence(summary, title);
            using var ins = Brain.Cmd(db, "INSERT OR REPLACE INTO chat_facts(chat_id, updated, techs, highlight) VALUES($i,$u,$t,$h)",
                ("$i", id), ("$u", updated), ("$t", string.Join("|", matched)), ("$h", hl));
            ins.Transaction = tx;
            ins.ExecuteNonQuery();
        }
        tx.Commit();
    }

    private static string PickBestSentence(string summary, string title)
    {
        string best = ""; int bestScore = -1;
        foreach (var raw in new[] { summary, title })
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            foreach (var sent in raw.Split(new[] { '\n', '.', '।' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var clean = Brain.First(sent, 130);
                if (clean.Length < 18 || Noise.IsMatch(clean)) continue;
                int score = 10 + (raw == summary ? 25 : 0) + (ActionVerb.IsMatch(clean) ? 20 : 0) + (clean.Length is >= 35 and <= 120 ? 10 : 0);
                if (score > bestScore) { bestScore = score; best = clean; }
            }
        }
        return best;
    }

    /// <summary>Returns tech & domain frequencies across 100% of chat history (from cached chat_facts).</summary>
    public static List<(string Tech, int Chats)> TopTech(Brain b, int limit = 16)
    {
        Sync(b);
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        using var db = b.Open();
        using var cmd = Brain.Cmd(db, "SELECT techs FROM chat_facts WHERE techs != ''");
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            foreach (var t in r.GetString(0).Split('|', StringSplitOptions.RemoveEmptyEntries))
                counts[t] = counts.GetValueOrDefault(t) + 1;
        }
        return counts.Where(kv => kv.Value >= 2).OrderByDescending(kv => kv.Value).Take(limit).Select(kv => (kv.Key, kv.Value)).ToList();
    }

    /// <summary>Extracts 2-3 clean, high-signal highlights for a project from cached chat_facts.</summary>
    public static List<string> ProjectHighlights(Brain b, string project, int maxItems = 3)
    {
        Sync(b);
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var may = b.Parts == null ? null : b.List("c.project=$p", 100000, ("$p", project)).Where(c => c.Summary != "").Select(c => c.Id).ToHashSet();
        using var db = b.Open();
        using var cmd = Brain.Cmd(db, @"
            SELECT f.highlight, c.id
            FROM chat_facts f
            JOIN chats c ON c.id = f.chat_id
            WHERE c.project = $p AND c.member = '' AND f.highlight != ''
            ORDER BY (c.summary != '') DESC, c.updated DESC
            LIMIT 200", ("$p", project));
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var h = r.GetString(0);
            if (may?.Contains(r.GetString(1)) != false && b.May(h) && seen.Add(h))
            {
                list.Add(h);
                if (list.Count >= maxItems) break;
            }
        }
        return list;
    }

    /// <summary>Finds notable themes from Unsorted chats (e.g. GATE prep, older standalone projects) so they aren't lost.</summary>
    public static List<string> UnsortedThemes(Brain b, int limit = 6)
    {
        Sync(b);
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using var db = b.Open();
        using var cmd = Brain.Cmd(db, $@"
            SELECT c.title, f.techs
            FROM chats c
            JOIN chat_facts f ON f.chat_id = c.id
            WHERE c.project IN ('{string.Join("','", Topics.All.Select(t => t.Name).Append(Brain.Unsorted))}') AND c.pending = 0 AND c.member = '' AND c.source != 'Notes' AND f.techs != ''
            ORDER BY LENGTH(f.techs) DESC, c.updated DESC
            LIMIT 40");
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var title = Brain.First(r.GetString(0), 75);
            if (title.Length < 12 || Noise.IsMatch(title) || !seen.Add(title)) continue;
            list.Add(title);
            if (list.Count >= limit) break;
        }
        return list;
    }

    /// <summary>Strips private AI-instruction sections from me.md when generating public CV/LinkedIn/GitHub text.</summary>
    public static string PublicMe(string raw, int maxChars)
    {
        var text = Regex.Replace(raw.TrimStart('\uFEFF'), @"\A---.*?\n---\s*\n", "", RegexOptions.Singleline).Trim();
        text = Regex.Replace(text, @"(?ms)^##\s*(How to talk to me|What I do not like|Rules)\b.*?(?=^##\s|\z)", "");
        text = Regex.Replace(text, @"\n{3,}", "\n\n").Trim();
        return text.Length <= maxChars ? text : text[..maxChars] + "…";
    }
}
