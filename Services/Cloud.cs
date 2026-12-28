using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pebbles.Services;

/// <summary>
/// Puts the small live server into the user's own free Cloudflare account, with Cloudflare's own tool and its sign-in in the browser.
/// The sign-in is kept apart from one the user may already have, and is given back as soon as the server stands, so Pebbles keeps no access to the account.
/// </summary>
public class Cloud
{
    public class Problem : Exception { public Problem(string m, string page = "") : base(m) { Page = page; } public string Page { get; } }
    private const string Wrangler = "4.177.0", Esbuild = "0.28.2", Node = "26.15.1", NodeSum = "d2547f11d5f9b9d227c73ae32ce7c47ea9acfdf1fe77421268909c5e0c37de1e";
    private static string Dir => AppPaths.File("cloud"); private static string Tool => Path.Combine(Dir, "tool", "node_modules", "wrangler", "bin", "wrangler.js");
    private static readonly string? Fake = AppPaths.IsTest ? Environment.GetEnvironmentVariable("PEBBLES_TEST_CLOUD") : null;
    private readonly Brain _b; private readonly Action<string> _say; public Cloud(Brain b, Action<string> say) { _b = b; _say = say; }

    /// <summary>Everything in one go: tool, sign-in in the browser, server, address for all teams. Returns the Cloudflare account it is in.</summary>
    public async Task<string> Connect(CancellationToken stop)
    {
        try
        {
            var node = await Ready(stop); _say("Your browser opens. Sign in to Cloudflare there and press Authorize."); var r = await Run(node, 300, stop, "login", "--scopes", "account:read", "user:read", "workers_scripts:write"); if (r.Code != 0) throw new Problem("The Cloudflare sign-in did not finish. Press Connect again.");
            _say("Setting up your live server"); var who = JsonNode.Parse(Regex.Match((await Run(node, 60, stop, "whoami", "--json")).Out, @"\{.*\}", RegexOptions.Singleline).Value is { Length: > 0 } j ? j : "{}"); var acc = who?["accounts"]?.AsArray() ?? new(); if (who?["loggedIn"]?.GetValue<bool>() != true || acc.Count == 0) throw new Problem("Cloudflare did not say which account to use. Press Connect again.");
            var own = acc.FirstOrDefault(a => (string?)a?["type"] == "standard") ?? acc[0]; return await Deploy(node, (string?)own?["id"] ?? "", (string?)own?["name"] ?? "Cloudflare", stop);
        }
        finally { try { if (Directory.Exists(Path.Combine(Dir, "login"))) { if (FindNode() is { } n) await Run(n, 30, default, "logout"); Directory.Delete(Path.Combine(Dir, "login"), true); } } catch (Exception e) when (e is IOException or UnauthorizedAccessException or Problem) { Log.Write(e); } }
    }
    private async Task<string> Deploy(string node, string account, string name, CancellationToken stop)
    {
        var at = Path.Combine(Dir, "server"); Directory.CreateDirectory(at); foreach (var f in new[] { "relay.mjs", "wrangler.json" }) File.Copy(Path.Combine(AppContext.BaseDirectory, "relay", f), Path.Combine(at, f), true);
        // the account only gets a fingerprint of the word that lets teams in
        var gate = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant(); var c = JsonNode.Parse(File.ReadAllText(Path.Combine(at, "wrangler.json")))!; c["vars"]!["GATE"] = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes(gate))).ToLowerInvariant(); c["account_id"] = account; File.WriteAllText(Path.Combine(at, "wrangler.json"), c.ToJsonString());
        var r = await Run(node, 180, stop, "deploy", "--no-bundle", "--cwd", at); var all = r.Out + "\n" + r.Err; var url = Regex.Match(all, @"https://[\w-]+(?:\.[\w-]+)*\.workers\.dev");
        if (r.Code != 0 && Regex.IsMatch(all, @"workers\.dev subdomain", RegexOptions.IgnoreCase)) throw new Problem("Cloudflare wants you to choose a workers.dev name once. Its page is open now. Choose any name, then press Connect again.", "https://dash.cloudflare.com/?to=/:account/workers/onboarding");
        if (r.Code != 0 && Regex.IsMatch(all, "verify your email|email.{0,20}verif", RegexOptions.IgnoreCase)) throw new Problem("Cloudflare sent you a mail to confirm your address. Open the link in it, then press Connect again.");
        if (r.Code != 0 || !url.Success) { Log.Write(new IOException("Cloudflare: " + Brain.First(Scrubber.Clean(Regex.Replace(all, @"\x1b\[[\d;]*m", "")), 1500))); throw new Problem("Cloudflare did not take the server. Try again in a few minutes."); }
        _say("Checking the server"); await Answers(url.Value, gate, stop); var s = _b.Settings(); s.LiveServer = url.Value + "#" + gate; s.LiveLater = false; _b.SaveSettings(s); return name;
    }
    /// <summary>A new address needs a moment until the whole world knows it.</summary>
    private static async Task Answers(string url, string gate, CancellationToken stop)
    {
        if (Fake != null) return; using var h = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        for (int i = 0; i < 40; i++)
        {
            try { using var q = new HttpRequestMessage(HttpMethod.Get, url + "/v1/" + new string('0', 64)); q.Headers.Add("X-Pebbles-Gate", gate); using var r = await h.SendAsync(q, stop); if ((int)r.StatusCode == 426) return; } catch (Exception e) when (e is HttpRequestException or TaskCanceledException && !stop.IsCancellationRequested) { } await Task.Delay(3000, stop);
        }
        throw new Problem("The server is there but does not answer yet. Try again in a few minutes.");
    }
    /// <summary>For tests: gets the real tool and prepares the server without an account.</summary>
    public async Task<bool> Rehearse()
    {
        var node = await Ready(default); var at = Path.Combine(AppContext.BaseDirectory, "relay"); var tmp = Directory.CreateDirectory(Path.Combine(Dir, "server")).FullName; foreach (var f in Directory.GetFiles(at)) File.Copy(f, Path.Combine(tmp, Path.GetFileName(f)), true);
        var r = await Run(node, 60, default, "deploy", "--no-bundle", "--dry-run", "--cwd", tmp); _say(node.StartsWith(Dir, StringComparison.OrdinalIgnoreCase) ? "own Node" : "Node of this PC"); if (r.Code != 0) _say(Brain.First(r.Err, 400)); return r.Code == 0 && r.Out.Contains("env.ROOM") && (await Run(node, 30, default, "whoami", "--json")).Out.Contains("\"loggedIn\":false");
    }
    /// <summary>Teams go back to GitHub only. The server itself stays in the user's Cloudflare account until they delete it there.</summary>
    public static void Off(Brain b) { var s = b.Settings(); s.LiveServer = ""; b.SaveSettings(s); }

    // ---- Cloudflare's tool ----
    private static string? FindNode()
    {
        if (Fake != null) return "python"; var own = Path.Combine(Dir, "node", "node.exe"); if (File.Exists(own)) return own;
        foreach (var d in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)) try { var p = Path.Combine(d.Trim('"'), "node.exe"); if (File.Exists(p) && FileVersionInfo.GetVersionInfo(p) is { } v && (v.FileMajorPart > 22 || v.FileMajorPart == 22 && v.FileMinorPart >= 19)) return p; } catch (ArgumentException) { }
        return null;
    }
    private async Task<string> Ready(CancellationToken stop)
    {
        if (Fake != null) return "python"; Directory.CreateDirectory(Dir); var node = FindNode();
        if (node == null)
        {
            var zip = Path.Combine(Dir, "node.zip"); using (var h = new HttpClient { Timeout = TimeSpan.FromMinutes(20) })
            using (var r = await h.GetAsync($"https://nodejs.org/dist/v{Node}/node-v{Node}-win-x64.zip", HttpCompletionOption.ResponseHeadersRead, stop))
            {
                r.EnsureSuccessStatusCode(); var all = r.Content.Headers.ContentLength ?? 1; await using var from = await r.Content.ReadAsStreamAsync(stop); await using var to = File.Create(zip); var buf = new byte[1 << 17]; long n = 0; int k, last = -1;
                while ((k = await from.ReadAsync(buf, stop)) > 0) { await to.WriteAsync(buf.AsMemory(0, k), stop); n += k; if ((int)(n * 100 / all) is var p && p != last) _say($"Getting Cloudflare's tool, {last = p}%"); }
            }
            await using (var f = File.OpenRead(zip)) if (Convert.ToHexString(await SHA256.HashDataAsync(f, stop)).ToLowerInvariant() != NodeSum) { f.Close(); File.Delete(zip); throw new Problem("The download was damaged. Press Connect again."); }
            var tmp = Path.Combine(Dir, "node-new"); if (Directory.Exists(tmp)) Directory.Delete(tmp, true); await Task.Run(() => ZipFile.ExtractToDirectory(zip, tmp), stop); Directory.Move(Directory.GetDirectories(tmp)[0], Path.Combine(Dir, "node")); Directory.Delete(tmp); File.Delete(zip); node = FindNode()!;
        }
        if (!File.Exists(Tool) || !File.Exists(Path.Combine(Dir, "tool", Wrangler)))
        {
            _say("Getting Cloudflare's tool. This takes about a minute, only the first time."); var dir = Path.Combine(Dir, "tool"); if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir); File.WriteAllText(Path.Combine(dir, "package.json"), "{\"private\":true}");
            var npm = Path.Combine(Path.GetDirectoryName(node)!, "node_modules", "npm", "bin", "npm-cli.js"); if (!File.Exists(npm)) throw new Problem("Node.js on this PC has no npm. Install Node.js again from nodejs.org.");
            // without the parts for running servers on this PC, which are large and not needed
            var r = await Start(node, dir, 900, stop, npm, "install", "wrangler@" + Wrangler, "@esbuild/win32-x64@" + Esbuild, "--omit=optional", "--ignore-scripts", "--no-audit", "--no-fund", "--registry=https://registry.npmjs.org/"); if (r.Code != 0 || !File.Exists(Tool)) { Log.Write(new IOException("npm: " + Brain.First(Scrubber.Clean(r.Err), 800))); throw new Problem("Could not get Cloudflare's tool. Check the internet connection and press Connect again."); }
            // it only looks whether this part is there; it is for running servers on this PC
            File.WriteAllText(Path.Combine(dir, "node_modules", "workerd", "lib", "downloaded-@cloudflare-workerd-windows-64-workerd.exe.exe"), ""); File.WriteAllText(Path.Combine(dir, Wrangler), "");
        }
        return node;
    }
    private static Task<Git.Result> Run(string node, int seconds, CancellationToken stop, params string[] a) => Start(node, Directory.CreateDirectory(Dir).FullName, seconds, stop, a.Prepend(Fake ?? Tool).ToArray());
    private static async Task<Git.Result> Start(string exe, string dir, int seconds, CancellationToken stop, params string[] args)
    {
        var i = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, StandardErrorEncoding = Encoding.UTF8, WorkingDirectory = dir };
        foreach (var k in i.Environment.Keys.Where(k => Regex.IsMatch(k, "^(CLOUDFLARE_|CF_|WRANGLER_)", RegexOptions.IgnoreCase)).ToList()) i.Environment.Remove(k);
        i.Environment["XDG_CONFIG_HOME"] = Path.Combine(Dir, "login"); i.Environment["WRANGLER_SEND_METRICS"] = "false"; i.Environment["WRANGLER_HIDE_BANNER"] = "true"; i.Environment["NO_COLOR"] = "1"; foreach (var a in args) i.ArgumentList.Add(a);
        Process p; try { p = Process.Start(i)!; } catch (System.ComponentModel.Win32Exception) { throw new Problem("Cloudflare's tool could not start."); }
        using (p)
        {
            p.StandardInput.Close(); var o = p.StandardOutput.ReadToEndAsync(CancellationToken.None); var e = p.StandardError.ReadToEndAsync(CancellationToken.None); using var slow = CancellationTokenSource.CreateLinkedTokenSource(stop); slow.CancelAfter(seconds * 1000);
            try { await p.WaitForExitAsync(slow.Token); } catch (OperationCanceledException) { try { p.Kill(true); } catch (InvalidOperationException) { } if (stop.IsCancellationRequested) throw; return new(-1, "", "timed out"); }
            return new(p.ExitCode, await o, await e);
        }
    }
}
