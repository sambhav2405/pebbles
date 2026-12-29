using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>Fast, incremental, battery-aware codebase & project scanner. Never blindly walks C:\.</summary>
public class ProjectScanner
{
    private readonly Brain _b;
    private static int _running;
    private static readonly Regex WordTok = new(@"\b[A-Za-z_]\w{2,}\b", RegexOptions.Compiled);

    public ProjectScanner(Brain b) => _b = b;

    [StructLayout(LayoutKind.Sequential)]
    private struct SystemPowerStatus
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SystemPowerStatus status);

    /// <summary>True when running on laptop battery (ACLineStatus == 0).</summary>
    public static bool IsOnBattery()
    {
        try { return OperatingSystem.IsWindows() && GetSystemPowerStatus(out var s) && s.ACLineStatus == 0; }
        catch { return false; }
    }

    public record ScanSummary(int Projects, int FilesScanned, int SymbolsIndexed, long ElapsedMs, bool SkippedOnBattery);

    public static List<CodeProject> ListProjects(Brain b)
    {
        using var db = b.Open();
        using var q = Brain.Cmd(db, "SELECT root, name, kind, branch, files, symbols, chat_count, scanned_at, COALESCE(summary, '') FROM code_projects ORDER BY chat_count DESC, files DESC, name");
        using var r = q.ExecuteReader();
        var list = new List<CodeProject>();
        while (r.Read())
        {
            Brain.Time(r.GetString(7), out var at);
            list.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6), at, r.GetString(8)));
        }
        return list;
    }

    /// <summary>Scans known dev roots + chat cwds incrementally. Background scans skip automatically when on battery.</summary>
    public ScanSummary Scan(bool background = false, string? extraRoot = null)
    {
        if (background && IsOnBattery()) return new(ListProjects(_b).Count, 0, 0, 0, true);
        if (Interlocked.Exchange(ref _running, 1) == 1) return new(ListProjects(_b).Count, 0, 0, 0, false);
        var sw = Stopwatch.StartNew();
        try
        {
            var roots = DiscoverProjectRoots(extraRoot);
            var chatMap = BuildChatProjectLinks();
            int totalFiles = 0, totalSyms = 0;

            foreach (var root in roots)
            {
                if (background && IsOnBattery()) break;
                var (files, syms) = IndexProject(root, chatMap);
                totalFiles += files;
                totalSyms += syms;
                if (background) Thread.Sleep(15); // gentle yield so CPU/fan stays quiet
            }

            // Prune projects whose folder was deleted or is no longer a valid project root
            using (var db = _b.Open())
            {
                var rootSet = new HashSet<string>(roots, StringComparer.OrdinalIgnoreCase);
                var existing = ListProjects(_b);
                foreach (var p in existing)
                {
                    if (!Directory.Exists(p.Root) || !rootSet.Contains(p.Root))
                    {
                        Brain.Exec(db, "DELETE FROM code_projects WHERE root=$r; DELETE FROM code_files WHERE project_root=$r; DELETE FROM code_symbols WHERE project_root=$r;", ("$r", p.Root));
                    }
                }
            }

            return new(roots.Count, totalFiles, totalSyms, sw.ElapsedMilliseconds, false);
        }
        finally { Interlocked.Exchange(ref _running, 0); }
    }

    private Dictionary<string, int> BuildChatProjectLinks()
    {
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var chats = _b.List("c.member='' AND c.cwd != ''");
        foreach (var c in chats)
        {
            var repo = Importer.Repo(c.Cwd);
            var key = !string.IsNullOrEmpty(repo) ? repo : c.Cwd;
            if (Directory.Exists(key)) counts[key] = counts.GetValueOrDefault(key) + 1;
        }
        using var db = _b.Open();
        using var q = Brain.Cmd(db, "SELECT root, COUNT(DISTINCT chat) FROM repos GROUP BY root");
        using var r = q.ExecuteReader();
        while (r.Read())
        {
            var root = r.GetString(0);
            if (Directory.Exists(root)) counts[root] = Math.Max(counts.GetValueOrDefault(root), r.GetInt32(1));
        }
        return counts;
    }

    private List<string> DiscoverProjectRoots(string? extraRoot)
    {
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var candidates = new List<string>();

        if (!string.IsNullOrWhiteSpace(extraRoot) && Directory.Exists(extraRoot))
            candidates.Add(extraRoot.Trim());

        foreach (var r in _b.Settings().CodeScanRoots)
            if (!string.IsNullOrWhiteSpace(r) && Directory.Exists(r)) candidates.Add(r);

        // 1. Existing chat working folders and Git repos (only if they are real projects, not generic folders like Desktop/Downloads/Home)
        foreach (var c in _b.List("c.member='' AND c.cwd != ''"))
        {
            var repo = Importer.Repo(c.Cwd);
            var dir = !string.IsNullOrEmpty(repo) ? repo : c.Cwd;
            if (Directory.Exists(dir) && !IsGenericContainer(dir) && HasProjectMarker(dir))
                found.Add(Path.GetFullPath(dir));
        }
        using (var db = _b.Open())
        using (var q = Brain.Cmd(db, "SELECT DISTINCT root FROM repos"))
        using (var r = q.ExecuteReader())
            while (r.Read())
            {
                var dir = r.GetString(0);
                if (Directory.Exists(dir) && !IsGenericContainer(dir)) found.Add(Path.GetFullPath(dir));
            }

        // 2. Smart dev roots (bounded walk, never C:\)
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string[] relRoots =
        {
            @"source\repos", "Projects", "projects", "Dev", "dev", "Workspace", "workspace",
            "Code", "code", "Desktop", "Documents", @".gemini\antigravity\scratch"
        };
        foreach (var rel in relRoots)
        {
            var full = Path.Combine(home, rel);
            if (Directory.Exists(full)) candidates.Add(full);
        }

        foreach (var root in candidates.Distinct(StringComparer.OrdinalIgnoreCase))
            WalkForProjects(root, 0, 3, found);

        // Deduplicate nested sub-projects when parent is already a single .git repo
        return found.OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
    }

    private static bool IsGenericContainer(string dir)
    {
        try
        {
            var full = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var root = Path.GetPathRoot(full)?.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            if (string.Equals(full, root, StringComparison.OrdinalIgnoreCase)) return true;
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile).TrimEnd(Path.DirectorySeparatorChar);
            string[] containers =
            {
                home,
                Path.Combine(home, "Desktop"),
                Path.Combine(home, "Downloads"),
                Path.Combine(home, "Documents"),
                Path.Combine(home, "Music"),
                Path.Combine(home, "Pictures"),
                Path.Combine(home, "Videos"),
                Path.Combine(home, "OneDrive")
            };
            return containers.Any(c => string.Equals(full, c, StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    private static void WalkForProjects(string dir, int depth, int maxDepth, HashSet<string> found)
    {
        if (depth > maxDepth) return;
        var name = Path.GetFileName(dir);
        if (depth > 0 && (CodeMap.SkipDirs.Contains(name) || name.StartsWith('.'))) return;

        if (HasProjectMarker(dir))
        {
            found.Add(Path.GetFullPath(dir));
            return;
        }
        if (depth == maxDepth) return;
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(dir))
                WalkForProjects(sub, depth + 1, maxDepth, found);
        }
        catch { }
    }

    private static bool HasProjectMarker(string dir)
    {
        try
        {
            if (Directory.Exists(Path.Combine(dir, ".git"))) return true;
            string[] markers = { "package.json", "pyproject.toml", "requirements.txt", "Cargo.toml", "go.mod", "pom.xml", "build.gradle", "pubspec.yaml" };
            foreach (var m in markers) if (File.Exists(Path.Combine(dir, m))) return true;
            return Directory.EnumerateFiles(dir, "*.sln").Any() || Directory.EnumerateFiles(dir, "*.csproj").Any();
        }
        catch { return false; }
    }

    private (int Files, int Symbols) IndexProject(string root, Dictionary<string, int> chatMap)
    {
        var allFiles = EnumerateSourceFiles(root);
        var existingCache = new Dictionary<string, (long Mtime, long Size)>(StringComparer.OrdinalIgnoreCase);

        using (var db = _b.Open())
        using (var q = Brain.Cmd(db, "SELECT path, mtime, size FROM code_files WHERE project_root=$r", ("$r", root)))
        using (var r = q.ExecuteReader())
            while (r.Read()) existingCache[r.GetString(0)] = (r.GetInt64(1), r.GetInt64(2));

        var seenRel = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var changed = new List<(string Rel, string Full, string Lang, long Mtime, long Size)>();

        foreach (var full in allFiles)
        {
            var rel = Path.GetRelativePath(root, full);
            seenRel.Add(rel);
            var lang = CodeMap.LanguageOf(full);
            if (lang == null) continue;
            var fi = new FileInfo(full);
            if (fi.Length > 512_000) continue; // skip minified/generated bundles
            var mtime = fi.LastWriteTimeUtc.Ticks;
            if (!existingCache.TryGetValue(rel, out var prev) || prev.Mtime != mtime || prev.Size != fi.Length)
                changed.Add((rel, full, lang, mtime, fi.Length));
        }

        var removed = existingCache.Keys.Where(k => !seenRel.Contains(k)).ToList();

        if (changed.Count > 0 || removed.Count > 0)
        {
            using var db = _b.Open();
            using var tx = db.BeginTransaction();

            foreach (var rel in removed)
            {
                Brain.Exec(db, "DELETE FROM code_files WHERE project_root=$r AND path=$p; DELETE FROM code_symbols WHERE project_root=$r AND path=$p;", ("$r", root), ("$p", rel));
            }

            foreach (var (rel, full, lang, mtime, size) in changed)
            {
                string[] lines;
                try { lines = File.ReadAllLines(full); } catch { continue; }
                var syms = CodeMap.ExtractSymbols(root, rel, lang, lines);

                using (var del = Brain.Cmd(db, "DELETE FROM code_symbols WHERE project_root=$r AND path=$p", ("$r", root), ("$p", rel)))
                { del.Transaction = tx; del.ExecuteNonQuery(); }

                using (var up = Brain.Cmd(db, "INSERT OR REPLACE INTO code_files(project_root, path, mtime, size, lang, lines) VALUES($r,$p,$m,$s,$l,$n)",
                    ("$r", root), ("$p", rel), ("$m", mtime), ("$s", size), ("$l", lang), ("$n", lines.Length)))
                { up.Transaction = tx; up.ExecuteNonQuery(); }

                foreach (var s in syms)
                {
                    using var ins = Brain.Cmd(db, "INSERT INTO code_symbols(project_root, path, name, kind, signature, line, refs) VALUES($r,$p,$n,$k,$g,$ln,0)",
                        ("$r", root), ("$p", rel), ("$n", s.Name), ("$k", s.Kind), ("$g", s.Signature), ("$ln", s.Line));
                    ins.Transaction = tx;
                    ins.ExecuteNonQuery();
                }
            }
            tx.Commit();

            // Update lightweight reference counts for Aider-style RepoMap ranking
            UpdateSymbolRefs(root, allFiles);
        }

        int fileCount, symCount;
        using (var db = _b.Open())
        {
            fileCount = Convert.ToInt32(Brain.One(db, "SELECT COUNT(*) FROM code_files WHERE project_root=$r", ("$r", root)));
            symCount = Convert.ToInt32(Brain.One(db, "SELECT COUNT(*) FROM code_symbols WHERE project_root=$r", ("$r", root)));
            int chats = chatMap.Where(kv => kv.Key.Equals(root, StringComparison.OrdinalIgnoreCase) || kv.Key.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)).Sum(kv => kv.Value);
            var kind = DetectKind(root);
            var branch = ReadGitBranch(root);
            var summary = SummarizeCodebase(root, db);
            Brain.Exec(db, "INSERT OR REPLACE INTO code_projects(root, name, kind, branch, files, symbols, chat_count, scanned_at, summary) VALUES($r,$n,$k,$b,$f,$s,$c,$t,$sum)",
                ("$r", root), ("$n", Path.GetFileName(root)), ("$k", kind), ("$b", branch), ("$f", fileCount), ("$s", symCount), ("$c", chats), ("$t", Brain.D(DateTime.Now)), ("$sum", summary));
        }
        return (fileCount, symCount);
    }

    private static string SummarizeCodebase(string root, Microsoft.Data.Sqlite.SqliteConnection db)
    {
        var parts = new List<string>();
        try
        {
            // 1. README first meaningful line
            var readme = Path.Combine(root, "README.md");
            if (File.Exists(readme))
            {
                var line = File.ReadLines(readme).Take(25).Select(l => l.Trim())
                    .FirstOrDefault(l => l.Length >= 20 && !l.StartsWith('#') && !l.StartsWith("![") && !l.StartsWith("<") && !l.StartsWith("```"));
                if (line != null) parts.Add(Brain.First(line, 130));
            }
            // 2. package.json description + key deps
            var pkg = Path.Combine(root, "package.json");
            if (File.Exists(pkg))
            {
                using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(pkg));
                if (doc.RootElement.TryGetProperty("description", out var desc) && desc.GetString() is { Length: > 5 } ds && parts.Count == 0)
                    parts.Add(Brain.First(ds, 120));
                if (doc.RootElement.TryGetProperty("dependencies", out var deps) && deps.ValueKind == System.Text.Json.JsonValueKind.Object)
                {
                    var topDeps = deps.EnumerateObject().Select(p => p.Name).Where(n => !n.StartsWith("@types/")).Take(5).ToList();
                    if (topDeps.Count > 0) parts.Add("deps: " + string.Join(", ", topDeps));
                }
            }
            // 3. Python requirements.txt
            var req = Path.Combine(root, "requirements.txt");
            if (File.Exists(req))
            {
                var libs = File.ReadLines(req).Select(l => l.Split(new[] { '=', '>', '<', '[' }, 2)[0].Trim())
                    .Where(l => l != "" && !l.StartsWith('#')).Take(5).ToList();
                if (libs.Count > 0) parts.Add("libs: " + string.Join(", ", libs));
            }
            // 4. Fallback: top referenced symbols
            if (parts.Count == 0)
            {
                using var q = Brain.Cmd(db, "SELECT DISTINCT name FROM code_symbols WHERE project_root=$r ORDER BY refs DESC LIMIT 4", ("$r", root));
                using var r = q.ExecuteReader();
                var syms = new List<string>();
                while (r.Read()) syms.Add(r.GetString(0));
                if (syms.Count > 0) parts.Add("key symbols: " + string.Join(", ", syms));
            }
        }
        catch { }
        return Brain.First(string.Join(" | ", parts), 200);
    }

    private void UpdateSymbolRefs(string root, List<string> allFiles)
    {
        var symNames = new HashSet<string>(StringComparer.Ordinal);
        using (var db = _b.Open())
        using (var q = Brain.Cmd(db, "SELECT DISTINCT name FROM code_symbols WHERE project_root=$r", ("$r", root)))
        using (var r = q.ExecuteReader())
            while (r.Read()) symNames.Add(r.GetString(0));

        if (symNames.Count == 0) return;
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var full in allFiles.Take(400))
        {
            if (CodeMap.LanguageOf(full) == null) continue;
            try
            {
                var fi = new FileInfo(full);
                if (fi.Length > 256_000) continue;
                var text = File.ReadAllText(full);
                foreach (Match m in WordTok.Matches(text))
                    if (symNames.Contains(m.Value)) counts[m.Value] = counts.GetValueOrDefault(m.Value) + 1;
            }
            catch { }
        }

        using var db2 = _b.Open();
        using var tx = db2.BeginTransaction();
        foreach (var kv in counts)
        {
            using var u = Brain.Cmd(db2, "UPDATE code_symbols SET refs=$c WHERE project_root=$r AND name=$n", ("$c", kv.Value), ("$r", root), ("$n", kv.Key));
            u.Transaction = tx;
            u.ExecuteNonQuery();
        }
        tx.Commit();
    }

    internal static List<string> SourceFiles(string root) => EnumerateSourceFiles(root);
    private static List<string> EnumerateSourceFiles(string root)
    {
        var result = new List<string>();
        var stack = new Stack<string>();
        stack.Push(root);
        while (stack.Count > 0 && result.Count < 4000)
        {
            var dir = stack.Pop();
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                    if (CodeMap.LanguageOf(f) != null) result.Add(f);
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    var name = Path.GetFileName(sub);
                    if (!CodeMap.SkipDirs.Contains(name) && !name.StartsWith('.')) stack.Push(sub);
                }
            }
            catch { }
        }
        return result;
    }

    private static string DetectKind(string root)
    {
        try
        {
            if (Directory.EnumerateFiles(root, "*.csproj").Any() || Directory.EnumerateFiles(root, "*.sln").Any()) return ".NET / C#";
            if (File.Exists(Path.Combine(root, "package.json"))) return "Node / JS-TS";
            if (File.Exists(Path.Combine(root, "pyproject.toml")) || File.Exists(Path.Combine(root, "requirements.txt"))) return "Python";
            if (File.Exists(Path.Combine(root, "Cargo.toml"))) return "Rust";
            if (File.Exists(Path.Combine(root, "go.mod"))) return "Go";
            if (File.Exists(Path.Combine(root, "pom.xml")) || File.Exists(Path.Combine(root, "build.gradle"))) return "Java";
            if (File.Exists(Path.Combine(root, "pubspec.yaml"))) return "Flutter / Dart";
        }
        catch { }
        return "Code";
    }

    private static string ReadGitBranch(string root)
    {
        try
        {
            var head = Path.Combine(root, ".git", "HEAD");
            if (!File.Exists(head)) return "";
            var text = File.ReadAllText(head).Trim();
            const string prefix = "ref: refs/heads/";
            return text.StartsWith(prefix) ? text[prefix.Length..] : (text.Length >= 7 ? text[..7] : text);
        }
        catch { return ""; }
    }
}
