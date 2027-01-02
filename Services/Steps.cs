using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Data.Sqlite;

namespace Pebbles.Services;

/// <summary>One thing an AI did or thought between two messages.</summary>
public class Step
{
    /// <summary>"change", "think" or "run".</summary>
    public string Kind { get; set; } = "";
    public string Ts { get; set; } = "";
    public string File { get; set; } = "";
    public string Text { get; set; } = "";
}
public class SharedSteps { public string Chat { get; set; } = ""; public List<Step> Steps { get; set; } = new(); }

/// <summary>
/// What the AI apps write down about their work: changed files, commands, and the short notes on their thinking. Kept apart from the messages, so search and counts stay as they are.
/// Only of the last month, and never of a chat with personal parts.
/// </summary>
public static class Steps
{
    public const string Table = "CREATE TABLE IF NOT EXISTS steps(k TEXT PRIMARY KEY, chat TEXT, ts TEXT, kind TEXT, file TEXT, text TEXT); CREATE INDEX IF NOT EXISTS steps_chat ON steps(chat,ts);";
    private const int Keep = 600;
    private static readonly TimeSpan Age = TimeSpan.FromDays(30);

    private static string S(JsonElement e, params string[] names) { if (e.ValueKind == JsonValueKind.Object) foreach (var n in names) if (e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String && v.GetString() is { Length: > 0 } s) return s; return ""; }
    private static string Cut(string s, int max) => s.Length <= max ? s : s[..max] + $"\n[{s.Length - max:N0} more characters]";
    private static string Lines(string s, string sign, int max) => s.Trim('\r', '\n') is { Length: > 0 } t ? string.Join("\n", Cut(Scrubber.Clean(t.Length > 100_000 ? t[..100_000] : t), max).Split('\n').Select(l => sign + l.TrimEnd('\r'))) : "";

