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
#if CROSS
    private static string Here => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
    /// <summary>The Pebbles.app this runs from, or "".</summary>
    private static string App => OperatingSystem.IsMacOS() && Here.EndsWith(".app/Contents/MacOS", StringComparison.Ordinal) ? Here[..^"/Contents/MacOS".Length] : "";
    private static bool Deb => Here == "/opt/pebbles" && System.IO.File.Exists("/usr/bin/pkexec") && System.IO.File.Exists("/usr/bin/dpkg");
    private static bool Mine(string dir) { try { var t = Path.Combine(dir, ".pebbles-" + Guid.NewGuid().ToString("n")); System.IO.File.WriteAllText(t, ""); System.IO.File.Delete(t); return true; } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; } }
    private static readonly Lazy<bool> Can = new(() => OperatingSystem.IsMacOS() ? App != "" && Mine(Path.GetDirectoryName(App)!) : Deb || System.IO.File.Exists(Path.Combine(Here, "COPYRIGHT.md")) && Mine(Here) && Mine(Path.GetDirectoryName(Here)!));
    public static bool CanInstall => Can.Value;
    /// <summary>The Linux package belongs to the whole computer, so Linux asks for the password.</summary>
    public static bool AsksPassword => Deb;
    private static string Name => OperatingSystem.IsMacOS() ? System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.Arm64 ? "Pebbles-Mac.dmg" : "Pebbles-Mac-Intel.dmg" : Deb ? "Pebbles-Linux.deb" : "Pebbles-Linux.tar.gz";
#else
    public static bool CanInstall => !AppPaths.Packaged && System.IO.File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));
    public static bool AsksPassword => false;
    private const string Name = "Pebbles-Setup.exe";
#endif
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
            var metadata = JsonNode.Parse(await h.GetStringAsync(Url)) as JsonObject;
            if (metadata == null) return null;
            Reached = true;
            if (metadata["draft"] is JsonValue draft && draft.TryGetValue<bool>(out var isDraft) && isDraft ||
                metadata["prerelease"] is JsonValue pre && pre.TryGetValue<bool>(out var isPrerelease) && isPrerelease) return null;
            if (metadata["tag_name"] is not JsonValue tag || !tag.TryGetValue<string>(out var name)) return null;
            return Version.TryParse(name.TrimStart('v'), out var version) && version > new Version(Now.Major, Now.Minor, Now.Build) ? version.ToString() : null;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException) { return null; } // offline: tomorrow again
    }
    /// <summary>Downloads the installer of one version and keeps it only when its fingerprint is the published one. Nothing is started here.</summary>
    public static async Task<string> Get(string version, Action<int> percent, CancellationToken stop = default)
    {
        if (AppPaths.Packaged) throw new UpdateProblem("The Microsoft Store updates this version."); if (!Version.TryParse(version, out var v) || v <= new Version(Now.Major, Now.Minor, Now.Build)) throw new UpdateProblem("There is no newer version.");
        if (Url == "") throw new UpdateProblem("Updates are off here."); var from = AppPaths.IsTest ? Url + "/" : $"https://github.com/sambhav2405/pebbles/releases/download/v{v}/"; var dir = Path.Combine(AppPaths.Data, "update"); var to = Path.Combine(dir, Name);
        try
        {
            Directory.CreateDirectory(dir); Clean(); using var h = new HttpClient { Timeout = Timeout.InfiniteTimeSpan }; h.DefaultRequestHeaders.UserAgent.ParseAdd("Pebbles");
            using var slow = CancellationTokenSource.CreateLinkedTokenSource(stop); slow.CancelAfter(60_000); var sum = Regex.Match(await h.GetStringAsync(from + "SHA256SUMS.txt", slow.Token), @"^([0-9a-f]{64})\s+\*?" + Regex.Escape(Name) + @"\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase); if (!sum.Success) throw new UpdateProblem("This version has no fingerprint, so it was not downloaded.");
            slow.CancelAfter(60_000); using var r = await h.GetAsync(from + Name, HttpCompletionOption.ResponseHeadersRead, slow.Token); r.EnsureSuccessStatusCode(); long all = r.Content.Headers.ContentLength ?? 0, got = 0; if (all > 1_000_000_000) throw new UpdateProblem("The download is not the expected file.");
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var s = await r.Content.ReadAsStreamAsync(slow.Token)) using (var f = System.IO.File.Create(to)) { var b = new byte[1 << 17]; int n; while ((n = await s.ReadAsync(b, slow.Token)) > 0) { slow.CancelAfter(60_000); if ((got += n) > 1_000_000_000) throw new UpdateProblem("The download is not the expected file."); sha.AppendData(b, 0, n); await f.WriteAsync(b.AsMemory(0, n), slow.Token); if (all > 0) percent((int)(got * 100 / all)); } }
            if (Convert.ToHexString(sha.GetHashAndReset()).Equals(sum.Groups[1].Value, StringComparison.OrdinalIgnoreCase)) return to; Clean(); throw new UpdateProblem("The download was damaged or changed, so it was deleted. Try again.");
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException) { Clean(); stop.ThrowIfCancellationRequested(); throw new UpdateProblem("The download did not finish. Check the internet and free space, then try again."); }
    }
