using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;
using Pebbles.Models;

namespace Pebbles.Services;

public record JourneyLangStat(string Language, int Lines);
public record JourneyAppStat(string App, int Chats, int Messages, int CodeLines);
public record JourneyMilestone(string Kind, string Label, string Date, string ChatId, string CommitSha);
public record JourneyDay(string Date, double Hours, int Chats, int Lines);

public class JourneyReport
{
    public string Project { get; set; } = "";
    public string StartedDate { get; set; } = "";
    public string StartedFrom { get; set; } = "";
    public string StartedAgo { get; set; } = "";
    public double HoursWorked { get; set; }
    public int Chats { get; set; }
    public int Messages { get; set; }
    public int Commits { get; set; }
    public int ActiveDays { get; set; }
    public int LongestStreak { get; set; }
    public string TopApp { get; set; } = "";
    public int BusiestHour { get; set; }
    public bool HasGit { get; set; }
    public bool StillCounting { get; set; }
    public int LinesNow { get; set; }
    public int LinesAdded { get; set; }
    public int LinesDeleted { get; set; }
    public int LinesInChats { get; set; }
    public List<JourneyLangStat> Languages { get; set; } = new();
    public List<JourneyAppStat> Apps { get; set; } = new();
    public List<JourneyDay> Days { get; set; } = new();
    public Dictionary<string, double> MonthlyHours { get; set; } = new();
    public List<JourneyMilestone> Milestones { get; set; } = new();
    public string Signature { get; set; } = "";
}

