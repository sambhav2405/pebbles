using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Pebbles.Services;

/// <summary>What went wrong with an update, in words for the user.</summary>
public class UpdateProblem(string m) : Exception(m);
/// <summary>Looks once a day whether a newer Pebbles is on GitHub. The request holds nothing about the person or their chats, and it can be turned off in Settings.</summary>
public static class Updates
{
    public const string Page = "https://github.com/sambhav2405/pebbles/releases/latest", File = "https://github.com/sambhav2405/pebbles/releases/latest/download/Pebbles-Setup.exe";
    public static Version Now => Assembly.GetExecutingAssembly().GetName().Version ?? new(0, 0);
    private static string Url => Environment.GetEnvironmentVariable("PEBBLES_TEST_UPDATE") is { Length: > 0 } t && Regex.IsMatch(t, @"^http://127\.0\.0\.1:\d+$") ? t : AppPaths.IsTest ? "" : "https://api.github.com/repos/sambhav2405/pebbles/releases/latest";
    /// <summary>False when the last look could not reach GitHub.</summary>
    public static bool Reached { get; private set; }
    /// <returns>The newer version, like 2.13.0, or null.</returns>
    public static async Task<string?> Newer()
    {
        if (Url == "" || AppPaths.Packaged) return null; // the Store updates by itself
        Reached = false;
        try
        {
            using var h = new HttpClient { Timeout = TimeSpan.FromSeconds(20) }; h.DefaultRequestHeaders.UserAgent.ParseAdd("Pebbles");
            var tag = (string?)JsonNode.Parse(await h.GetStringAsync(Url))?["tag_name"] ?? ""; Reached = true; return Version.TryParse(tag.TrimStart('v'), out var v) && v > new Version(Now.Major, Now.Minor, Now.Build) ? v.ToString() : null;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException) { return null; } // offline: tomorrow again
    }
    /// <summary>Downloads the installer of one version and keeps it only when its fingerprint is the published one. Nothing is started here.</summary>
    public static async Task<string> Get(string version, Action<int> percent, CancellationToken stop = default)
    {
        if (AppPaths.Packaged) throw new UpdateProblem("The Microsoft Store updates this version."); if (!Version.TryParse(version, out var v) || v <= new Version(Now.Major, Now.Minor, Now.Build)) throw new UpdateProblem("There is no newer version.");
        if (Url == "") throw new UpdateProblem("Updates are off here."); var from = AppPaths.IsTest ? Url + "/" : $"https://github.com/sambhav2405/pebbles/releases/download/v{v}/"; var dir = Path.Combine(AppPaths.Data, "update"); var to = Path.Combine(dir, "Pebbles-Setup.exe");
        try
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true); Directory.CreateDirectory(dir); using var h = new HttpClient { Timeout = Timeout.InfiniteTimeSpan }; h.DefaultRequestHeaders.UserAgent.ParseAdd("Pebbles");
            using var slow = CancellationTokenSource.CreateLinkedTokenSource(stop); slow.CancelAfter(60_000); var sum = Regex.Match(await h.GetStringAsync(from + "SHA256SUMS.txt", slow.Token), @"^([0-9a-f]{64})\s+Pebbles-Setup\.exe\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase); if (!sum.Success) throw new UpdateProblem("This version has no fingerprint, so it was not downloaded.");
            slow.CancelAfter(60_000); using var r = await h.GetAsync(from + "Pebbles-Setup.exe", HttpCompletionOption.ResponseHeadersRead, slow.Token); r.EnsureSuccessStatusCode(); long all = r.Content.Headers.ContentLength ?? 0, got = 0; if (all > 1_000_000_000) throw new UpdateProblem("The download is not the expected file.");
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var s = await r.Content.ReadAsStreamAsync(slow.Token)) using (var f = System.IO.File.Create(to)) { var b = new byte[1 << 17]; int n; while ((n = await s.ReadAsync(b, slow.Token)) > 0) { slow.CancelAfter(60_000); if ((got += n) > 1_000_000_000) throw new UpdateProblem("The download is not the expected file."); sha.AppendData(b, 0, n); await f.WriteAsync(b.AsMemory(0, n), slow.Token); if (all > 0) percent((int)(got * 100 / all)); } }
            if (Convert.ToHexString(sha.GetHashAndReset()).Equals(sum.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) return to; Clean(); throw new UpdateProblem("The download was damaged or changed, so it was deleted. Try again.");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { Clean(); stop.ThrowIfCancellationRequested(); throw new UpdateProblem("The download did not finish. Check the internet and free space, then try again."); }
    }
    /// <summary>Starts the installer. It shows its progress, closes Pebbles and opens the new version.</summary>
    public static void Run(string setup) => Process.Start(new ProcessStartInfo(setup, "/SILENT /NORESTART /REOPEN") { UseShellExecute = true });
    /// <summary>Removes the installer of an update that is done.</summary>
    public static void Clean() { try { var d = Path.Combine(AppPaths.Data, "update"); if (Directory.Exists(d)) Directory.Delete(d, true); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}
