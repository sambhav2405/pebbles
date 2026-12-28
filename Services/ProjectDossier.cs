using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>Builds a complete, shareable, fact-grounded Project Dossier: duration, tokens, Git files created/edited, tech stack, and problems solved.</summary>
public static class ProjectDossier
{
    public record Stats(
        string Project,
        DateTime FirstChat,
        DateTime LastChat,
        int CalendarDays,
        int ActiveDays,
        int Chats,
        int Messages,
        long EstimatedTokens,
        int Commits,
        int FilesCreated,
        int FilesEdited,
        int LinesAdded,
        int LinesDeleted,
        string CodeRoot,
        string TechStack,
        int CodeFiles,
        int CodeSymbols);

    public static Stats Gather(Brain b, string project)
    {
        var chats = b.List("c.project=$p AND c.member=''", 100000, ("$p", project));
        var validStarts = chats.Where(c => c.Started.Year > 2000).Select(c => c.Started).ToList();
        var validEnds = chats.Where(c => c.Updated.Year > 2000).Select(c => c.Updated).ToList();
        var first = validStarts.Count > 0 ? validStarts.Min() : DateTime.Today;
        var last = validEnds.Count > 0 ? validEnds.Max() : DateTime.Today;
        int calDays = Math.Max(1, (last.Date - first.Date).Days + 1);

        long totalChars = 0;
        int totalMsgs = 0;
        var activeDates = new HashSet<DateTime>();
        using (var db = b.Open())
        using (var cmd = Brain.Cmd(db, @"
            SELECT m.ts, LENGTH(m.text)
            FROM msgs m
            JOIN chats c ON c.id = m.chat
            WHERE c.project = $p AND c.member = ''", ("$p", project)))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                totalMsgs++;
                totalChars += r.IsDBNull(1) ? 0 : r.GetInt64(1);
                if (Brain.Time(r.GetString(0), out var dt) && dt.Year > 2000)
                    activeDates.Add(dt.Date);
            }
        }
        long estTokens = totalChars / 4;

        var cp = CodeMap.ResolveProject(b, project);
        string root = cp?.Root ?? chats.Where(c => Directory.Exists(c.Cwd)).Select(c => Importer.Repo(c.Cwd) is { Length: > 0 } rp ? rp : c.Cwd).FirstOrDefault() ?? "";
        if (root != "" && !AppPaths.IsTest)
        {
            var guard = CodeGuard.CheckBeforeWork(b, root);
            if (guard.Stop && !string.IsNullOrWhiteSpace(guard.NewestFolder) && Directory.Exists(guard.NewestFolder))
            {
                root = guard.NewestFolder;
                cp = CodeMap.ResolveProject(b, root) ?? cp;
            }
        }
        var (commits, created, edited, added, deleted) = root != "" && Directory.Exists(Path.Combine(root, ".git"))
            ? GitStats(root)
            : (0, 0, 0, 0, 0);

        return new Stats(
            project, first, last, calDays, Math.Max(activeDates.Count, chats.Count > 0 ? 1 : 0),
            chats.Count, totalMsgs, estTokens, commits, created, edited, added, deleted,
            root, cp?.Kind ?? "", cp?.Files ?? 0, cp?.Symbols ?? 0);
    }

    private static (int Commits, int Created, int Edited, int Added, int Deleted) GitStats(string root)
    {
        try
        {
            var i = new ProcessStartInfo(Git.Exe)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8
            };
            foreach (var a in new[] { "--no-pager", "-C", root, "log", "--no-merges", "--numstat", "--diff-filter=AM", "--format=COMMIT:%H" })
                i.ArgumentList.Add(a);
            i.Environment["GIT_TERMINAL_PROMPT"] = "0";
            i.Environment["GIT_OPTIONAL_LOCKS"] = "0";
            using var p = Process.Start(i)!;
            p.StandardInput.Close();
            var outTask = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(10000)) { p.Kill(true); return (0, 0, 0, 0, 0); }
            var text = outTask.GetAwaiter().GetResult();

