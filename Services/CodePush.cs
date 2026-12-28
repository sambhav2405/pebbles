using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>
/// A project folder and GitHub: save, get, look back, branches. By itself only when the user turned that on for this folder.
/// Keys, very large files and folders that a tool can make again never go out by accident. The user's work is never thrown away: when two versions clash, nothing is changed and Pebbles says so.
/// </summary>
public class CodePush
{
    public class Problem : Exception { public Problem(string m) : base(m) { } }
    /// <summary>Why a file stays here. Kind: "key", "big", "huge" or "tracked".</summary>
    public record Held(string File, string Kind) { public string Why => Kind switch { "key" => "holds a key or password", "big" => "is larger than 50 MB", "huge" => "is larger than GitHub allows, 100 MB", _ => "can be made again and only makes the project large" }; public string Line => $"{File} {Why}"; }
    public record Look(bool Repo, string Branch, string Remote, List<string> Changed, List<Held> Kept, int Ahead, int Behind, string Stuck);

    private readonly Brain _b; public string Dir { get; } public bool Ask { get; init; }
    public CodePush(Brain b, string dir) { _b = b; Dir = Root(dir) is { Length: > 0 } r ? r : Path.GetFullPath(dir); }
    private static string Root(string dir) { for (var d = new DirectoryInfo(dir); d != null; d = d.Parent) if (Directory.Exists(Path.Combine(d.FullName, ".git")) || File.Exists(Path.Combine(d.FullName, ".git"))) return d.FullName; return ""; }
    private const long Big = 50L << 20, Huge = 100L << 20;

    // ---- what each kind of project can make again ----
    private static IEnumerable<string> Heavy(string dir)
    {
        bool Any(string p) => Directory.EnumerateFiles(dir, p).Any(); foreach (var x in new[] { "node_modules", "bower_components", ".next", ".nuxt", ".svelte-kit", ".turbo", ".parcel-cache", ".gradle", ".dart_tool", ".venv", "__pycache__", ".pytest_cache", ".wrangler" }) yield return x;
        if (Any("package.json")) { yield return "dist"; yield return "build"; } if (Any("*.gradle") || Any("*.gradle.kts") || Any("pubspec.yaml")) yield return "build"; if (Any("*.csproj") || Any("*.sln") || Any("*.slnx")) { yield return "bin"; yield return "obj"; }
        if (Any("Cargo.toml") || Any("pom.xml")) yield return "target"; if (Any("*.uproject")) foreach (var x in new[] { "Binaries", "Intermediate", "Saved", "DerivedDataCache" }) yield return x; if (Directory.Exists(Path.Combine(dir, "ProjectSettings"))) foreach (var x in new[] { "Library", "Temp", "Logs" }) yield return x; if (Any("requirements.txt") || Any("pyproject.toml")) yield return "venv";
    }
    /// <summary>Those of them that are not on GitHub and so never need to be.</summary>
    private List<string> Again() { var there = G(60, "ls-files", "-z").Out.Split('\0').SelectMany(f => f.Split('/').SkipLast(1)).ToHashSet(); return Heavy(Dir).Distinct().Where(h => !there.Contains(h)).ToList(); }
    private const string Mark = "# Added by Pebbles: can be made again, or private";
    private void Ignore(IEnumerable<string> lines)
    {
        var p = Path.Combine(Dir, ".gitignore"); var old = File.Exists(p) ? File.ReadAllText(p) : ""; var has = old.Split('\n').Select(x => x.Trim()).ToHashSet(); var add = lines.Where(x => !has.Contains(x)).Distinct().ToList(); if (add.Count == 0) return;
        File.WriteAllText(p, old + (old == "" || old.EndsWith('\n') ? "" : "\n") + (has.Contains(Mark) ? "" : (old == "" ? "" : "\n") + Mark + "\n") + string.Join("\n", add) + "\n");
    }
    private static string Escape(string path) => "/" + Regex.Replace(path, @"([\[\]*?!#\\ ])", @"\$1");

