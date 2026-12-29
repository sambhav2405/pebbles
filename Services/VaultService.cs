using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Pebbles.Models;

namespace Pebbles.Services;

/// <summary>Keys and key files are encrypted for this Windows user. Nothing here is reachable from MCP, search, export or team sync.</summary>
public class VaultService
{
    public static readonly string[] ServicesList =
    {
        "Gemini", "Vertex", "Google key", "Groq", "xAI Grok", "OpenAI", "Anthropic", "OpenRouter",
        "Hugging Face", "GitHub", "AWS", "Cloudflare", "Firebase", "Supabase", "Stripe", "Telegram", "Other"
    };

    private static readonly string[] AllowedExts = { ".json", ".env", ".sh", ".txt", ".pem", ".key", ".yaml", ".yml" };
    private static readonly HashSet<string> SkipScanDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "node_modules", ".git", "bin", "obj", "dist", "build", "out", ".venv", "venv",
        "Windows", "Program Files", "Program Files (x86)", "ProgramData", "$RECYCLE.BIN", "AppData"
    };

    private class Box { public List<VaultSecret> Secrets { get; set; } = new(); public List<string> Removed { get; set; } = new(); }
    private readonly string _path = AppPaths.File("vault.dat");

#if CROSS // macOS and Linux have no PIN that every program can ask for, so the vault has its own password there
    private static Pebbles.Cross.VaultPassword? _password => Pebbles.Cross.VaultPassword.Now;
    internal void Initialize() => Change(_ => { });