#if CROSS
    // waits until Pebbles is closed, puts the new version in its place and opens it. When anything goes wrong the old one comes back
    private const string Swap = """
        n=0; while kill -0 "$PID" 2>/dev/null && [ $n -lt 150 ]; do sleep 0.2; n=$((n+1)); done
        case "$F" in
        *.dmg) M=$(mktemp -d); if hdiutil attach -nobrowse -readonly -mountpoint "$M" "$F"; then
            rm -rf "$T.new"; if cp -R "$M/Pebbles.app" "$T.new" && codesign --verify --deep "$T.new"; then rm -rf "$T.old"; mv "$T" "$T.old" && { mv "$T.new" "$T" && rm -rf "$T.old" || mv "$T.old" "$T"; }; fi
            rm -rf "$T.new"; hdiutil detach "$M" -force; fi; rm -f "$F"
            if [ "$TEST" = 1 ]; then "$T/Contents/MacOS/pebbles"; else open "$T"; fi ;;
        *.deb) pkexec dpkg -i "$F"; rm -f "$F"; exec "$T/pebbles" ;;
        *) rm -rf "$T.new"; mkdir "$T.new"; if tar xzf "$F" -C "$T.new" --strip-components=1 && [ -x "$T.new/pebbles" ]; then rm -rf "$T.old"; mv "$T" "$T.old" && { mv "$T.new" "$T" && rm -rf "$T.old" || mv "$T.old" "$T"; }; fi
            rm -rf "$T.new"; rm -f "$F"; cd "$T"; exec "$T/pebbles" ;;
        esac
        """;
    /// <summary>Starts the swap. Pebbles has to close now, and opens again as the new version.</summary>
    public static void Run(string file)
    {
        var i = new ProcessStartInfo("/bin/sh") { UseShellExecute = false, WorkingDirectory = "/", ArgumentList = { "-c", "trap '' HUP; (" + Swap + ") >\"$LOG\" 2>&1 </dev/null" } };
        i.Environment["PID"] = Environment.ProcessId.ToString(); i.Environment["F"] = file; i.Environment["T"] = App != "" ? App : Here; i.Environment["TEST"] = AppPaths.IsTest ? "1" : "0"; i.Environment["LOG"] = AppPaths.File("update.log"); using (Process.Start(i)) { }
    }
#else
    /// <summary>Starts the installer. It shows its progress, closes Pebbles and opens the new version.</summary>
    public static void Run(string setup) => Process.Start(new ProcessStartInfo(setup, "/SILENT /NORESTART /REOPEN") { UseShellExecute = true });
#endif
    /// <summary>Removes the installer of an update that is done.</summary>
    public static void Clean() { try { System.IO.File.Delete(Path.Combine(AppPaths.Data, "update", Name)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
}
