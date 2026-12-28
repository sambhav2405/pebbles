using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pebbles.Services;

/// <summary>Read-only Git worktree/branch/version guard so no AI edits an older copy of a codebase.</summary>
public static class CodeGuard
{
    public record CheckResult(bool Stop, string FirstLine, string Summary, string NewestFolder, string NewestBranch, string NewestVersion, int Behind);

    private static string? GitRun(string dir, int timeoutMs, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(Git.Exe)
            {
                WorkingDirectory = dir,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            foreach (var a in new[] { "--no-pager", "-c", "core.fsmonitor=false" }.Concat(args))
                psi.ArgumentList.Add(a);
            psi.Environment["GIT_TERMINAL_PROMPT"] = "0";
            psi.Environment["GIT_OPTIONAL_LOCKS"] = "0";
            using var p = Process.Start(psi)!;
            p.StandardInput.Close();
            var outTask = p.StandardOutput.ReadToEndAsync();
            _ = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(timeoutMs)) { try { p.Kill(true); } catch { } return null; }
            return p.ExitCode == 0 ? outTask.GetAwaiter().GetResult() : null;
        }
        catch { return null; }
    }

    private static string FindRepoRoot(string folder)
    {
        try
        {
            var d = new DirectoryInfo(Path.GetFullPath(folder));
            while (d != null)
            {
                if (Directory.Exists(Path.Combine(d.FullName, ".git")) || File.Exists(Path.Combine(d.FullName, ".git")))
                    return d.FullName;
                d = d.Parent;
            }
        }
        catch { }
        return "";
    }

    private static Version ParseVer(string s)
    {
        var m = Regex.Match(s ?? "", @"(\d+)\.(\d+)(?:\.(\d+))?(?:\.(\d+))?");
        if (!m.Success) return new Version(0, 0, 0, 0);
        int a = int.Parse(m.Groups[1].Value);
        int b = int.Parse(m.Groups[2].Value);
        int c = m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0;
        int d = m.Groups[4].Success ? int.Parse(m.Groups[4].Value) : 0;
        return new Version(a, b, c, d);
    }

    private static string ExtractVersionFromText(string text, string fileName)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        if (fileName.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
        {
            var m = Regex.Match(text, @"<Version>([^<]+)</Version>");
            if (m.Success) return m.Groups[1].Value.Trim();
        }
        else if (fileName.Equals("package.json", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var doc = JsonDocument.Parse(text);
                if (doc.RootElement.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String)
                    return v.GetString() ?? "";
            }
            catch { }
        }
        else if (fileName.Equals("pubspec.yaml", StringComparison.OrdinalIgnoreCase) || fileName.Equals("Cargo.toml", StringComparison.OrdinalIgnoreCase) || fileName.Equals("pyproject.toml", StringComparison.OrdinalIgnoreCase))
        {
            var m = Regex.Match(text, @"(?m)^version\s*[:=]\s*[""']?([0-9]+\.[0-9]+(?:\.[0-9]+)?)", RegexOptions.IgnoreCase);
            if (m.Success) return m.Groups[1].Value.Trim();
        }
        else if (fileName.Contains("build.gradle", StringComparison.OrdinalIgnoreCase))
        {
            var m = Regex.Match(text, @"versionName\s*[= ]\s*[""']([^""']+)[""']|version\s*[= ]\s*[""']([^""']+)[""']");
            if (m.Success) return (m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value).Trim();
        }
        return "";
    }

    private static string? FindVersionFile(string dir)
    {
        try
        {
            var csproj = Directory.EnumerateFiles(dir, "*.csproj").FirstOrDefault();
            if (csproj != null) return Path.GetFileName(csproj);
            foreach (var f in new[] { "package.json", "pubspec.yaml", "Cargo.toml", "pyproject.toml", "build.gradle", "build.gradle.kts" })
                if (File.Exists(Path.Combine(dir, f))) return f;
        }
        catch { }
        return null;
    }

    private static string ReadVersionInDir(string dir, string? verFile)
    {
        if (verFile == null) return "";
        var p = Path.Combine(dir, verFile);
        if (!File.Exists(p)) return "";
        try { return ExtractVersionFromText(File.ReadAllText(p), verFile); } catch { return ""; }
    }

    private static string ReadVersionInBranch(string repoRoot, string branch, string? verFile)
    {
        if (verFile == null) return "";
        var txt = GitRun(repoRoot, 600, "show", $"{branch}:{verFile}");
        return txt != null ? ExtractVersionFromText(txt, verFile) : "";
    }

    public static CheckResult CheckBeforeWork(Brain brain, string folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return new(false, "OK (no folder given)", "OK (no folder given)", "", "", "", 0);

        string full;
        try { full = Path.GetFullPath(folder.Trim()).TrimEnd('\\', '/'); }
        catch { return new(false, "OK (invalid folder)", "OK (invalid folder)", "", "", "", 0); }

        if (!Directory.Exists(full))
            return new(false, "OK (folder not found)", "OK (folder not found)", "", "", "", 0);

        var root = FindRepoRoot(full);
        var verFile = FindVersionFile(root != "" ? root : full);
        if (root == "")
        {
            var v0 = ReadVersionInDir(full, verFile);
            return new(false, $"OK (no git{(v0 != "" ? ", v" + v0 : "")})", $"OK (no git{(v0 != "" ? ", v" + v0 : "")})\nFolder: {full}", full, "", v0, 0);
        }

        var curBranch = (GitRun(root, 500, "symbolic-ref", "-q", "--short", "HEAD") ?? "").Trim();
        var curVerStr = ReadVersionInDir(root, verFile);
        var curVer = ParseVer(curVerStr);

        // Parse worktrees
        var worktrees = new List<(string Path, string Branch)>();
        var wtRaw = GitRun(root, 600, "worktree", "list", "--porcelain") ?? "";
        string curWtPath = "", curWtBranch = "";
        foreach (var raw in wtRaw.Split('\n'))
        {
            var line = raw.Trim();
            if (line == "")
            {
                if (curWtPath != "") worktrees.Add((Path.GetFullPath(curWtPath).TrimEnd('\\', '/'), curWtBranch));
                curWtPath = ""; curWtBranch = "";
            }
            else if (line.StartsWith("worktree ")) curWtPath = line[9..].Trim();
            else if (line.StartsWith("branch refs/heads/")) curWtBranch = line[18..].Trim();
        }
        if (curWtPath != "") worktrees.Add((Path.GetFullPath(curWtPath).TrimEnd('\\', '/'), curWtBranch));

        // Parse local branches
        var branches = (GitRun(root, 500, "for-each-ref", "--format=%(refname:short)", "refs/heads") ?? "")
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        var candidates = new List<(string Folder, string Branch, Version Ver, string VerStr)>();
        foreach (var wt in worktrees)
        {
            var vs = ReadVersionInDir(wt.Path, verFile);
            candidates.Add((wt.Path, wt.Branch, ParseVer(vs), vs));
        }
        foreach (var br in branches)
        {
            if (worktrees.Any(w => w.Branch.Equals(br, StringComparison.OrdinalIgnoreCase))) continue;
            var vs = ReadVersionInBranch(root, br, verFile);
            candidates.Add((root, br, ParseVer(vs), vs));
        }

        // Determine newest
        var best = candidates.OrderByDescending(c => c.Ver).FirstOrDefault();
        bool stop = false;
        bool diverged = false;
        int behind = 0;
        string reason = "";
        var equalTop = candidates.Where(c => c.Ver == best.Ver).ToList();

        if (best.Ver > curVer)
        {
            stop = true;
            reason = $"newer version v{best.VerStr} exists (here: v{(curVerStr == "" ? "0" : curVerStr)})";
        }
        else if (equalTop.Count > 1 && curBranch != "")
        {
            foreach (var other in equalTop.Where(x => !x.Branch.Equals(curBranch, StringComparison.OrdinalIgnoreCase) && x.Branch != ""))
            {
                bool curIsAncestorOfOther = GitRun(root, 400, "merge-base", "--is-ancestor", curBranch, other.Branch) != null;
                bool otherIsAncestorOfCur = GitRun(root, 400, "merge-base", "--is-ancestor", other.Branch, curBranch) != null;
                if (curIsAncestorOfOther && !otherIsAncestorOfCur)
                {
                    best = other;
                    stop = true;
                    reason = $"branch '{other.Branch}' is ahead of '{curBranch}'";
                    break;
                }
                if (!curIsAncestorOfOther && !otherIsAncestorOfCur)
                {
                    diverged = true;
                }
            }
        }

        if (stop && curBranch != "" && best.Branch != "")
        {
            var cnt = (GitRun(root, 500, "rev-list", "--count", $"{curBranch}..{best.Branch}") ?? "").Trim();
            int.TryParse(cnt, out behind);
        }

        var statusLines = (GitRun(root, 500, "status", "--porcelain") ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.Trim()).Take(4).ToList();
        var recentChats = brain.List("c.cwd<>'' AND c.member=''", 50)
            .Where(c => c.Cwd.StartsWith(root, StringComparison.OrdinalIgnoreCase) || root.StartsWith(c.Cwd.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => c.Updated).ToList();
        var lastChat = recentChats.FirstOrDefault();

        var lines = new List<string>();
        string firstLine = stop
            ? $"STOP: {reason}"
            : diverged
                ? $"OK (branches diverged: {string.Join(", ", equalTop.Select(x => x.Branch).Distinct())})"
                : $"OK ({(curBranch != "" ? curBranch : "HEAD")}{(curVerStr != "" ? ", v" + curVerStr : "")})";
        lines.Add(firstLine);

        if (stop)
        {
            lines.Add($"Newest: {best.Folder} (branch {best.Branch}, v{best.VerStr})");
            lines.Add($"Behind by: {behind} commit(s). Use path: {best.Folder}");
        }
        else if (diverged)
        {
            lines.Add("Branches went separate ways: " + string.Join(" | ", equalTop.Select(x => $"{x.Branch} ({x.Folder})").Take(3)));
        }
        else
        {
            lines.Add($"Folder: {root}");
        }

        if (statusLines.Count > 0)
            lines.Add("Uncommitted: " + string.Join(", ", statusLines.Select(s => s.Length > 3 ? s[3..] : s)));
        if (lastChat != null)
            lines.Add($"Last worked: {lastChat.From} at {lastChat.Updated:yyyy-MM-dd HH:mm} ({Brain.First(lastChat.Title, 50)})");

        var projName = recentChats.Select(c => c.Project).FirstOrDefault(p => p != Brain.Unsorted && !Topics.Is(p)) ?? Path.GetFileName(root);
        var notes = brain.List("c.project=$p AND c.source='Notes' AND c.member=''", 3, ("$p", projName));
        foreach (var n in notes.Take(2))
            lines.Add("Decision/Task: " + Scrubber.Clean(Brain.First(n.Summary != "" ? n.Summary : n.Title, 80)));

        var summary = string.Join("\n", lines.Take(12));
        return new(stop, firstLine, summary, best.Folder, best.Branch, best.VerStr, behind);
    }

    public const string ProtectStart = "<!-- PEBBLES:PROTECT START -->";
    public const string ProtectEnd = "<!-- PEBBLES:PROTECT END -->";

    public static string ProtectBlockText() =>
        $"{ProtectStart}\n## Pebbles Project Guard\n- Before changing code, call `check_before_work` with this folder. If it says `STOP`, do not edit.\n- Never lower the project version.\n- Commit working changes before starting a large refactor.\n- Write a handoff note (`save_note` or `get_handoff`) at the end of a session.\n{ProtectEnd}";

    public static int ApplyProtect(string projectDir)
    {
        if (string.IsNullOrWhiteSpace(projectDir) || !Directory.Exists(projectDir))
            throw new DirectoryNotFoundException("Project folder not found.");
        var block = ProtectBlockText();
        int updated = 0;
        foreach (var name in new[] { "AGENTS.md", "CLAUDE.md", "GEMINI.md" })
        {
            var path = Path.Combine(projectDir, name);
            var existing = File.Exists(path) ? File.ReadAllText(path) : "";
            var rx = new Regex($"{Regex.Escape(ProtectStart)}.*?{Regex.Escape(ProtectEnd)}", RegexOptions.Singleline);
            string next = rx.IsMatch(existing)
                ? rx.Replace(existing, block)
                : (existing.TrimEnd() == "" ? block + "\n" : existing.TrimEnd() + "\n\n" + block + "\n");
            File.WriteAllText(path, next, new UTF8Encoding(false));
            updated++;
        }
        return updated;
    }
}
