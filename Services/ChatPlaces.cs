using System.IO;
using System.Text.RegularExpressions;

namespace Pebbles.Services;

/// <summary>Chat folders the person added, for apps that keep their chats somewhere else than usual. Only read, never changed.</summary>
public static class ChatPlaces
{
    public class Problem : Exception { public Problem(string m) : base(m) { } }
    /// <param name="Kind">claude: Dir holds the project folders. codex: Dir holds the sessions. antigravity: Dir holds "brain" and "conversations".</param>
    public record Place(string Kind, string Dir)
    {
        public string App => Kind switch { "claude" => "Claude Code", "codex" => "Codex", _ => Dir.EndsWith("-ide", StringComparison.OrdinalIgnoreCase) ? "Antigravity IDE" : "Antigravity" };
    }
    public record Row(string Dir, string About) { public string Label => $"Remove {Dir}"; }
    private static readonly Regex Id = new("^[0-9a-f]{8}-[0-9a-f-]{27}$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly string[] Inside = { "", ".claude", ".codex", @".gemini\antigravity", @".gemini\antigravity-ide", "antigravity", "antigravity-ide" };
    private static readonly string[] Usual = { @".claude\projects", @".codex\sessions", @".codex\archived_sessions", @".gemini\antigravity", @".gemini\antigravity-ide" };

    /// <summary>The chat folders in the folder a person chose. They may choose the app's folder, the one above it or the one with the chats.</summary>
    public static List<Place> In(string dir)
    {
        var l = new List<Place>(); if (!Directory.Exists(dir)) return l; dir = Full(dir);
        try
        {
            var tops = Inside.Select(x => x == "" ? dir : Path.Combine(dir, AppPaths.P(x))).ToList();
            if (Path.GetFileName(dir).ToLowerInvariant() is "brain" or "conversations" && Path.GetDirectoryName(dir) is { } up) tops.Add(up);
            foreach (var t in tops.Where(Directory.Exists))
            {
                if (Claude(Path.Combine(t, "projects"))) l.Add(new("claude", Path.Combine(t, "projects")));
                foreach (var s in new[] { "sessions", "archived_sessions" }) if (Codex(Path.Combine(t, s))) l.Add(new("codex", Path.Combine(t, s)));
                if (Antigravity(t)) l.Add(new("antigravity", t));
            }
            if (l.Count == 0 && Claude(dir)) l.Add(new("claude", dir)); if (l.Count == 0 && Codex(dir)) l.Add(new("codex", dir));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Write(e); }
        return l;
    }
    /// <summary>All added places that are there now, without those Pebbles reads anyway.</summary>
    public static List<Place> All(Brain b) => b.Settings().ChatFolders.SelectMany(In).Where(p => !IsUsual(p)).DistinctBy(p => p.Dir, StringComparer.OrdinalIgnoreCase).ToList();
    public static List<Row> Rows(Brain b) => b.Settings().ChatFolders.Select(d => new Row(d, In(d) is { Count: > 0 } l ? Names(l) : "Not found right now")).ToList();

    /// <summary>Adds a folder and says what is in it. Throws a Problem with the reason when it cannot be used.</summary>
    public static string Add(Brain b, string dir)
    {
        dir = Full(dir); var found = In(dir);
        if (found.Count == 0) throw new Problem("There are no Claude Code, Codex or Antigravity chats in this folder.");
        if (found.All(IsUsual)) throw new Problem("Pebbles already reads this folder by itself.");
        var s = b.Settings(); if (s.ChatFolders.Contains(dir, StringComparer.OrdinalIgnoreCase)) throw new Problem("This folder is already in the list.");
        s.ChatFolders.Add(dir); b.SaveSettings(s); return Names(found.Where(p => !IsUsual(p)));
    }
    public static void Remove(Brain b, string dir) { var s = b.Settings(); s.ChatFolders.RemoveAll(d => d.Equals(dir, StringComparison.OrdinalIgnoreCase)); b.SaveSettings(s); }

    private static string Names(IEnumerable<Place> l) => string.Join(", ", l.Select(p => p.App).Distinct()) + " chats";
    private static string Full(string dir) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(dir));
    private static bool IsUsual(Place p) => Usual.Select(u => Full(Path.Combine(AppPaths.Home, AppPaths.P(u)))).Any(u => (p.Dir + Path.DirectorySeparatorChar).StartsWith(u + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase));
    private static IEnumerable<string> Files(string dir, string pattern, int depth) => Directory.Exists(dir) ? Directory.EnumerateFiles(dir, pattern, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = depth, IgnoreInaccessible = true }) : Array.Empty<string>();
    private static bool Codex(string dir) => Files(dir, "rollout-*.jsonl", 3).Any();
    private static bool Claude(string dir) => Files(dir, "*.jsonl", 1).Where(f => !Path.GetFileName(f).StartsWith("rollout-", StringComparison.OrdinalIgnoreCase)).Take(20).Any(f =>
    {
        try { using var r = new StreamReader(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete)); for (int i = 0; i < 20 && r.ReadLine() is { } x; i++) if (x.Contains("\"sessionId\"") || x.Contains("\"uuid\"") && x.Contains("\"message\"")) return true; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return false;
    });
    private static bool Antigravity(string dir)
    {
        if (File.Exists(Path.Combine(dir, "conversation_summaries.db"))) return true; var brain = Path.Combine(dir, "brain"); var old = Path.Combine(dir, "conversations");
        return Directory.Exists(brain) && Directory.EnumerateDirectories(brain).Any(d => Id.IsMatch(Path.GetFileName(d)) && Directory.Exists(Path.Combine(d, ".system_generated"))) || Directory.Exists(old) && Directory.EnumerateFiles(old, "*.db").Any(f => Id.IsMatch(Path.GetFileNameWithoutExtension(f)));
    }
}