/// <summary>Computes and caches project journey metrics (time worked, 3 separate line counts, calendar, milestones).</summary>
public static class JourneyService
{
    public const string Table = "CREATE TABLE IF NOT EXISTS project_journey(project TEXT PRIMARY KEY, updated_at TEXT, data_json TEXT);";
    public static void Init(SqliteConnection c) => Brain.Exec(c, Table);

    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", "vendor", "build", "dist", "bin", "obj", ".git", ".vs", ".next", ".nuxt", ".venv", "venv", "__pycache__", "target", "packages"
    };
    private static readonly Regex SkipFileRx = new(@"(?:\.min\.(?:js|css)|\.bundle\.js|\.generated\.|\bpackage-lock\.json$|\byarn\.lock$|\bpnpm-lock\.yaml$|\bCargo\.lock$|\bcomposer\.lock$|\.designer\.cs$|\.g\.cs$)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static JourneyReport? GetCached(Brain brain, string project)
    {
        using var c = brain.Open();
        Init(c);
        var json = Brain.One(c, "SELECT data_json FROM project_journey WHERE project=$p", ("$p", project)) as string;
        if (string.IsNullOrEmpty(json)) return null;
        try { return JsonSerializer.Deserialize<JourneyReport>(json); } catch { return null; }
    }

    private static readonly Lazy<List<(string Name, string Norm, string Path)>> LocalRepos = new(ScanLocalRepos);
    private static List<(string Name, string Norm, string Path)> ScanLocalRepos()
    {
        var list = new List<(string, string, string)>();
        var home = AppPaths.Home;
        string[] roots = {
            Path.Combine(home, "GitHubRepos"), Path.Combine(home, "Desktop"), Path.Combine(home, "Documents"),
            Path.Combine(home, "Downloads"), Path.Combine(home, "AndroidStudioProjects"),
            Path.Combine(home, "Music", "QRDrop"), Path.Combine(home, ".gemini", "antigravity", "scratch", "play-uploads")
        };
        static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9]", "");
        void Check(string dir, int depth)
        {
            if (Directory.Exists(Path.Combine(dir, ".git")) || File.Exists(Path.Combine(dir, ".git")))
            {
                var n = Path.GetFileName(dir);
                list.Add((n, Norm(n), dir));
                return;
            }
            if (depth <= 0) return;
            try { foreach (var sub in Directory.EnumerateDirectories(dir)) { var sn = Path.GetFileName(sub); if (!SkipDirs.Contains(sn) && !sn.StartsWith('.')) Check(sub, depth - 1); } } catch { }
        }
        foreach (var r in roots) if (Directory.Exists(r)) Check(r, 2);
        return list;
    }

    private static string ResolveRoot(Brain brain, string project, List<Chat> chats)
    {
        var cp = CodeMap.ResolveProject(brain, project);
        if (cp != null && (Directory.Exists(Path.Combine(cp.Root, ".git")) || File.Exists(Path.Combine(cp.Root, ".git")))) return cp.Root;
        var fromChats = chats.Where(c => Directory.Exists(c.Cwd)).Select(c => Importer.Repo(c.Cwd) is { Length: > 0 } rp ? rp : c.Cwd)
            .FirstOrDefault(r => Directory.Exists(Path.Combine(r, ".git")) || File.Exists(Path.Combine(r, ".git")));
        if (fromChats != null) return fromChats;
        var rule = brain.Rules().FirstOrDefault(r => r.Name.Equals(project, StringComparison.OrdinalIgnoreCase));
        if (rule != null)
        {
            foreach (var f in rule.Folders)
            {
                var rp = Directory.Exists(f) ? (Importer.Repo(f) is { Length: > 0 } g ? g : f) : "";
                if (rp != "" && (Directory.Exists(Path.Combine(rp, ".git")) || File.Exists(Path.Combine(rp, ".git")))) return rp;
            }
        }
        if (!AppPaths.IsTest)
        {
            static string Norm(string s) => Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9]", "");
            var candidates = new List<string> { Norm(project) };
            if (rule != null) candidates.AddRange(rule.Aliases.Select(Norm));
            var hit = LocalRepos.Value.FirstOrDefault(x => x.Norm.Length >= 3 && candidates.Any(c => c == x.Norm || (c.Length >= 5 && (x.Norm.Contains(c) || c.Contains(x.Norm)))));
            if (hit.Path != null)
            {
                var g = CodeGuard.CheckBeforeWork(brain, hit.Path);
                return g.Stop && !string.IsNullOrWhiteSpace(g.NewestFolder) && Directory.Exists(g.NewestFolder) ? g.NewestFolder : hit.Path;
            }
        }
        var fallback = cp?.Root ?? chats.Where(c => Directory.Exists(c.Cwd)).Select(c => c.Cwd).FirstOrDefault() ?? "";
        if (fallback != "" && !AppPaths.IsTest)
        {
            var g = CodeGuard.CheckBeforeWork(brain, fallback);
            if (g.Stop && !string.IsNullOrWhiteSpace(g.NewestFolder) && Directory.Exists(g.NewestFolder)) return g.NewestFolder;
        }
        return fallback;
    }

    public static JourneyReport Compute(Brain brain, string project, bool force = false)
    {
        var chats = brain.List("c.project=$p AND c.member=''", 100000, ("$p", project));
        var root = ResolveRoot(brain, project, chats);
        bool hasGit = root != "" && Directory.Exists(Path.Combine(root, ".git"));
        var headSha = hasGit ? (GitRun(root, 1500, "rev-parse", "HEAD") ?? "").Trim() : "";
        var sig = $"{chats.Count}|{(chats.Count > 0 ? chats.Max(c => c.Updated).Ticks : 0)}|{headSha}";

        if (!force && GetCached(brain, project) is { } cached && cached.Signature == sig)
            return cached;

        var rep = new JourneyReport { Project = project, Chats = chats.Count, HasGit = hasGit, Signature = sig };
        var events = new List<DateTime>();
        var dayChats = new Dictionary<string, HashSet<string>>();
        var dayLines = new Dictionary<string, int>();
        var hourCounts = new int[24];
        var appCounts = new Dictionary<string, (int Chats, int Msgs, int CodeLines)>(StringComparer.OrdinalIgnoreCase);

        DateTime? firstChatAt = null;
        string firstChatId = "", firstChatTitle = "";
        foreach (var ch in chats.OrderBy(c => c.Started))
        {
            if (ch.Started.Year > 2000 && (firstChatAt == null || ch.Started < firstChatAt))
            {
                firstChatAt = ch.Started;
                firstChatId = ch.Id;
                firstChatTitle = ch.Title;
            }
        }

        using (var db = brain.Open())
        using (var q = Brain.Cmd(db, "SELECT m.chat, c.source, m.ts, m.text FROM msgs m JOIN chats c ON c.id=m.chat WHERE c.project=$p AND c.member='' ORDER BY m.ts", ("$p", project)))
        using (var r = q.ExecuteReader())
        {
            while (r.Read())
            {
                var cid = r.GetString(0);
                var src = r.GetString(1);
                var tsStr = r.GetString(2);
                var txt = r.IsDBNull(3) ? "" : r.GetString(3);
                rep.Messages++;

                int codeLines = CountCodeBlockLines(txt);
                rep.LinesInChats += codeLines;

                var curApp = appCounts.GetValueOrDefault(src);
                appCounts[src] = (curApp.Chats, curApp.Msgs + 1, curApp.CodeLines + codeLines);

                if (Brain.Time(tsStr, out var dt) && dt.Year > 2000)
                {
                    events.Add(dt);
                    hourCounts[dt.Hour]++;
                    var dk = dt.ToString("yyyy-MM-dd");
                    if (!dayChats.TryGetValue(dk, out var set)) dayChats[dk] = set = new();
                    set.Add(cid);
                }
            }
        }

        foreach (var g in chats.GroupBy(c => c.Source))
        {
            var cur = appCounts.GetValueOrDefault(g.Key);
            appCounts[g.Key] = (g.Count(), cur.Msgs, cur.CodeLines);
        }
        rep.Apps = appCounts.OrderByDescending(kv => kv.Value.Msgs).Select(kv => new JourneyAppStat(kv.Key, kv.Value.Chats, kv.Value.Msgs, kv.Value.CodeLines)).ToList();
        rep.TopApp = rep.Apps.FirstOrDefault()?.App ?? "";
        rep.BusiestHour = Array.IndexOf(hourCounts, hourCounts.Max());

        // Git commits + numstat + tags
        DateTime? firstCommitAt = null;
        string firstCommitSha = "", firstCommitSubj = "";
        if (hasGit)
        {
            var logOut = GitRun(root, 12000, "log", "--no-merges", "--numstat", "--format====%H|%ct|%s");
            if (logOut != null)
            {
                string curSha = "", curSubj = ""; DateTime curDt = default;
                foreach (var raw in logOut.Split('\n'))
                {
                    var line = raw.Trim();
                    if (line == "") continue;
                    if (line.StartsWith("==="))
                    {
                        var p = line[3..].Split('|', 3);
                        curSha = p.ElementAtOrDefault(0) ?? "";
                        curDt = long.TryParse(p.ElementAtOrDefault(1), out var sec) ? DateTimeOffset.FromUnixTimeSeconds(sec).LocalDateTime : default;
                        curSubj = p.ElementAtOrDefault(2) ?? "";
                        rep.Commits++;
                        if (curDt.Year > 2000)
                        {
                            events.Add(curDt);
                            hourCounts[curDt.Hour]++;
                            if (firstCommitAt == null || curDt < firstCommitAt)
                            {
                                firstCommitAt = curDt; firstCommitSha = curSha; firstCommitSubj = curSubj;
                            }
                        }
                        continue;
                    }
                    var cols = line.Split('\t');
                    if (cols.Length >= 3 && !SkipPath(cols[2]))
                    {
                        int add = int.TryParse(cols[0], out var a) ? a : 0;
                        int del = int.TryParse(cols[1], out var d) ? d : 0;
                        rep.LinesAdded += add;
                        rep.LinesDeleted += del;
                        if (curDt.Year > 2000)
                        {
                            var dk = curDt.ToString("yyyy-MM-dd");
                            dayLines[dk] = dayLines.GetValueOrDefault(dk) + add;
                        }
                    }
                }
            }

            var tagsRaw = GitRun(root, 2000, "tag", "--sort=creatordate", "--format=%(refname:short)|%(creatordate:iso-strict)");
            if (tagsRaw != null)
                foreach (var tl in tagsRaw.Split('\n', StringSplitOptions.RemoveEmptyEntries).TakeLast(6))
                {
                    var tp = tl.Split('|', 2);
                    if (tp.Length == 2 && DateTime.TryParse(tp[1], out var td))
                        rep.Milestones.Add(new("tag", $"Tag {tp[0]}", td.ToString("yyyy-MM-dd"), "", ""));
                }
        }

        // Current lines of code in project (tracked files when git exists; bounded 20s)
        var swCode = Stopwatch.StartNew();
        if (root != "" && Directory.Exists(root))
        {
            var langCounts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            IEnumerable<string> files;
            if (hasGit)
            {
                var tracked = (GitRun(root, 4000, "ls-files") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                files = tracked.Select(rel => Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
            }
            else
            {
                files = EnumerateSourceFiles(root);
            }

            int checkedCount = 0;
            foreach (var f in files)
            {
                if (++checkedCount > 50000 || swCode.ElapsedMilliseconds > 20000) { rep.StillCounting = true; break; }
                if (SkipPath(Path.GetRelativePath(root, f)) || CodeMap.LanguageOf(f) is not { } lang || !File.Exists(f)) continue;
                try
                {
                    var fi = new FileInfo(f);
                    if (fi.Length > 512_000) continue;
                    int nonBlank = 0;
                    foreach (var line in File.ReadLines(f)) if (!string.IsNullOrWhiteSpace(line)) nonBlank++;
                    rep.LinesNow += nonBlank;
                    langCounts[lang] = langCounts.GetValueOrDefault(lang) + nonBlank;
                }
                catch { }
            }
            rep.Languages = langCounts.OrderByDescending(kv => kv.Value).Select(kv => new JourneyLangStat(kv.Key, kv.Value)).ToList();
        }

        // Sessionize events (<25 min gap -> same session, +5 min tail)
        events.Sort();
        var dayHours = new Dictionary<string, double>();
        if (events.Count > 0)
        {
            DateTime sStart = events[0], sEnd = events[0];
            void FlushSession()
            {
                double hrs = ((sEnd - sStart).TotalMinutes + 5.0) / 60.0;
                var dk = sStart.ToString("yyyy-MM-dd");
                dayHours[dk] = Math.Min(18.0, dayHours.GetValueOrDefault(dk) + hrs);
                var mk = sStart.ToString("yyyy-MM");
                rep.MonthlyHours[mk] = rep.MonthlyHours.GetValueOrDefault(mk) + hrs;
            }
            for (int i = 1; i < events.Count; i++)
            {
                if ((events[i] - sEnd).TotalMinutes <= 25.0) sEnd = events[i];
                else { FlushSession(); sStart = sEnd = events[i]; }
            }
            FlushSession();
        }
        rep.HoursWorked = Math.Round(dayHours.Values.Sum(), 1);

        var allDays = dayHours.Keys.Union(dayChats.Keys).Union(dayLines.Keys).OrderBy(x => x).ToList();
        rep.ActiveDays = allDays.Count;
        rep.Days = allDays.Select(d => new JourneyDay(d, Math.Round(dayHours.GetValueOrDefault(d), 2), dayChats.TryGetValue(d, out var s) ? s.Count : 0, dayLines.GetValueOrDefault(d))).ToList();
        rep.LongestStreak = CalcStreak(allDays);

        // Earliest source file
        DateTime? oldestFileAt = null;
        if (root != "" && Directory.Exists(root))
        {
            try
            {
                foreach (var f in Directory.EnumerateFiles(root).Take(50))
                {
                    var wt = File.GetLastWriteTime(f);
                    if (wt.Year > 2000 && (oldestFileAt == null || wt < oldestFileAt)) oldestFileAt = wt;
                }
            }
            catch { }
        }

        var starts = new List<(DateTime At, string From)>()
            .Concat(firstChatAt != null ? new[] { (firstChatAt.Value, "first chat") } : Array.Empty<(DateTime, string)>())
            .Concat(firstCommitAt != null ? new[] { (firstCommitAt.Value, "first commit") } : Array.Empty<(DateTime, string)>())
            .Concat(oldestFileAt != null ? new[] { (oldestFileAt.Value, "oldest source file") } : Array.Empty<(DateTime, string)>())
            .OrderBy(x => x.Item1).ToList();
        if (starts.Count > 0)
        {
            rep.StartedDate = starts[0].Item1.ToString("d MMM yyyy");
            rep.StartedFrom = starts[0].Item2;
            int daysAgo = Math.Max(0, (DateTime.Today - starts[0].Item1.Date).Days);
            rep.StartedAgo = daysAgo >= 60 ? $"{daysAgo / 30} months ago" : daysAgo >= 14 ? $"{daysAgo / 7} weeks ago" : $"{daysAgo} days ago";
        }

        if (firstChatAt != null) rep.Milestones.Add(new("chat", $"First chat: {Brain.First(firstChatTitle, 40)}", firstChatAt.Value.ToString("yyyy-MM-dd"), firstChatId, ""));
        if (firstCommitAt != null) rep.Milestones.Add(new("commit", $"First commit: {Brain.First(firstCommitSubj, 40)}", firstCommitAt.Value.ToString("yyyy-MM-dd"), "", firstCommitSha));
        if (rep.Days.Count > 0)
        {
            var peak = rep.Days.MaxBy(d => d.Hours)!;
            rep.Milestones.Add(new("peak", $"Peak day ({peak.Hours:0.0} h)", peak.Date, "", ""));
        }
        rep.Milestones = rep.Milestones.OrderBy(m => m.Date).ToList();

        using (var c = brain.Open())
        {
            Init(c);
            Brain.Exec(c, "INSERT OR REPLACE INTO project_journey(project,updated_at,data_json) VALUES($p,$u,$j)",
                ("$p", project), ("$u", Brain.D(DateTime.UtcNow)), ("$j", JsonSerializer.Serialize(rep)));
        }
        return rep;
    }

    private static int CountCodeBlockLines(string text)
    {
        if (!text.Contains("```")) return 0;
        int total = 0;
        foreach (Match m in Regex.Matches(text, @"```[^\n]*\n(.*?)```", RegexOptions.Singleline))
            total += m.Groups[1].Value.Split('\n').Count(l => !string.IsNullOrWhiteSpace(l));
        return total;
    }

    private static bool SkipPath(string path)
    {
        var norm = path.Replace('\\', '/');
        if (SkipFileRx.IsMatch(norm)) return true;
        return norm.Split('/').Any(seg => SkipDirs.Contains(seg));
    }

    private static int CalcStreak(List<string> sortedDates)
    {
        if (sortedDates.Count == 0) return 0;
        int best = 1, cur = 1;
        DateTime prev = DateTime.Parse(sortedDates[0]);
        for (int i = 1; i < sortedDates.Count; i++)
        {
            var dt = DateTime.Parse(sortedDates[i]);
            if ((dt - prev).Days == 1) cur++;
            else cur = 1;
            if (cur > best) best = cur;
            prev = dt;
        }
        return best;
    }

    private static IEnumerable<string> EnumerateSourceFiles(string root)
    {
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var dir = stack.Pop();
            IEnumerable<string> files = Array.Empty<string>();
            IEnumerable<string> subs = Array.Empty<string>();
            try { files = Directory.EnumerateFiles(dir); subs = Directory.EnumerateDirectories(dir); } catch { }
            foreach (var f in files) yield return f;
            foreach (var s in subs) if (!SkipDirs.Contains(Path.GetFileName(s))) stack.Push(s);
        }
    }

    private static string? GitRun(string dir, int timeoutMs, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(Git.Exe)
            {
                WorkingDirectory = dir,
                RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true,
                UseShellExecute = false, CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8
            };
            foreach (var a in new[] { "--no-pager", "-c", "core.fsmonitor=false" }.Concat(args)) psi.ArgumentList.Add(a);
            psi.Environment["GIT_TERMINAL_PROMPT"] = "0"; psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
            using var p = Process.Start(psi)!;
            p.StandardInput.Close();
            var o = p.StandardOutput.ReadToEndAsync(); _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return null; }
            return p.ExitCode == 0 ? o.Result : null;
        }
        catch { return null; }
    }
}
