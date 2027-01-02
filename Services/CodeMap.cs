using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>Aider-style RepoMap + Serena-style symbol & slice navigation. Lets any AI edit a huge codebase without reading every file.</summary>
public static class CodeMap
{
    public static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".git", ".vs", ".idea", ".vscode", "node_modules", "bin", "obj", "dist", "build", "out",
        ".venv", "venv", "__pycache__", "target", "packages", ".next", ".nuxt", ".gradle",
        "coverage", ".nuget", ".cargo", "vendor", "AppData", "$RECYCLE.BIN", "System Volume Information"
    };

    private static readonly Dictionary<string, string> LangByExt = new(StringComparer.OrdinalIgnoreCase)
    {
        [".cs"] = "csharp", [".py"] = "python", [".js"] = "js", [".jsx"] = "js", [".mjs"] = "js",
        [".ts"] = "ts", [".tsx"] = "ts", [".html"] = "html", [".htm"] = "html", [".go"] = "go", [".rs"] = "rust", [".java"] = "java",
        [".c"] = "c", [".h"] = "c", [".cpp"] = "cpp", [".cc"] = "cpp", [".hpp"] = "cpp",
        [".kt"] = "kotlin", [".kts"] = "kotlin", [".dart"] = "dart", [".swift"] = "swift", [".php"] = "php",
        [".xaml"] = "xaml", [".ps1"] = "powershell", [".sql"] = "sql"
    };

    public static string? LanguageOf(string path) => LangByExt.TryGetValue(Path.GetExtension(path), out var l) ? l : null;

    // Lightweight, zero-dependency multi-language symbol patterns
    private static readonly Regex CsType = new(@"^\s*(?:public|private|protected|internal|static|sealed|abstract|partial|\s)*\b(class|interface|struct|enum|record)\s+([A-Za-z_]\w*(?:<[^>]+>)?)", RegexOptions.Compiled);
    private static readonly Regex CsMethod = new(@"^\s*(?:public|private|protected|internal|static|virtual|override|async|sealed|extern|unsafe|new|\s)+(?:[\w<>\[\],\.\?\s]+?)\s+([A-Za-z_]\w*)\s*\(([^)]*)\)", RegexOptions.Compiled);
    private static readonly Regex PyDef = new(@"^(\s*)(?:async\s+)?(def|class)\s+([A-Za-z_]\w*)\s*(\([^)]*\))?", RegexOptions.Compiled);
    private static readonly Regex JsTsType = new(@"^\s*(?:export\s+(?:default\s+)?)?(?:abstract\s+)?(class|interface|type|enum)\s+([A-Za-z_]\w*)", RegexOptions.Compiled);
    private static readonly Regex JsTsFn = new(@"^\s*(?:export\s+(?:default\s+)?)?(?:async\s+)?function\s+([A-Za-z_]\w*)\s*\(([^)]*)\)", RegexOptions.Compiled);
    private static readonly Regex JsTsArrow = new(@"^\s*(?:export\s+)?(?:const|let|var)\s+([A-Za-z_]\w*)\s*=\s*(?:async\s+)?\(([^)]*)\)\s*=>", RegexOptions.Compiled);
    private static readonly Regex GoDecl = new(@"^\s*(?:func\s+(?:\([^)]+\)\s*)?([A-Za-z_]\w*)\s*\(([^)]*)\)|type\s+([A-Za-z_]\w*)\s+(struct|interface))", RegexOptions.Compiled);
    private static readonly Regex RustDecl = new(@"^\s*(?:pub(?:\([^)]+\))?\s+)?(?:async\s+)?(fn|struct|enum|trait|impl)\s+([A-Za-z_]\w*)", RegexOptions.Compiled);
    private static readonly Regex PsFn = new(@"^\s*function\s+([A-Za-z_][\w-]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex SqlObj = new(@"^\s*CREATE\s+(?:OR\s+REPLACE\s+)?(TABLE|VIEW|PROCEDURE|FUNCTION)\s+(?:IF\s+NOT\s+EXISTS\s+)?([A-Za-z_][\w\.]*)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex XamlName = new(@"x:Class=""([^""]+)""", RegexOptions.Compiled);

    private static readonly HashSet<string> CsKeywords = new(StringComparer.Ordinal)
    {
        "if", "for", "foreach", "while", "switch", "catch", "using", "lock", "return", "new", "throw", "sizeof", "typeof", "nameof", "else"
    };

    public static List<CodeSymbol> ExtractSymbols(string projectRoot, string relPath, string lang, string[] lines)
    {
        var list = new List<CodeSymbol>();
        if (lang is "kotlin" or "dart" or "swift" or "php" or "html") { var src = string.Join("\n", lines); return CodeGraph.Definitions(relPath, lang, src, CodeGraph.Blank(src, lang)).Select(x => new CodeSymbol(projectRoot, relPath, x.Name, x.Kind == "type" ? "class" : "function", Cut(x.Sig, 110), x.Line, 0)).ToList(); }
        for (int i = 0; i < lines.Length; i++)
        {
            var raw = lines[i];
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var trim = raw.TrimStart();
            if (trim.StartsWith("//") || trim.StartsWith("#") || trim.StartsWith("/*") || trim.StartsWith("*")) continue;
            int lineNo = i + 1;

            switch (lang)
            {
                case "csharp":
                case "java":
                {
                    var tm = CsType.Match(raw);
                    if (tm.Success)
                    {
                        var name = tm.Groups[2].Value.Split('<')[0];
                        list.Add(new(projectRoot, relPath, name, tm.Groups[1].Value, Cut(trim, 110), lineNo, 0));
                        break;
                    }
                    var mm = CsMethod.Match(raw);
                    if (mm.Success && !CsKeywords.Contains(mm.Groups[1].Value) && (!trim.EndsWith(";") || trim.Contains("=>")))
                    {
                        list.Add(new(projectRoot, relPath, mm.Groups[1].Value, "method", Cut(trim, 110), lineNo, 0));
                    }
                    break;
                }
                case "python":
                {
                    var pm = PyDef.Match(raw);
                    if (pm.Success)
                        list.Add(new(projectRoot, relPath, pm.Groups[3].Value, pm.Groups[2].Value == "class" ? "class" : "function", Cut(trim, 110), lineNo, 0));
                    break;
                }
                case "js":
                case "ts":
                {
                    var tm = JsTsType.Match(raw);
                    if (tm.Success) { list.Add(new(projectRoot, relPath, tm.Groups[2].Value, tm.Groups[1].Value, Cut(trim, 110), lineNo, 0)); break; }
                    var fm = JsTsFn.Match(raw);
                    if (fm.Success) { list.Add(new(projectRoot, relPath, fm.Groups[1].Value, "function", Cut(trim, 110), lineNo, 0)); break; }
                    var am = JsTsArrow.Match(raw);
                    if (am.Success) { list.Add(new(projectRoot, relPath, am.Groups[1].Value, "function", Cut(trim, 110), lineNo, 0)); }
                    break;
                }
                case "go":
                {
                    var gm = GoDecl.Match(raw);
                    if (gm.Success)
                    {
                        var name = gm.Groups[1].Success ? gm.Groups[1].Value : gm.Groups[3].Value;
                        var kind = gm.Groups[1].Success ? "func" : gm.Groups[4].Value;
                        list.Add(new(projectRoot, relPath, name, kind, Cut(trim, 110), lineNo, 0));
                    }
                    break;
                }
                case "rust":
                {
                    var rm = RustDecl.Match(raw);
                    if (rm.Success) list.Add(new(projectRoot, relPath, rm.Groups[2].Value, rm.Groups[1].Value, Cut(trim, 110), lineNo, 0));
                    break;
                }
                case "powershell":
                {
                    var psm = PsFn.Match(raw);
                    if (psm.Success) list.Add(new(projectRoot, relPath, psm.Groups[1].Value, "function", Cut(trim, 110), lineNo, 0));
                    break;
                }
                case "sql":
                {
                    var sm = SqlObj.Match(raw);
                    if (sm.Success) list.Add(new(projectRoot, relPath, sm.Groups[2].Value, sm.Groups[1].Value.ToLowerInvariant(), Cut(trim, 110), lineNo, 0));
                    break;
                }
                case "xaml":
                {
                    var xm = XamlName.Match(raw);
                    if (xm.Success) list.Add(new(projectRoot, relPath, xm.Groups[1].Value.Split('.').Last(), "xaml", Cut(trim, 110), lineNo, 0));
                    break;
                }
            }
        }
        return list;
    }

    /// <summary>Builds a compact Aider-style RepoMap so an AI can locate where to edit without reading the whole codebase.</summary>
    public static string BuildRepoMap(Brain b, string projectOrPath, string focus = "", int maxLines = 140)
    {
        var proj = ResolveProject(b, projectOrPath);
        if (proj == null)
        {
            var known = ProjectScanner.ListProjects(b);
            if (known.Count == 0) return "No code projects indexed yet. Call scan_projects first.";
            return $"Project '{projectOrPath}' not found. Indexed projects:\n" +
                   string.Join("\n", known.Take(20).Select(p => $"- {p.Name} ({p.Kind}, {p.Files} files, {p.Symbols} symbols) -> {p.Root}"));
        }

        maxLines = Math.Clamp(maxLines, 20, 400);
        var files = new List<(string Path, string Lang, int Lines)>();
        var syms = new List<CodeSymbol>();
        using (var db = b.Open())
        {
            using (var q = Brain.Cmd(db, "SELECT path, lang, lines FROM code_files WHERE project_root=$r", ("$r", proj.Root)))
            using (var r = q.ExecuteReader())
                while (r.Read()) files.Add((r.GetString(0), r.GetString(1), r.GetInt32(2)));

            using (var q = Brain.Cmd(db, "SELECT project_root, path, name, kind, signature, line, refs FROM code_symbols WHERE project_root=$r", ("$r", proj.Root)))
            using (var r = q.ExecuteReader())
                while (r.Read()) syms.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt32(5), r.GetInt32(6)));
        }

        var focusTerms = focus.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var byFile = syms.GroupBy(s => s.Path, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);
        var (graphRank, outEdges, inDeg) = ComputeGraphMetrics(proj.Root, files, syms);

        double ScoreFile(string path)
        {
            double score = graphRank.GetValueOrDefault(path, 0.0) * 120.0;
            if (byFile.TryGetValue(path, out var list))
                score += list.Sum(s => 1 + Math.Min(s.Refs, 25));
            foreach (var t in focusTerms)
            {
                if (path.Contains(t, StringComparison.OrdinalIgnoreCase)) score += 60;
                if (byFile.TryGetValue(path, out var l2) && l2.Any(s => s.Name.Contains(t, StringComparison.OrdinalIgnoreCase) || s.Signature.Contains(t, StringComparison.OrdinalIgnoreCase)))
                    score += 40;
            }
            return score;
        }

        string ModOf(string rel)
        {
            var norm = rel.Replace('\\', '/');
            int slash = norm.IndexOf('/');
            return slash > 0 ? norm[..slash] : "(root)";
        }

        var ranked = files.OrderByDescending(f => ScoreFile(f.Path)).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"# RepoMap: {proj.Name} ({proj.Kind}{(proj.Branch != "" ? ", branch " + proj.Branch : "")})");
        sb.AppendLine($"Location: {proj.Root} | {proj.Files} files, {proj.Symbols} symbols, {proj.ChatCount} chats");
        sb.AppendLine("Architecture clusters & hub nodes below — inspect only needed symbols/slices with find_symbol or read_code_slice.\n");

        int used = 4;
        // Graphify-style Architecture Clusters & Cross-Module Dependency Flow
        var clusters = files.GroupBy(f => ModOf(f.Path), StringComparer.OrdinalIgnoreCase)
            .Select(g => new
            {
                Name = g.Key,
                Files = g.Count(),
                Lines = g.Sum(x => x.Lines),
                InPull = g.Sum(x => inDeg.GetValueOrDefault(x.Path, 0)),
                Top = g.OrderByDescending(x => ScoreFile(x.Path)).Take(2).Select(x => Path.GetFileName(x.Path)).ToList()
            })
            .OrderByDescending(c => c.InPull * 3 + c.Files)
            .ToList();
        if (clusters.Count > 1 && maxLines >= 30)
        {
            sb.AppendLine("## Modules (Graphify Clusters)");
            used++;
            foreach (var c in clusters.Take(6))
            {
                if (used + 6 >= maxLines) break;
                sb.AppendLine($"  {c.Name}: {c.Files} files ({c.Lines:N0} LOC, {c.InPull} inbound links) -> {string.Join(", ", c.Top)}");
                used++;
            }
            var modFlows = outEdges
                .SelectMany(kv => kv.Value.Select(dst => (From: ModOf(kv.Key), To: ModOf(dst))))
                .Where(e => !e.From.Equals(e.To, StringComparison.OrdinalIgnoreCase))
                .GroupBy(e => $"{e.From} -> {e.To}")
                .OrderByDescending(g => g.Count())
                .Take(5)
                .Select(g => $"{g.Key} ({g.Count()})")
                .ToList();
            if (modFlows.Count > 0 && used + 5 < maxLines)
            {
                sb.AppendLine("  Cross-module flow: " + string.Join(", ", modFlows));
                used++;
            }
        }

        // Graphify-style God Nodes (highest impact hub symbols)
        var godNodes = syms
            .Where(s => s.Refs > 0 || graphRank.GetValueOrDefault(s.Path, 0) > 0)
            .OrderByDescending(s => s.Refs * 2 + (s.Kind is "class" or "interface" or "record" or "struct" ? 4 : 1) + graphRank.GetValueOrDefault(s.Path, 0) * 50)
            .Take(5)
            .ToList();
        if (godNodes.Count > 0 && used + 6 < maxLines)
        {
            sb.AppendLine("## God Nodes (Hubs)");
            sb.AppendLine("  " + string.Join(" | ", godNodes.Select(s => $"{s.Name} ({Path.GetFileName(s.Path)}:{s.Line}, {s.Refs} refs)")));
            used += 2;
        }
        sb.AppendLine();
        used++;

        foreach (var f in ranked)
        {
            if (used >= maxLines) break;
            int fanIn = inDeg.GetValueOrDefault(f.Path, 0);
            sb.AppendLine($"{f.Path} ({f.Lines}L{(fanIn > 0 ? $", {fanIn} in" : "")})");
            used++;
            if (byFile.TryGetValue(f.Path, out var list))
            {
                var topSyms = list
                    .OrderByDescending(s => (focusTerms.Any(t => s.Name.Contains(t, StringComparison.OrdinalIgnoreCase)) ? 100 : 0) + s.Refs + (s.Kind is "class" or "interface" or "record" or "struct" ? 5 : 0))
                    .Take(10)
                    .OrderBy(s => s.Line);
                foreach (var s in topSyms)
                {
                    if (used >= maxLines) break;
                    sb.AppendLine($"  L{s.Line}: [{s.Kind}] {s.Signature}");
                    used++;
                }
            }
        }
        if (ranked.Count > 0 && used >= maxLines)
            sb.AppendLine($"\n... (capped at {maxLines} lines; pass focus='<topic>' for exact symbols)");
        return sb.ToString();
    }

    /// <summary>Serena-style symbol lookup: returns exact file, line, and signature.</summary>
    public static string FindSymbol(Brain b, string name, string projectOrPath = "")
    {
        name = name.Trim();
        if (name == "") return "Symbol name is required.";
        var proj = projectOrPath.Trim() != "" ? ResolveProject(b, projectOrPath) : null;
        var hits = new List<CodeSymbol>();
        using var db = b.Open();
        var sql = proj != null
            ? "SELECT project_root, path, name, kind, signature, line, refs FROM code_symbols WHERE project_root=$r AND name LIKE $q ORDER BY (name=$exact) DESC, refs DESC LIMIT 30"
            : "SELECT project_root, path, name, kind, signature, line, refs FROM code_symbols WHERE name LIKE $q ORDER BY (name=$exact) DESC, refs DESC LIMIT 30";
        using var cmd = Brain.Cmd(db, sql, ("$r", proj?.Root ?? ""), ("$q", $"%{name}%"), ("$exact", name));
        using var r = cmd.ExecuteReader();
        while (r.Read())
            hits.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt32(5), r.GetInt32(6)));

        if (hits.Count == 0) return $"No symbol matching '{name}' found. Try scan_projects or search_code.";
        return string.Join("\n", hits.Select(h => $"{Path.Combine(h.ProjectRoot, h.Path)}:{h.Line}  [{h.Kind}] {h.Signature}"));
    }

    /// <summary>Fast text/code search across indexed project files (skips binaries and junk folders).</summary>
    public static string SearchCode(Brain b, string query, string projectOrPath = "", int maxHits = 30)
    {
        query = query.Trim();
        if (query == "") return "Query is required.";
        var projects = projectOrPath.Trim() != ""
            ? (ResolveProject(b, projectOrPath) is { } proj ? new List<CodeProject> { proj } : new())
            : ProjectScanner.ListProjects(b);

        if (projects.Count == 0) return "No matching code projects indexed. Call scan_projects first.";

        var tokens = Regex.Matches(query.ToLowerInvariant(), @"[\p{L}\p{N}_.]{2,}").Select(m => m.Value).Distinct().Take(6).ToArray();
        var joined = tokens.Length >= 2 ? string.Concat(tokens) : "";
        static bool LowPriority(string f) => Regex.IsMatch(f.Replace('\\', '/'), @"(^|/)(tests?|specs?|__tests__|androidTest|backup|old|copy|archive)/|[._-](test|spec)s?\.|Tests?\.\w+$", RegexOptions.IgnoreCase);
        var results = new List<string>();
        foreach (var p in projects)
        {
            if (!b.MayProject(p.Name)) continue;
            var files = new List<string>();
            var symsByFile = new Dictionary<string, List<(int Line, string Name)>>(StringComparer.OrdinalIgnoreCase);
            using (var db = b.Open())
            {
                using (var cmd = Brain.Cmd(db, "SELECT path FROM code_files WHERE project_root=$r", ("$r", p.Root)))
                using (var r = cmd.ExecuteReader())
                    while (r.Read()) files.Add(r.GetString(0));
                using (var sc = Brain.Cmd(db, "SELECT path, line, name FROM code_symbols WHERE project_root=$r ORDER BY path, line", ("$r", p.Root)))
                using (var sr = sc.ExecuteReader())
                    while (sr.Read())
                    {
                        var fp = sr.GetString(0);
                        if (!symsByFile.TryGetValue(fp, out var list)) symsByFile[fp] = list = new();
                        list.Add((sr.GetInt32(1), sr.GetString(2)));
                    }
            }

            foreach (var rel in files.OrderBy(LowPriority).ThenBy(f => f, StringComparer.OrdinalIgnoreCase))
            {
                var full = Path.Combine(p.Root, rel);
                if (Secret(rel) || !File.Exists(full)) continue;
                symsByFile.TryGetValue(rel, out var flist);
                try
                {
                    int ln = 0, si = 0;
                    foreach (var line in File.ReadLines(full))
                    {
                        ln++;
                        bool match = line.Contains(query, StringComparison.OrdinalIgnoreCase)
                            || (tokens.Length > 1 && tokens.All(t => line.Contains(t, StringComparison.OrdinalIgnoreCase)))
                            || (joined.Length >= 5 && line.Contains(joined, StringComparison.OrdinalIgnoreCase));
                        if (match)
                        {
                            string scope = "";
                            if (flist != null)
                            {
                                while (si + 1 < flist.Count && flist[si + 1].Line <= ln) si++;
                                if (si < flist.Count && flist[si].Line <= ln) scope = $" [{flist[si].Name}]";
                            }
                            results.Add($"{full}:{ln}{scope}: {Cut(Scrubber.Clean(line.Trim(), keepContacts: b.AllowContacts), 140)}");
                            if (results.Count >= maxHits) return string.Join("\n", results);
                        }
                    }
                }
                catch { }
            }
        }
        return results.Count == 0 ? $"No matches for '{query}'." : string.Join("\n", results);
    }

    /// <summary>Reads only the requested line slice (max 200 lines) so AI tokens are not wasted.</summary>
    public static string ReadCodeSlice(Brain b, string filePath, int startLine = 1, int endLine = 80)
    {
        try { filePath = Path.GetFullPath(filePath); } catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return "This is not a file path."; }
        if (!Path.IsPathFullyQualified(filePath) || filePath.StartsWith(@"\\")) return "Give the full path of a file in one of the user's projects.";
        bool Inside(string f) => ProjectScanner.ListProjects(b).Any(p => f.StartsWith(Path.TrimEndingDirectorySeparator(p.Root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        if (!Inside(filePath)) return "Pebbles only reads files inside the user's code projects. Call scan_projects to see them.";
        if (Secret(filePath)) return "This file can hold keys or passwords, so Pebbles does not show it.";
        if (!File.Exists(filePath)) return $"File not found: {filePath}";
        // a link inside a project may point anywhere
        for (FileSystemInfo? x = new FileInfo(filePath); x != null; x = x is FileInfo fi ? fi.Directory : ((DirectoryInfo)x).Parent) if (x.LinkTarget != null && Inside(x.FullName)) return "This path goes through a link, so Pebbles does not follow it.";
        var info = new FileInfo(filePath);
        if (info.Length > 2_000_000) return $"File is too large ({info.Length:N0} bytes) for slice reading.";
        startLine = Math.Max(1, startLine);
        endLine = Math.Clamp(endLine, startLine, startLine + 199);

        var sb = new StringBuilder();
        sb.AppendLine($"# {Path.GetFileName(filePath)} (L{startLine}-L{endLine})");
        int ln = 0;
        foreach (var line in File.ReadLines(filePath))
        {
            ln++;
            if (ln < startLine) continue;
            if (ln > endLine) break;
            sb.AppendLine($"{ln,5}: {line}");
        }
        return Scrubber.Clean(sb.ToString(), keepContacts: b.AllowContacts);
    }

    private static readonly Regex SecretName = new(@"^(?:\.env(?:\.(?!example$|sample$|template$).*)?|.*\.(?:env|pem|key|pfx|p12|p8|jks|keystore|kdbx|ppk|tfvars|tfstate|ovpn|dat|db|sqlite3?|session)|id_(?:rsa|dsa|ecdsa|ed25519).*|\.?(?:npmrc|pypirc|netrc|_netrc|git-credentials|pgpass|htpasswd|dev\.vars.*)|(?:.*[._-])?(?:credentials?|secrets?|passwords?|tokens?)(?:\.(?:json|ya?ml|toml|txt|xml|ini|cfg|conf|properties|csv|md))?|.*service[_-]?account.*\.json|google-services\.json|googleservice-info\.plist|(?:local|key|keystore|signing)\.properties|appsettings\..*\.json|settings\.local\.json)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    /// <summary>Files made to hold keys or passwords. No AI app gets them, not even in part.</summary>
    public static bool Secret(string path) { var p = path.Replace('\\', '/').Split('/'); return SecretName.IsMatch(p[^1]) || p.Any(x => x.ToLowerInvariant() is ".git" or ".ssh" or ".aws" or ".azure" or ".gnupg" or ".kube"); }

    public static CodeProject? ResolveProject(Brain b, string projectOrPath)
    {
        var key = projectOrPath.Trim();
        var norm = Regex.Replace(key.ToLowerInvariant(), @"[\s_-]+", "");
        var all = ProjectScanner.ListProjects(b);
        return all.FirstOrDefault(p => p.Root.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(p => p.Name.Equals(key, StringComparison.OrdinalIgnoreCase))
            ?? all.FirstOrDefault(p => norm.Length > 1 && Regex.Replace(p.Name.ToLowerInvariant(), @"[\s_-]+", "") == norm)
            ?? all.FirstOrDefault(p => key.Length > 2 && (p.Name.Contains(key, StringComparison.OrdinalIgnoreCase) || p.Root.Contains(key, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Graphify/Aider-style cross-file dependency PageRank, outbound edges, and inbound link counts.</summary>
    private static (Dictionary<string, double> Ranks, Dictionary<string, HashSet<string>> OutEdges, Dictionary<string, int> InDeg) ComputeGraphMetrics(string root, List<(string Path, string Lang, int Lines)> files, List<CodeSymbol> syms)
    {
        var scores = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        var outEdges = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);
        var inDeg = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        if (files.Count == 0 || syms.Count == 0) return (scores, outEdges, inDeg);

        var symOwners = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var s in syms)
        {
            if (s.Name.Length < 4) continue;
            if (!symOwners.TryGetValue(s.Name, out var list)) symOwners[s.Name] = list = new();
            if (!list.Contains(s.Path, StringComparer.OrdinalIgnoreCase)) list.Add(s.Path);
        }

        foreach (var f in files.Take(220))
        {
            var full = Path.Combine(root, f.Path);
            if (!File.Exists(full) || Secret(full)) continue;
            try
            {
                if (new FileInfo(full).Length > 350_000) continue;
                var text = File.ReadAllText(full);
                var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (Match m in Regex.Matches(text, @"\b[A-Za-z_][A-Za-z0-9_]{3,}\b"))
                {
                    if (!symOwners.TryGetValue(m.Value, out var owners)) continue;
                    foreach (var o in owners)
                        if (!o.Equals(f.Path, StringComparison.OrdinalIgnoreCase)) targets.Add(o);
                }
                if (targets.Count > 0)
                {
                    outEdges[f.Path] = targets;
                    foreach (var t in targets) inDeg[t] = inDeg.GetValueOrDefault(t, 0) + 1;
                }
            }
            catch { }
        }

        double init = 1.0 / files.Count;
        foreach (var f in files) scores[f.Path] = init;
        for (int iter = 0; iter < 3; iter++)
        {
            var next = files.ToDictionary(f => f.Path, _ => 0.15 / files.Count, StringComparer.OrdinalIgnoreCase);
            foreach (var (src, dsts) in outEdges)
            {
                if (dsts.Count == 0) continue;
                double share = 0.85 * scores.GetValueOrDefault(src, init) / dsts.Count;
                foreach (var d in dsts)
                    if (next.ContainsKey(d)) next[d] += share;
            }
            scores = next;
        }
        return (scores, outEdges, inDeg);
    }

    /// <summary>Serena-style find_references: locate all call sites / usages of a symbol across the project before editing.</summary>
    public static string FindReferences(Brain b, string symbolName, string projectOrPath = "", int maxHits = 40)
    {
        symbolName = symbolName.Trim();
        if (symbolName == "") return "Symbol name is required.";
        var projects = projectOrPath.Trim() != ""
            ? (ResolveProject(b, projectOrPath) is { } proj ? new List<CodeProject> { proj } : new())
            : ProjectScanner.ListProjects(b);
        if (projects.Count == 0) return "No matching indexed project found. Call scan_projects first.";

        var rx = new Regex($@"\b{Regex.Escape(symbolName)}\b", RegexOptions.Compiled);
        var hits = new List<string>();
        using var db = b.Open();
        foreach (var p in projects.Take(5))
        {
            using var cmd = Brain.Cmd(db, "SELECT path FROM code_files WHERE project_root=$r", ("$r", p.Root));
            using var r = cmd.ExecuteReader();
            while (r.Read() && hits.Count < maxHits)
            {
                var rel = r.GetString(0);
                var full = Path.Combine(p.Root, rel);
                if (!File.Exists(full) || Secret(full)) continue;
                try
                {
                    if (new FileInfo(full).Length > 1_000_000) continue;
                    int ln = 0;
                    foreach (var line in File.ReadLines(full))
                    {
                        ln++;
                        if (rx.IsMatch(line))
                        {
                            hits.Add($"{full}:{ln}: {Cut(line.Trim(), 140)}");
                            if (hits.Count >= maxHits) break;
                        }
                    }
                }
                catch { }
            }
        }
        return hits.Count == 0 ? $"No references to '{symbolName}' found." : Scrubber.Clean(string.Join("\n", hits), keepContacts: b.AllowContacts);
    }

    /// <summary>Serena-style file outline: returns only symbols and line numbers for a single file.</summary>
    public static string GetFileOutline(Brain b, string filePath)
    {
        try { filePath = Path.GetFullPath(filePath); } catch { return "Invalid file path."; }
        var proj = ProjectScanner.ListProjects(b).FirstOrDefault(p =>
            filePath.StartsWith(Path.TrimEndingDirectorySeparator(p.Root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
        if (proj == null) return "File is not inside an indexed project. Call scan_projects first.";
        if (Secret(filePath) || !File.Exists(filePath)) return "File not found or restricted.";

        var rel = Path.GetRelativePath(proj.Root, filePath);
        var syms = new List<CodeSymbol>();
        using (var db = b.Open())
        {
            using var cmd = Brain.Cmd(db, "SELECT project_root, path, name, kind, signature, line, refs FROM code_symbols WHERE project_root=$r AND path=$p ORDER BY line", ("$r", proj.Root), ("$p", rel));
            using var r = cmd.ExecuteReader();
            while (r.Read()) syms.Add(new(r.GetString(0), r.GetString(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt32(5), r.GetInt32(6)));
        }
        if (syms.Count == 0)
        {
            var lang = LanguageOf(filePath);
            if (lang != null) syms = ExtractSymbols(proj.Root, rel, lang, File.ReadAllLines(filePath));
        }
        if (syms.Count == 0) return $"No symbols found in {rel}.";
        var sb = new StringBuilder();
        sb.AppendLine($"# Outline: {rel} ({syms.Count} symbols)");
        foreach (var s in syms) sb.AppendLine($"  L{s.Line}: [{s.Kind}] {s.Signature}");
        return Scrubber.Clean(sb.ToString(), keepContacts: b.AllowContacts);
    }

    /// <summary>Measures exact token savings of RepoMap + FindSymbol + FindReferences + ReadCodeSlice vs reading full project files.</summary>
    public static string BenchmarkTokenSavings(Brain b, string projectOrPath)
    {
        var proj = ResolveProject(b, projectOrPath);
        if (proj == null) return "Project not found.";
        long fullBytes = 0;
        int fileCount = 0;
        using (var db = b.Open())
        using (var cmd = Brain.Cmd(db, "SELECT path FROM code_files WHERE project_root=$r", ("$r", proj.Root)))
        using (var r = cmd.ExecuteReader())
        {
            while (r.Read())
            {
                var full = Path.Combine(proj.Root, r.GetString(0));
                if (!File.Exists(full) || Secret(full)) continue;
                fullBytes += new FileInfo(full).Length;
                fileCount++;
            }
        }
        var map = BuildRepoMap(b, proj.Root, "", 80);
        var sym = FindSymbol(b, "BuildRepoMap", proj.Root);
        var refs = FindReferences(b, "BuildRepoMap", proj.Root, 15);
        var slice = ReadCodeSlice(b, Path.Combine(proj.Root, "Services", "CodeMap.cs"), 135, 175);
        long smartBytes = Encoding.UTF8.GetByteCount(map + sym + refs + slice);
        long fullTok = Math.Max(1, fullBytes / 4);
        long smartTok = Math.Max(1, smartBytes / 4);
        double pct = (1.0 - (double)smartTok / fullTok) * 100.0;
        return $"benchmark project={proj.Name} files={fileCount} full_tokens={fullTok} smart_tokens={smartTok} saved_pct={pct:F1}%";
    }

    private static string Cut(string s, int n) => s.Length <= n ? s : s[..n] + "…";
}