    public static void Think(List<(string K, Step S)> to, DateTime at, string key, string text) { if (text.Trim() != "" && DateTime.Now - at < Age) to.Add((key, new() { Kind = "think", Ts = Brain.D(at), Text = Cut(Scrubber.Clean(text.Trim()), 2000) })); }
    /// <summary>Understands the tools of Claude, Antigravity, Codex and other AI apps: file edits, commands, file reads and code searches.</summary>
    public static void Tool(List<(string K, Step S)> to, DateTime at, string key, string name, JsonElement a)
    {
        if (DateTime.Now - at >= Age) return; if (a.ValueKind == JsonValueKind.String) { var raw = a.GetString() ?? ""; try { using var d = JsonDocument.Parse(raw); a = d.RootElement.Clone(); } catch (JsonException) { Patch(to, at, key, raw); return; } }
        if (a.ValueKind != JsonValueKind.Object) return; name = name.ToLowerInvariant();
        void Change(string path, string text) { if (path != "" && Name(path) is { Length: > 0 } f) to.Add(($"{key}/{to.Count}", new() { Kind = "change", Ts = Brain.D(at), File = f, Text = CodeMap.Secret(path) ? "This file can hold keys, so its content is not shown." : text })); }
        static string Both(string old, string now) => string.Join("\n", new[] { Lines(old, "- ", 900), Lines(now, "+ ", 1500) }.Where(x => x != ""));
        if (S(a, "patch", "input") is { } p && p.Contains("*** Begin Patch")) { Patch(to, at, key, p); return; }
        if (name is "run_command" or "bash" or "powershell" or "shell" or "exec_command")
        {
            var c = S(a, "CommandLine", "command", "cmd"); if (c.Contains("*** Begin Patch")) { Patch(to, at, key, c); return; } if (c == "") return;
            to.Add((key, new() { Kind = "run", Ts = Brain.D(at), Text = string.Join("\n", new[] { S(a, "toolSummary", "description"), Cut(Scrubber.Clean(c), 500) }.Where(x => x != "")) })); return;
        }
        if (name is "read_file" or "view_file" or "view_file_outline" or "view_code_item" or "read" or "list_dir")
        {
            var rp = S(a, "file_path", "TargetFile", "Path", "AbsolutePath", "File", "DirectoryPath");
            if (rp == "" || CodeMap.Secret(rp) || Name(rp) is not { Length: > 0 } rf) return;
            var span = a.TryGetProperty("StartLine", out var s1) && s1.ValueKind == JsonValueKind.Number
                ? $":{s1}{(a.TryGetProperty("EndLine", out var e1) && e1.ValueKind == JsonValueKind.Number ? "-" + e1 : "")}" : "";
            var sym = S(a, "NodePath", "ItemName");
            to.Add(($"{key}/{to.Count}", new() { Kind = "think", Ts = Brain.D(at), File = rf, Text = Cut(Scrubber.Clean($"Read {rf}{span}{(sym != "" ? " " + sym : "")}"), 240) }));
            return;
        }
        if (name is "grep_search" or "find_by_name" or "grep" or "glob" or "ripgrep" or "search_code")
        {
            var sq = S(a, "Query", "Pattern", "pattern", "query", "SearchQuery");
            var sp = S(a, "SearchPath", "SearchDirectory", "Directory", "Path");
            if (sq == "" && sp == "") return;
            var sf = sp != "" && !CodeMap.Secret(sp) ? Name(sp) : "";
            to.Add(($"{key}/{to.Count}", new() { Kind = "think", Ts = Brain.D(at), File = sf, Text = Cut(Scrubber.Clean($"{name}: {sq} {sf}".Trim()), 240) }));
            return;
        }
        if (!Regex.IsMatch(name, "edit|write|replace")) return; var path2 = S(a, "file_path", "TargetFile", "Path", "AbsolutePath", "notebook_path");
        var parts = a.TryGetProperty("edits", out var l) || a.TryGetProperty("ReplacementChunks", out l) ? l : default;
        if (parts.ValueKind == JsonValueKind.Array) Change(path2, string.Join("\n\n", parts.EnumerateArray().Take(12).Select(x => Both(S(x, "old_string", "TargetContent", "Target"), S(x, "new_string", "ReplacementContent", "Replacement")))));
        else Change(path2, Both(S(a, "old_string", "TargetContent", "Target"), S(a, "new_string", "ReplacementContent", "Replacement", "content", "Content", "CodeContent", "new_source")));
    }
    private static void Patch(List<(string K, Step S)> to, DateTime at, string key, string patch)
    {
        foreach (Match m in Regex.Matches(patch, @"\*\*\* (Update|Add|Delete) File: (.+?)\r?\n(.*?)(?=\*\*\* (?:Update|Add|Delete|End)|\z)", RegexOptions.Singleline))
            if (Name(m.Groups[2].Value) is { Length: > 0 } f) to.Add(($"{key}/{to.Count}", new() { Kind = "change", Ts = Brain.D(at), File = f, Text = CodeMap.Secret(m.Groups[2].Value) ? "This file can hold keys, so its content is not shown." : m.Groups[1].Value == "Delete" ? "Deleted" : Cut(Scrubber.Clean(m.Groups[3].Value.Trim()), 2400) }));
    }
    /// <summary>The path inside its project, never the folders of this PC. The apps' own plans and task lists are not code.</summary>
    private static string Name(string path)
    {
        path = AppPaths.P(path.Trim().Replace("file:///", "").Replace('/', '\\')); if (Regex.IsMatch(path, @"\.gemini[\\/]antigravity(?:-ide)?[\\/]brain|[\\/]\.claude[\\/]|[\\/]Temp[\\/]", RegexOptions.IgnoreCase)) return "";
        if (Importer.Repo(path, true) is { Length: > 0 } r) return Path.GetRelativePath(r, Path.GetFullPath(path)).Replace('\\', '/');
        var p = path.Split('\\', '/').Where(x => x != "").ToArray(); return Path.IsPathFullyQualified(path) ? string.Join("/", p.TakeLast(Math.Min(2, Math.Max(1, p.Length - 3)))) : string.Join("/", p);
    }

