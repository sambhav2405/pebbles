using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pebbles.Services;

/// <summary>Adds Pebbles to an AI app's own settings. Keeps a copy of the old file and leaves other servers alone.</summary>
public static class Connect
{
    public record App(string Name, string Folder, string Config, bool Toml = false, string Key = "mcpServers")
    {
        public bool Installed => Directory.Exists(Folder) || File.Exists(Folder);
        public bool Connected { get { try { return File.Exists(Config) && File.ReadAllText(Config).Contains("pebbles-ai-brain"); } catch { return false; } } }
    }
    private static string H(string p) => Path.Combine(AppPaths.Home, AppPaths.P(p));
    public static List<App> Apps() => new()
    {
        new("Claude Code", H(".claude"), H(".claude.json")),
        new("Codex", H(".codex"), H(@".codex\config.toml"), true),
        new("Antigravity", H(".gemini"), H(@".gemini\config\mcp_config.json")),
        new("Cursor", H(".cursor"), H(@".cursor\mcp.json")),
        new("Gemini CLI", H(@".gemini\tmp"), H(@".gemini\settings.json")),
        new("Windsurf", H(@".codeium\windsurf"), H(@".codeium\windsurf\mcp_config.json")),
        new("VS Code", Path.Combine(AppPaths.Roaming, "Code", "User"), Path.Combine(AppPaths.Roaming, "Code", "User", "mcp.json"), Key: "servers"),
        new("Claude Desktop", Path.Combine(AppPaths.Roaming, "Claude"), Path.Combine(AppPaths.Roaming, "Claude", "claude_desktop_config.json")),
    };
    // the Store folder changes with every update, its alias does not
    public static string Exe => AppPaths.Packaged ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WindowsApps", "Pebbles.exe") : Environment.ProcessPath ?? "Pebbles.exe";
    public static string Manual() => new JsonObject { ["mcpServers"] = new JsonObject { ["pebbles-ai-brain"] = Entry("") } }.ToJsonString(Brain.Json);
    /// <summary>The name in the settings tells Pebbles which app is asking, so each one gets its own permission.</summary>
    private static JsonObject Entry(string app) => new() { ["command"] = Exe, ["args"] = app == "" ? new JsonArray("--mcp") : new JsonArray("--mcp", "--app", app) };

    public static void Add(App a)
    {
        if (AppPaths.Packaged && a.Config.StartsWith(AppPaths.Roaming, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException($"The Store version may not change {a.Name}. Press Copy setup text and paste it into that app's MCP settings.");
        var old = File.Exists(a.Config) ? File.ReadAllText(a.Config) : ""; string next;
        if (a.Toml)
        {
            next = Regex.Replace(old, @"(?ms)^\[mcp_servers\.pebbles-ai-brain\].*?(?=^\[|\z)", "").TrimEnd();
            var cmd = Exe.Contains('\'') ? "\"" + Exe.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"" : $"'{Exe}'";
            next += (next == "" ? "" : "\n\n") + $"[mcp_servers.pebbles-ai-brain]\ncommand = {cmd}\nargs = [\"--mcp\", \"--app\", \"{a.Name}\"]\n";
        }
        else
        {
            JsonObject root;
            try { root = old.Trim() == "" ? new() : JsonNode.Parse(old) as JsonObject ?? throw new FormatException(); }
            catch (Exception e) when (e is System.Text.Json.JsonException or FormatException) { throw new InvalidOperationException($"The settings file of {a.Name} has a mistake in it, so it was left as it is."); }
            if (root[a.Key] is not JsonObject s) root[a.Key] = s = new JsonObject();
            var e2 = Entry(a.Name); if (a.Name == "Claude Code") e2["type"] = "stdio"; s["pebbles-ai-brain"] = e2; next = root.ToJsonString(Brain.Json);
        }
        if (old != "") File.WriteAllText(a.Config + ".before-pebbles", old, new UTF8Encoding(false));
        AppPaths.SafeWrite(a.Config, new UTF8Encoding(false).GetBytes(next), false); Access.Seen(a.Name);
    }

    /// <summary>Claude-mem style PreToolUse hook snippet that injects a compact Pebbles index before native memory reads.</summary>
    public static string HookSnippet() => new JsonObject
    {
        ["hooks"] = new JsonObject
        {
            ["PreToolUse"] = new JsonArray(new JsonObject
            {
                ["matcher"] = "Read|Grep|Glob",
                ["hooks"] = new JsonArray(new JsonObject
                {
                    ["type"] = "command",
                    ["command"] = $"\"{Exe}\" --hook-pretool",
                    ["timeout"] = 3
                })
            })
        }
    }.ToJsonString(Brain.Json);
}