#endif

    private Box Read()
    {
#if CROSS
        if (_password == null) return new Box();
        if (!File.Exists(_path))
        {
            if (_password.Existed) throw new IOException("The vault file is missing.");
            return new Box();
        }
#else
        if (!OperatingSystem.IsWindows() || !File.Exists(_path)) return new Box();
#endif
        try
        {
#if CROSS
            var data = _password.Open(_path);
            var json = Encoding.UTF8.GetString(data).TrimStart();
            CryptographicOperations.ZeroMemory(data);
#else
            var json = Encoding.UTF8.GetString(ProtectedData.Unprotect(File.ReadAllBytes(_path), null, DataProtectionScope.CurrentUser)).TrimStart();
#endif
            return json.StartsWith('[') ? new Box { Secrets = JsonSerializer.Deserialize<List<VaultSecret>>(json)! } : JsonSerializer.Deserialize<Box>(json)!;
        }
        catch (Exception e)
        {
            // Never treat an unreadable vault as empty: the next save would destroy it.
            throw new InvalidOperationException("The key vault could not be read, so nothing was changed. Older copies are next to vault.dat in the Pebbles data folder.", e);
        }
    }

    private void Change(Action<Box> edit)
    {
#if CROSS
        if (_password == null) throw new PlatformNotSupportedException("Open the key vault with its password.");
#else
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The key vault works on Windows only.");
#endif
        Exception? err = null;
        var ok = AppPaths.Locked("vault", 10000, () =>
        {
            try
            {
                var b = Read(); edit(b);
#if CROSS
                var bytes = JsonSerializer.SerializeToUtf8Bytes(b);
                try { AppPaths.SafeWrite(_path, _password.Seal(bytes)); } finally { CryptographicOperations.ZeroMemory(bytes); }
#else
                AppPaths.SafeWrite(_path, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(b), null, DataProtectionScope.CurrentUser));
#endif
            }
            catch (Exception e) { err = e; }
        });
        if (err != null) throw err;
        if (!ok) throw new IOException("The key vault is busy. Try again.");
    }

    public static string DetectService(string label, string value, string fileName = "")
    {
        var v = (value ?? "").Trim();
        var ctx = $"{label} {fileName}".ToLowerInvariant();
        if (v.Contains("\"service_account\"") && v.Contains("\"private_key\"")) return "Vertex";
        if (v.StartsWith("gsk_", StringComparison.Ordinal)) return "Groq";
        if (v.StartsWith("xai-", StringComparison.Ordinal)) return "xAI Grok";
        if (v.StartsWith("sk-or-", StringComparison.Ordinal)) return "OpenRouter";
        if (v.StartsWith("sk-ant-", StringComparison.Ordinal)) return "Anthropic";
        if (v.StartsWith("sk-proj-", StringComparison.Ordinal) || v.StartsWith("sk-svcacct-", StringComparison.Ordinal) || (v.StartsWith("sk-", StringComparison.Ordinal) && !v.StartsWith("sk_live_") && !v.StartsWith("sk_test_") && ctx.Contains("openai"))) return "OpenAI";
        if (v.StartsWith("hf_", StringComparison.Ordinal)) return "Hugging Face";
        if (Regex.IsMatch(v, @"^(?:gh[pousr]_|github_pat_)")) return "GitHub";
        if (Regex.IsMatch(v, @"^(?:AKIA|ASIA)[A-Z0-9]{16}$")) return "AWS";
        if (v.StartsWith("cfut_", StringComparison.Ordinal) || v.StartsWith("cfat_", StringComparison.Ordinal) || ctx.Contains("cloudflare")) return "Cloudflare";
        if (v.StartsWith("sbp_", StringComparison.Ordinal) || v.StartsWith("sb_secret_", StringComparison.Ordinal) || ctx.Contains("supabase")) return "Supabase";
        if (Regex.IsMatch(v, @"^(?:sk_live_|sk_test_|pk_live_|pk_test_|rk_live_|rk_test_)")) return "Stripe";
        if (Regex.IsMatch(v, @"^\d{8,11}:AA[\w-]{25,}$")) return "Telegram";
        if (v.StartsWith("AIza", StringComparison.Ordinal))
        {
            if (ctx.Contains("firebase")) return "Firebase";
            if (ctx.Contains("gemini") || ctx.Contains("google_api") || ctx.Contains("generative")) return "Gemini";
            return "Google key";
        }
        if (ctx.Contains("gemini")) return "Gemini";
        if (ctx.Contains("vertex")) return "Vertex";
        if (ctx.Contains("groq") && !ctx.Contains("grok")) return "Groq";
        if (ctx.Contains("grok") || ctx.Contains("xai")) return "xAI Grok";
        if (ctx.Contains("openai")) return "OpenAI";
        if (ctx.Contains("anthropic") || ctx.Contains("claude")) return "Anthropic";
        if (ctx.Contains("openrouter")) return "OpenRouter";
        if (ctx.Contains("huggingface") || ctx.Contains("hugging_face")) return "Hugging Face";
        if (ctx.Contains("github")) return "GitHub";
        if (ctx.Contains("aws") || ctx.Contains("amazon")) return "AWS";
        if (ctx.Contains("firebase")) return "Firebase";
        if (ctx.Contains("stripe")) return "Stripe";
        if (ctx.Contains("telegram")) return "Telegram";
        return "Other";
    }

    public List<VaultSecret> All()
    {
        var list = Read().Secrets;
        bool needMigrate = list.Any(s => string.IsNullOrEmpty(s.Service));
        if (needMigrate && OperatingSystem.IsWindows())
        {
            try
            {
                Change(b =>
                {
                    foreach (var s in b.Secrets)
                        if (string.IsNullOrEmpty(s.Service))
                            s.Service = DetectService(s.Label, s.Value, s.FileName);
                });
                list = Read().Secrets;
            }
            catch { }
        }
        return list;
    }

    public int Count() { try { return Read().Secrets.Count; } catch { return -1; } }

    public int AddFound(IEnumerable<VaultSecret> found)
    {
#if CROSS
        if (_password == null) return 0; // on Mac and Linux keys are hidden in chats, and kept only while the vault is open
#else
        if (!OperatingSystem.IsWindows()) return 0;
#endif
        int added = 0;
        Change(b =>
        {
            var byVal = b.Secrets.ToDictionary(s => s.Value, s => s);
            foreach (var f in found)
            {
                if (b.Removed.Contains(f.Value)) continue;
                if (string.IsNullOrEmpty(f.Service)) f.Service = DetectService(f.Label, f.Value, f.FileName);
                if (byVal.TryGetValue(f.Value, out var existing))
                {
                    var place = !string.IsNullOrEmpty(f.FileName) ? f.FileName : f.Source;
                    if (!string.IsNullOrEmpty(place) && !existing.Places.Contains(place, StringComparer.OrdinalIgnoreCase))
                        existing.Places.Add(place);
                    continue;
                }
                if (!string.IsNullOrEmpty(f.Source) && !f.Places.Contains(f.Source)) f.Places.Add(f.Source);
                b.Secrets.Add(f);
                byVal[f.Value] = f;
                added++;
            }
        });
        return added;
    }

    public void Add(string label, string value, string service = "", string project = "") => Change(b =>
    {
        var v = value.Trim();
        var lbl = string.IsNullOrWhiteSpace(label) ? "My key" : label.Trim();
        var svc = string.IsNullOrWhiteSpace(service) ? DetectService(lbl, v) : service.Trim();
        var existing = b.Secrets.FirstOrDefault(s => s.Value == v);
        if (existing != null)
        {
            if (!string.IsNullOrWhiteSpace(lbl) && !existing.Places.Contains(lbl)) existing.Places.Add(lbl);
            return;
        }
        b.Secrets.Add(new VaultSecret { Label = lbl, Value = v, Service = svc, Project = project.Trim(), Category = "Added by you", Source = "Added by you" });
    });

    public void SetService(string id, string service) => Change(b =>
    {
        if (b.Secrets.FirstOrDefault(s => s.Id == id) is { } s) s.Service = service.Trim();
    });

    public void Rename(string id, string label) => Change(b => { if (b.Secrets.FirstOrDefault(s => s.Id == id) is { } s) s.Label = label.Trim(); });

    public void Delete(string id) => Change(b =>
    {
        if (b.Secrets.FirstOrDefault(s => s.Id == id) is not { } s) return;
        b.Removed.Add(s.Value); b.Secrets.Remove(s);
    });

    public (int AddedKeys, int AddedFiles, List<string> UnprotectedPaths) AddFiles(IEnumerable<string> paths, bool keepWholeKeyFiles = true)
    {
        var items = new List<VaultSecret>();
        var unprotected = new List<string>();
        int filesCount = 0;

        foreach (var rawPath in paths)
        {
            if (string.IsNullOrWhiteSpace(rawPath) || !File.Exists(rawPath)) continue;
            var fi = new FileInfo(rawPath);
            var ext = fi.Extension.ToLowerInvariant();
            if (!AllowedExts.Contains(ext) && !fi.Name.StartsWith(".env", StringComparison.OrdinalIgnoreCase)) continue;
            if (fi.Length == 0 || fi.Length > 1_048_576) continue;

            var text = File.ReadAllText(fi.FullName, Encoding.UTF8);
            unprotected.Add(fi.FullName);

            if (ext == ".json")
            {
                try
                {
                    using var doc = JsonDocument.Parse(text);
                    if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                        doc.RootElement.TryGetProperty("type", out var tp) && tp.GetString() == "service_account")
                    {
                        var pid = doc.RootElement.TryGetProperty("project_id", out var p) ? p.GetString() ?? "" : "";
                        var email = doc.RootElement.TryGetProperty("client_email", out var em) ? em.GetString() ?? "" : "";
                        items.Add(new VaultSecret
                        {
                            Label = string.IsNullOrEmpty(pid) ? fi.Name : $"{pid} ({email})",
                            Category = "Service Account",
                            Service = "Vertex",
                            IsFile = true,
                            FileName = fi.Name,
                            Project = pid,
                            Value = text,
                            Source = fi.Name,
                            Places = new List<string> { fi.FullName }
                        });
                        filesCount++;
                        continue;
                    }
                }
                catch { }
            }

            if (ext is ".pem" or ".key")
            {
                items.Add(new VaultSecret
                {
                    Label = fi.Name,
                    Category = "Key File",
                    Service = "Other",
                    IsFile = true,
                    FileName = fi.Name,
                    Value = text,
                    Source = fi.Name,
                    Places = new List<string> { fi.FullName }
                });
                filesCount++;
                continue;
            }

            // Extract KEY=VALUE / export KEY=VALUE / KEY: VALUE from .env, .sh, .yaml, .txt, .json
            int extractedHere = 0;
            foreach (var rawLine in text.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line == "" || line.StartsWith('#')) continue;
                var m = Regex.Match(line, @"^(?:export\s+)?([A-Za-z_][A-Za-z0-9_.-]{1,64})\s*[:=]\s*(.+)$");
                if (!m.Success) continue;
                var keyName = m.Groups[1].Value.Trim();
                var val = m.Groups[2].Value.Trim().Trim('"', '\'');
                if (val.Length < 8 || val.Contains(' ') || Regex.IsMatch(val, @"^(?:your[_-]|example|placeholder|changeme|xxxx|\*\*\*)", RegexOptions.IgnoreCase)) continue;
                items.Add(new VaultSecret
                {
                    Label = keyName,
                    Category = "Env Key",
                    Service = DetectService(keyName, val, fi.Name),
                    FileName = fi.Name,
                    Value = val,
                    Source = fi.Name,
                    Places = new List<string> { fi.FullName }
                });
                extractedHere++;
            }

            if (keepWholeKeyFiles || extractedHere == 0)
            {
                items.Add(new VaultSecret
                {
                    Label = fi.Name,
                    Category = "Key File",
                    Service = DetectService(fi.Name, text, fi.Name),
                    IsFile = true,
                    FileName = fi.Name,
                    Value = text,
                    Source = fi.Name,
                    Places = new List<string> { fi.FullName }
                });
                filesCount++;
            }
        }

        int added = AddFound(items);
        return (Math.Max(0, added - filesCount), Math.Min(added, filesCount), unprotected);
    }

    public static List<string> FindKeyFiles(string folder, int maxFiles = 200)
    {
        var results = new List<string>();
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return results;
        var stack = new Stack<string>();
        stack.Push(Path.GetFullPath(folder));
        while (stack.Count > 0 && results.Count < maxFiles)
        {
            var dir = stack.Pop();
            try
            {
                foreach (var f in Directory.EnumerateFiles(dir))
                {
                    var name = Path.GetFileName(f);
                    var ext = Path.GetExtension(f).ToLowerInvariant();
                    bool match = name.StartsWith(".env", StringComparison.OrdinalIgnoreCase)
                        || ext is ".pem" or ".key"
                        || (ext == ".json" && Regex.IsMatch(name, @"service[-_]?account|credentials|firebase|secrets?", RegexOptions.IgnoreCase))
                        || (ext is ".yaml" or ".yml" or ".txt" or ".sh" && Regex.IsMatch(name, @"secret|key|token|env|cred", RegexOptions.IgnoreCase));
                    if (!match) continue;
                    var fi = new FileInfo(f);
                    if (fi.Length is > 0 and <= 1_048_576) results.Add(f);
                    if (results.Count >= maxFiles) break;
                }
                foreach (var sub in Directory.EnumerateDirectories(dir))
                {
                    var name = Path.GetFileName(sub);
                    if (!SkipScanDirs.Contains(name)) stack.Push(sub);
                }
            }
            catch { }
        }
        return results;
    }

    public static string FormatSelected(IEnumerable<VaultSecret> items, string format)
    {
        var list = items.ToList();
        if (list.Count == 0) return "";
        if (format == "lines") return string.Join("\n", list.Select(s => s.Value));

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var named = new List<(string Name, string Value)>();
        foreach (var s in list)
        {
            var svc = string.IsNullOrWhiteSpace(s.Service) ? "KEY" : Regex.Replace(s.Service.ToUpperInvariant(), @"[^A-Z0-9]+", "_").Trim('_');
            var baseName = svc == "GEMINI" ? "GEMINI_API_KEY" : $"{svc}_API_KEY";
            int n = counts.GetValueOrDefault(baseName) + 1;
            counts[baseName] = n;
            named.Add((n == 1 && list.Count(x => (string.IsNullOrWhiteSpace(x.Service) ? "KEY" : x.Service).Equals(s.Service, StringComparison.OrdinalIgnoreCase)) == 1 ? baseName : $"{baseName}_{n}", s.Value));
        }
        if (format == "json")
        {
            var dict = named.ToDictionary(x => x.Name, x => x.Value);
            return JsonSerializer.Serialize(dict, new JsonSerializerOptions { WriteIndented = true });
        }
        return string.Join("\n", named.Select(x => $"{x.Name}={x.Value}"));
    }
}