    // ---- looking ----
    public bool IsRepo => Directory.Exists(Path.Combine(Dir, ".git")) || File.Exists(Path.Combine(Dir, ".git"));
    public Look See(bool ask = false)
    {
        if (!IsRepo) return new(false, "", "", new(), new(), 0, 0, ""); if (ask) G(60, "fetch", "-q", "origin");
        var branch = G(10, "symbolic-ref", "-q", "--short", "HEAD").Out.Trim(); var remote = Remote(); var (files, kept) = Changes(); int ahead = 0, behind = 0;
        if (branch != "" && G(20, "rev-list", "--left-right", "--count", $"HEAD...refs/remotes/origin/{branch}") is { Code: 0 } c && Regex.Match(c.Out, @"(\d+)\s+(\d+)") is { Success: true } m) { ahead = int.Parse(m.Groups[1].Value); behind = int.Parse(m.Groups[2].Value); }
        return new(true, branch, remote, files, kept, ahead, behind, Stuck(branch));
    }
    private string Remote() => G(10, "remote", "get-url", "origin") is { Code: 0 } r ? Regex.Replace(r.Out.Trim(), @"(?<=://)[^/@]+@", "") : "";
    private string Stuck(string branch)
    {
        var d = G(10, "rev-parse", "--absolute-git-dir").Out.Trim(); if (new[] { "MERGE_HEAD", "rebase-merge", "rebase-apply", "CHERRY_PICK_HEAD", "REVERT_HEAD" }.Any(x => File.Exists(Path.Combine(d, x)) || Directory.Exists(Path.Combine(d, x)))) return "Two versions are being put together here. Finish that first.";
        if (File.Exists(Path.Combine(d, "index.lock"))) return "Another program is using Git here."; return branch == "" ? "This folder is on no branch. Choose one first." : "";
    }
    /// <summary>Changed files that may go out, and those that stay here with the reason.</summary>
    private (List<string> Files, List<Held> Kept) Changes()
    {
        var files = new List<string>(); var kept = new List<Held>(); var fine = Set().Fine; var z = G(60, new[] { "status", "--porcelain=v1", "-z", "--untracked-files=all", "--no-renames", "--", "." }.Concat(Again().Select(h => $":(exclude,glob)**/{h}/**")).ToArray()).Out.Split('\0'); if (z.Length > 20_000) throw new Problem("More than 20,000 files have changed. Check with Git what they are first.");
        foreach (var x in z.Where(x => x.Length > 3))
        {
            var f = x[3..]; var full = Path.Combine(Dir, f.Replace('/', Path.DirectorySeparatorChar)); if (!File.Exists(full)) { files.Add(f); continue; } var i = new FileInfo(full);
            if (i.Length > Huge) { kept.Add(new(f, "huge")); continue; } if ((CodeMap.Secret(f) || i.Length > Big || Keys(i)) && !fine.Contains(Print(f, i))) { kept.Add(new(f, i.Length > Big ? "big" : "key")); continue; } files.Add(f);
        }
        return (files, kept);
    }
    private static string Print(string f, FileInfo i) => AppPaths.Hash($"{f}|{i.Length}|{i.LastWriteTimeUtc.Ticks}", 16);
    private static readonly Regex Sample = new("example|sample|template|dummy|your[_-]?|xxxx|changeme|placeholder|<[^>]+>", RegexOptions.IgnoreCase);
    private static bool Keys(FileInfo i)
    {
        if (i.Length is 0 or > 1_500_000 || Regex.IsMatch(i.Name, @"(?:\.lock|-lock\.json|-lock\.yaml|\.min\.js|\.map|\.svg|go\.sum)$", RegexOptions.IgnoreCase)) return false;
        try { var b = File.ReadAllBytes(i.FullName); if (b.AsSpan(0, Math.Min(b.Length, 4000)).Contains((byte)0)) return false; var found = new List<VaultSecret>(); Scrubber.Clean(Encoding.UTF8.GetString(b), found); return found.Any(s => s.Category != "Password" && !Sample.IsMatch(s.Value)); } catch (IOException) { return true; }
    }
    /// <summary>Folders a tool can make again, that are on GitHub already.</summary>
    public List<string> Waste() => !IsRepo ? new() : G(30, new[] { "ls-files", "-z", "--" }.Concat(Heavy(Dir).Where(x => x is not ("dist" or "build" or "bin")).Distinct().Select(x => $":(glob)**/{x}/**")).ToArray()).Out.Split('\0').Where(f => f != "").Select(f => { var p = f.Split('/'); var h = Heavy(Dir).ToHashSet(); return string.Join("/", p.Take(Array.FindIndex(p, h.Contains) + 1)); }).Distinct().Take(20).ToList();
    /// <summary>Takes such folders out of GitHub from now on. On this PC they stay.</summary>
    public void Drop(List<string> dirs) => Alone(() =>
    {
        Branch(); G(20, "reset", "-q"); Must(G(120, new[] { "--literal-pathspecs", "rm", "-r", "-q", "--cached", "--" }.Concat(dirs).ToArray())); Ignore(dirs.Select(d => d.Split('/')[^1] + "/"));
        Must(G(20, "add", "--", ".gitignore")); Must(G(120, Me().Concat(new[] { "commit", "-q", "-m", "Take out folders that can be made again" }).ToArray())); return 0;
    });
    /// <summary>The user looked at these files and wants them out anyway.</summary>
    public void Fine(IEnumerable<Held> l) => Change(x => x.Fine = x.Fine.Concat(l.Where(h => h.Kind is "key" or "big").Select(h => Print(h.File, new FileInfo(Path.Combine(Dir, h.File))))).Distinct().TakeLast(500).ToList());