    public static void Save(SqliteConnection c, SqliteTransaction t, string chat, List<(string K, Step S)> l)
    {
        if (l.Count == 0) return; int n = 0; foreach (var (k, s) in l) n += Put(c, t, chat, k, s);
        if (n > 0) { using var q = Brain.Cmd(c, $"DELETE FROM steps WHERE chat=$c AND k NOT IN (SELECT k FROM steps WHERE chat=$c ORDER BY ts DESC, rowid DESC LIMIT {Keep})", ("$c", chat)); q.Transaction = t; q.ExecuteNonQuery(); }
    }
    private static int Put(SqliteConnection c, SqliteTransaction t, string chat, string k, Step s) { using var q = Brain.Cmd(c, "INSERT OR IGNORE INTO steps VALUES($k,$c,$t,$d,$f,$x)", ("$k", k), ("$c", chat), ("$t", s.Ts), ("$d", s.Kind), ("$f", s.File), ("$x", s.Text)); q.Transaction = t; return q.ExecuteNonQuery(); }
    /// <summary>Personal chats keep no notes on the work done in them.</summary>
    public const string Tidy = "DELETE FROM steps WHERE chat NOT IN (SELECT id FROM chats) OR chat IN (SELECT s.chat FROM sec s JOIN chats c ON c.id=s.chat WHERE s.s='personal' AND c.member='')";

    public static Dictionary<string, int> Count(Brain b) { using var c = b.Open(); using var q = Brain.Cmd(c, "SELECT chat,COUNT(*) FROM steps GROUP BY chat"); using var r = q.ExecuteReader(); var d = new Dictionary<string, int>(); while (r.Read()) d[r.GetString(0)] = r.GetInt32(1); return d; }

    /// <summary>Ready to send, in parts of ten minutes: a finished part never changes, so it is sent once.</summary>
    public static IEnumerable<(string Part, SharedSteps Steps)> Packs(Brain b, string chat) => b.Steps(chat).GroupBy(s => s.Ts.Length > 15 ? s.Ts[..15] : s.Ts).Select(g => (g.Key, new SharedSteps { Chat = chat, Steps = g.Select(s => new Step { Kind = s.Kind, Ts = s.Ts, File = Scrubber.ForShare(s.File), Text = Scrubber.ForShare(s.Text) }).ToList() }));
    /// <summary>One ten-minute part of a teammate's steps, from the live way.</summary>
    public static void ReceivePart(SqliteConnection c, SqliteTransaction t, string chat, string slot, List<Step> l)
    {
        using (var q = Brain.Cmd(c, "DELETE FROM steps WHERE chat=$c AND substr(ts,1,15)=$s", ("$c", chat), ("$s", slot))) { q.Transaction = t; q.ExecuteNonQuery(); }
        int i = 0; foreach (var s in l.Where(s => s is { Kind: "change" or "think" or "run", Ts: not null } && s.Ts.StartsWith(slot, StringComparison.Ordinal)).Take(Keep)) Put(c, t, chat, $"{chat}/{slot}/{i++}", new() { Kind = s.Kind, Ts = s.Ts, File = Brain.First(Scrubber.Clean(s.File ?? ""), 200), Text = Scrubber.Clean(Cut(s.Text ?? "", 6000)) });
    }
    /// <summary>A teammate's steps. Cleaned again, like their messages.</summary>
    public static bool Receive(SqliteConnection c, SqliteTransaction t, string chat, List<Step> l)
    {
        l = l.Where(s => s is { Kind: "change" or "think" or "run", Ts: not null }).OrderBy(s => s.Ts, StringComparer.Ordinal).TakeLast(Keep).ToList();
        string now; using (var q = Brain.Cmd(c, "SELECT COUNT(*)||COALESCE(MAX(ts),'') FROM steps WHERE chat=$c", ("$c", chat))) { q.Transaction = t; now = q.ExecuteScalar() as string ?? ""; } if (now == l.Count + (l.Count == 0 ? "" : l[^1].Ts)) return false;
        using (var q = Brain.Cmd(c, "DELETE FROM steps WHERE chat=$c", ("$c", chat))) { q.Transaction = t; q.ExecuteNonQuery(); }
        int i = 0; foreach (var s in l) Put(c, t, chat, $"{chat}/{i++}", new() { Kind = s.Kind, Ts = s.Ts, File = Brain.First(Scrubber.Clean(s.File ?? ""), 200), Text = Scrubber.Clean(Cut(s.Text ?? "", 6000)) }); return true;
    }
}