            int commits = 0, added = 0, deleted = 0;
            var editedFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in text.Split('\n'))
            {
                var t = line.Trim();
                if (t == "") continue;
                if (t.StartsWith("COMMIT:")) { commits++; continue; }
                var parts = t.Split('\t');
                if (parts.Length >= 3)
                {
                    if (int.TryParse(parts[0], out var a)) added += a;
                    if (int.TryParse(parts[1], out var d)) deleted += d;
                    editedFiles.Add(parts[2]);
                }
            }

            // Count files created (Added)
            int created = 0;
            var i2 = new ProcessStartInfo(Git.Exe)
            {
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8
            };
            foreach (var a in new[] { "--no-pager", "-C", root, "log", "--no-merges", "--diff-filter=A", "--name-only", "--format=" })
                i2.ArgumentList.Add(a);
            i2.Environment["GIT_TERMINAL_PROMPT"] = "0";
            using var p2 = Process.Start(i2)!;
            p2.StandardInput.Close();
            var out2 = p2.StandardOutput.ReadToEndAsync();
            _ = p2.StandardError.ReadToEndAsync();
            if (p2.WaitForExit(8000))
            {
                var createdSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var l in out2.GetAwaiter().GetResult().Split('\n'))
                    if (l.Trim() is { Length: > 0 } f) createdSet.Add(f);
                created = createdSet.Count;
            }
            return (commits, created, editedFiles.Count, added, deleted);
        }
        catch { return (0, 0, 0, 0, 0); }
    }

    /// <summary>Builds a complete, shareable Markdown dossier for one project (no AI required).</summary>
    public static string Build(Brain b, string project)
    {
        var s = Gather(b, project);
        if (b.Parts == null) b = b.For(new[] { Sections.Technical, Sections.Professional }); // made to be shared, so nothing personal
        var rule = b.Rules().FirstOrDefault(r => r.Name.Equals(project, StringComparison.OrdinalIgnoreCase));
        var sb = new StringBuilder();
        sb.AppendLine($"# Project Dossier: {s.Project}");
        if (rule?.About is { Length: > 0 } && b.May(rule.About)) sb.AppendLine($"\n{Scrubber.Clean(rule.About)}");

        sb.AppendLine("\n## Timeline & Effort");
        sb.AppendLine($"- **Span:** {s.FirstChat:yyyy-MM-dd} to {s.LastChat:yyyy-MM-dd} ({s.CalendarDays} calendar days, {s.ActiveDays} active days)");
        sb.AppendLine($"- **AI Conversations:** {s.Chats:N0} chats, {s.Messages:N0} messages (~{s.EstimatedTokens:N0} tokens)");
        if (s.Commits > 0 || s.CodeFiles > 0)
        {
            sb.AppendLine($"- **Codebase:** {(s.TechStack != "" ? s.TechStack + ", " : "")}{s.CodeFiles:N0} source files, {s.CodeSymbols:N0} symbols");
            if (s.Commits > 0)
                sb.AppendLine($"- **Git Activity:** {s.Commits:N0} commits, {s.FilesCreated:N0} files created, {s.FilesEdited:N0} unique files touched (+{s.LinesAdded:N0} / -{s.LinesDeleted:N0} lines)");
        }

        // Technologies & topics seen in this project's chats (respecting brain.Parts)
        FactExtractor.Sync(b);
        var allowedIds = b.List("c.project=$p AND c.member=''", 100000, ("$p", project)).Select(c => c.Id).ToHashSet();
        var techCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        using (var db = b.Open())
        using (var cmd = Brain.Cmd(db, "SELECT f.chat_id, f.techs FROM chat_facts f JOIN chats c ON c.id = f.chat_id WHERE c.project=$p AND c.member='' AND f.techs != ''", ("$p", project)))
        using (var r = cmd.ExecuteReader())
            while (r.Read())
                if (allowedIds.Contains(r.GetString(0)))
                    foreach (var t in r.GetString(1).Split('|', StringSplitOptions.RemoveEmptyEntries))
                        techCounts[t] = techCounts.GetValueOrDefault(t) + 1;
        if (techCounts.Count > 0)
        {
            sb.AppendLine("\n## Technologies & Topics");
            sb.AppendLine(string.Join(", ", techCounts.OrderByDescending(kv => kv.Value).Take(12).Select(kv => $"{kv.Key} ({kv.Value})")));
        }

        // Notes / Decisions
        var notes = b.List("c.project=$p AND c.source='Notes'", 12, ("$p", project));
        if (notes.Count > 0)
        {
            sb.AppendLine("\n## Saved Decisions & Notes");
            foreach (var n in notes.Where(n => n.Title != Brain.HiddenTitle)) sb.AppendLine($"- {Brain.First(n.Summary != "" ? n.Summary : n.Title, 180)}");
        }

        // Problems & Highlights from chats (filter out raw URLs, paths, and short greetings)
        var highlights = FactExtractor.ProjectHighlights(b, project, 25)
            .Where(h => h.Length >= 24
                && !h.Contains("http://", StringComparison.OrdinalIgnoreCase)
                && !h.Contains("https://", StringComparison.OrdinalIgnoreCase)
                && !h.Contains("com/shorts/", StringComparison.OrdinalIgnoreCase)
                && !h.Contains("antigravity/brain/", StringComparison.OrdinalIgnoreCase)
                && !(h.TrimEnd().EndsWith("?") && h.Length < 55))
            .Take(10)
            .ToList();
        if (highlights.Count > 0)
        {
            sb.AppendLine("\n## Problems Solved & Key Milestones");
            foreach (var h in highlights) sb.AppendLine($"- {h}");
        }

        return Scrubber.Clean(sb.ToString());
    }

    /// <summary>Wraps the dossier into an AI prompt to generate a polished multi-page report.</summary>
    public static string BuildPrompt(Brain b, string project, int words = 1200)
    {
        var raw = Build(b, project);
        return $"Write a detailed, realistic Project Summary / Case Study (~{words} words) using ONLY the verified project dossier below.\nCover: 1) Overview & Goal, 2) Tech Stack & Architecture, 3) Timeline, Effort & Metrics (days, tokens, files, commits), 4) Key Problems Faced & How They Were Solved. Never invent numbers or facts.\n\n{raw}";
    }
}