    // ---- settings of this folder ----
    public CodeFolder Set() => _b.Settings().Code.FirstOrDefault(c => c.Dir.Equals(Dir, StringComparison.OrdinalIgnoreCase)) ?? new() { Dir = Dir };
    private static readonly object Gate = new();
    public void Change(Action<CodeFolder> edit) { lock (Gate) { var s = _b.Settings(); var c = s.Code.FirstOrDefault(c => c.Dir.Equals(Dir, StringComparison.OrdinalIgnoreCase)); if (c == null) s.Code.Add(c = new() { Dir = Dir }); edit(c); _b.SaveSettings(s); } }
    /// <summary>Pushing to such a project puts a website online each time.</summary>
    public string Site => new[] { ("netlify.toml", "Netlify"), (".netlify", "Netlify"), ("vercel.json", "Vercel"), (".vercel", "Vercel") }.Where(x => File.Exists(Path.Combine(Dir, x.Item1)) || Directory.Exists(Path.Combine(Dir, x.Item1))).Select(x => x.Item2).FirstOrDefault() ?? "";

    // ---- doing ----
    /// <summary>Makes a private repository for a folder that has none, or uses the one it has.</summary>
    public void Begin(string name)
    {
        if (!IsRepo) Must(G(20, "init", "-q", "-b", "main")); if (Remote() != "") return; var a = new Accounts(_b); a.Use(null); var r = a.CreateEmpty(name); Must(G(10, "remote", "add", "origin", r.Url.StartsWith("https://github.com/") ? r.Url + ".git" : r.Url));
    }
    /// <summary>One version of the changed files, sent to GitHub. Returns what happened, in a sentence.</summary>
    public string Save(string note = "") => Alone(() =>
    {
        var branch = Branch(); Ignore(Again().Where(h => Directory.EnumerateDirectories(Dir, h, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint }).Any()).Select(h => h + "/"));
        var (files, kept) = Changes(); Ignore(kept.Where(k => k.Kind == "key" && CodeMap.Secret(k.File) && G(10, "ls-files", "--", k.File).Out == "").Select(k => Escape(k.File))); if (kept.Count > 0) (files, kept) = Changes();
        if (files.Count > 0)
        {
            G(20, "reset", "-q"); // only what was checked goes in
            foreach (var part in files.Chunk(200)) Must(G(120, new[] { "--literal-pathspecs", "add", "-A", "--" }.Concat(part).ToArray()));
            if (G(30, "diff", "--cached", "--quiet").Code != 0) Must(G(120, Me().Concat(new[] { "commit", "-q", "-m", note.Trim() != "" ? Brain.First(note, 200) : Words(files) }).ToArray()));
        }
        var sent = Send(branch); Change(x => x.Last = DateTime.Now); var left = kept.Count == 0 ? "" : $" {kept.Count} {(kept.Count == 1 ? "file stays" : "files stay")} on this PC.";
        return (sent ? files.Count == 0 ? "Sent to GitHub." : $"{files.Count} {(files.Count == 1 ? "file" : "files")} saved to GitHub." : "Everything is on GitHub already.") + left;
    });
    private static string Words(List<string> f) { var n = f.Select(x => x.Split('/')[^1]).Distinct().ToList(); return "Update " + string.Join(", ", n.Take(3)) + (n.Count > 3 ? $" and {n.Count - 3} more" : ""); }
    private bool Send(string branch)
    {
        if (G(10, "rev-parse", "-q", "--verify", "HEAD").Code != 0) return false;
        for (int i = 0; ; i++)
        {
            if (G(10, "rev-parse", "-q", "--verify", $"refs/remotes/origin/{branch}") is { Code: 0 } r && G(10, "rev-list", "--count", $"refs/remotes/origin/{branch}..HEAD").Out.Trim() == "0") return i > 0;
            var p = G(600, "push", "-q", "-u", "origin", $"HEAD:refs/heads/{branch}"); if (p.Code == 0) return true;
            if (i < 3 && Regex.IsMatch(p.Err, "rejected|non-fast-forward|fetch first", RegexOptions.IgnoreCase) && !Regex.IsMatch(p.Err, "GH\\d{3}|protected|hook declined", RegexOptions.IgnoreCase)) { Join(branch); continue; } throw Fail(p.Err);
        }
    }
    /// <summary>Brings a teammate's work in. When both changed the same lines, everything stays as it was.</summary>
    private void Join(string branch)
    {
        Must(G(300, "fetch", "-q", "origin", $"+refs/heads/{branch}:refs/remotes/origin/{branch}")); var m = G(120, Me().Concat(new[] { "merge", "-q", "--no-edit", $"refs/remotes/origin/{branch}" }).ToArray()); if (m.Code == 0) return;
        var clash = G(20, "diff", "--name-only", "--diff-filter=U").Out.Split('\n').Where(x => x.Trim() != "").ToList(); if (clash.Count > 0) { G(30, "merge", "--abort"); throw new Problem($"You and a teammate both changed {string.Join(", ", clash.Take(3))}{(clash.Count > 3 ? $" and {clash.Count - 3} more" : "")}. Nothing was overwritten. Ask your AI to put the two versions together, or do it with Git."); }
        if (m.Err.Contains("would be overwritten")) throw new Problem("A teammate changed files that you have not saved yet. Press Save to GitHub first."); throw new Problem("The two versions could not be put together. " + Brain.First(Scrubber.Clean(m.Err), 160));
    }
    /// <summary>Gets what teammates sent. True when something came.</summary>
    public bool Get() => Alone(() => { var b = Branch(); var was = G(10, "rev-parse", "-q", "--verify", "HEAD").Out; Join(b); return G(10, "rev-parse", "-q", "--verify", "HEAD").Out != was; });
    public List<string> Log(int n) => G(20, "log", $"-{n}", "--date=format-local:%d %b, %H:%M", "--pretty=%cd  %an: %s") is { Code: 0 } l ? l.Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList() : new();
    public List<string> Branches() => G(20, "for-each-ref", "--format=%(refname)", "refs/heads", "refs/remotes/origin").Out.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(x => Regex.Replace(x.Trim(), "^refs/(?:heads|remotes/origin)/", "")).Where(x => x is not ("HEAD" or "pebbles-sync")).Distinct().Order().ToList();
    /// <summary>Changes to a branch, or makes it. Unsaved work comes along or the change is refused; it is never lost.</summary>
    public void Go(string branch) => Alone(() =>
    {
        branch = Regex.Replace(branch.Trim(), @"\s+", "-"); if (branch.StartsWith('-') || G(10, "check-ref-format", "--branch", branch).Code != 0) throw new Problem("This name does not work for a branch. Use letters, numbers and dashes.");
        var r = Branches().Contains(branch) ? G(60, "switch", "-q", branch) : G(60, "switch", "-q", "-c", branch); if (r.Code != 0) throw new Problem(r.Err.Contains("would be overwritten") ? "Save your changes first, then change the branch." : Brain.First(Scrubber.Clean(r.Err), 200)); return 0;
    });

    // ---- by itself ----
    /// <summary>One turn: gets what is new, sends what has been quiet for three minutes, at most every ten minutes. Returns a sentence when something happened.</summary>
    public string? Turn(int quiet = 180, int every = 600)
    {
        if (!IsRepo) return null; var url = Remote(); if (url == "") return null; var branch = G(10, "symbolic-ref", "-q", "--short", "HEAD").Out.Trim(); if (Stuck(branch) != "") return null;
        var (files, _) = Changes(); var last = files.Select(f => Path.Combine(Dir, f)).Where(File.Exists).Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max(); if (DateTime.UtcNow - last < TimeSpan.FromSeconds(quiet)) return null; // still being worked on
        TeamSync.MustBePrivate(url); G(120, "fetch", "-q", "origin"); var s = See(); bool sent = Set().Last is { } t && DateTime.Now - t < TimeSpan.FromSeconds(every);
        if (files.Count == 0 && s.Ahead == 0) { if (s.Behind == 0) return null; return Get() ? "New code from your team is here." : null; } return sent ? null : Save();
    }

    // ---- Git ----
    private string Branch() { if (!IsRepo) throw new Problem("This folder is not on GitHub yet."); var b = G(10, "symbolic-ref", "-q", "--short", "HEAD").Out.Trim(); var x = Stuck(b); return x != "" ? throw new Problem(x) : Remote() == "" ? throw new Problem("This folder is not on GitHub yet.") : b; }
    private string[]? _me;
    private string[] Me() { if (_me != null) return _me; if (G(10, "config", "user.email").Out.Trim() != "") return _me = Array.Empty<string>(); var u = Accounts.Login() is { Length: > 0 } l ? l : "Pebbles"; return _me = new[] { "-c", "user.name=" + u, "-c", $"user.email={u}@users.noreply.github.com" }; }
    private T Alone<T>(Func<T> f) { T r = default!; Exception? err = null; if (!AppPaths.Locked("code-" + AppPaths.Hash(Dir.ToLowerInvariant()), 1000, () => { try { r = f(); } catch (Exception e) { err = e; } })) throw new Problem("Pebbles is already working on this folder."); if (err != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(err); return r; }
    private static void Must(Git.Result r) { if (r.Code != 0) throw Fail(r.Err); }
    private static Problem Fail(string e)
    {
        if (Regex.IsMatch(e, "GH013|push protection|secret", RegexOptions.IgnoreCase)) return new("GitHub found a key in this code and refused it. Take the key out, or ask your AI to.");
        if (Regex.IsMatch(e, "GH001|exceeds GitHub", RegexOptions.IgnoreCase)) return new("An older version in this folder holds a file larger than 100 MB, so GitHub refuses it. Ask your AI to take it out of the Git history.");
        if (e.Contains("GH007")) return new("GitHub keeps your mail address private and refused this version because it holds it. On GitHub, open Settings, Emails, and copy the noreply address into Git, or allow it there.");
        if (Regex.IsMatch(e, "GH006|protected branch", RegexOptions.IgnoreCase)) return new("This branch is protected on GitHub. Make a new branch and save there.");
        if (Regex.IsMatch(e, "Authentication failed|could not read (?:Username|Password)|terminal prompts|interactivity", RegexOptions.IgnoreCase)) return new("GitHub wants you to sign in once more. Press Save to GitHub and sign in when the browser opens.");
        if (Regex.IsMatch(e, "not found|403|denied", RegexOptions.IgnoreCase)) return new("Your GitHub account may not write to this repository."); if (Regex.IsMatch(e, "couldn't find remote ref", RegexOptions.IgnoreCase)) return new("Nothing was saved on this branch yet.");
        if (Regex.IsMatch(e, "resolve host|timed out|unable to access|Connection", RegexOptions.IgnoreCase)) return new("Could not reach GitHub. Check the internet connection."); return new("Git reported: " + Brain.First(Scrubber.Clean(e), 200));
    }
    private Git.Result G(int seconds, params string[] args)
    {
        var i = new ProcessStartInfo(Git.Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardErrorEncoding = Encoding.UTF8, StandardOutputEncoding = Encoding.UTF8, WorkingDirectory = Dir };
        foreach (var k in i.Environment.Keys.Where(k => k.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToList()) i.Environment.Remove(k); i.Environment["GIT_TERMINAL_PROMPT"] = "0"; i.Environment["LC_ALL"] = "C"; i.Environment["GIT_OPTIONAL_LOCKS"] = "0"; if (!Ask) i.Environment["GCM_INTERACTIVE"] = "never";
        foreach (var a in Git.SignIn().Concat(new[] { "-c", "core.quotepath=false", "-c", "core.longpaths=true" }).Concat(args)) i.ArgumentList.Add(a);
        Process p; try { p = Process.Start(i)!; } catch (System.ComponentModel.Win32Exception) { throw new Problem("Git is missing. Install Pebbles again with Pebbles-Setup.exe."); }
        using (p) { p.StandardInput.Close(); var o = p.StandardOutput.ReadToEndAsync(); var e = p.StandardError.ReadToEndAsync(); if (!p.WaitForExit(seconds * 1000)) { p.Kill(true); return new(-1, "", "timed out"); } return new(p.ExitCode, o.Result, e.Result); }
    }
}
