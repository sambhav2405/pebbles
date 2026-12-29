using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Pebbles.Services;

/// <summary>PEBBLES_DATA and PEBBLES_HOME let a second, fully separate user run on one PC (used by the tests).</summary>
public static class AppPaths
{
    /// <summary>True when installed from the Microsoft Store. Windows then keeps the app's data in its own place and removes it on uninstall.</summary>
    public static bool Packaged => Environment.ProcessPath?.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase) == true;
    public static readonly string Home = Environment.GetEnvironmentVariable("PEBBLES_HOME") is { Length: > 0 } h
        ? h : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    public static readonly string Data = Environment.GetEnvironmentVariable("PEBBLES_DATA") is { Length: > 0 } d
        ? d : Packaged ? StoreData() : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Pebbles");
#if CROSS
    private static string StoreData() => throw new PlatformNotSupportedException();
#else
    private static string StoreData() => Path.Combine(Windows.Storage.ApplicationData.Current.LocalFolder.Path, "Pebbles");
#endif
    /// <summary>A path written the Windows way, with the separators of this computer.</summary>
    public static string P(string path) => path.Replace('\\', Path.DirectorySeparatorChar);
    public static bool IsTest => Environment.GetEnvironmentVariable("PEBBLES_HOME") is { Length: > 0 };
    public static string Roaming => IsTest ? Path.Combine(Home, OperatingSystem.IsWindows() ? P(@"AppData\Roaming") : OperatingSystem.IsMacOS() ? "Library/Application Support" : ".config")
        : Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    public static string File(string name) => Path.Combine(Data, name);

    public static string Hash(string s, int len = 12) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s)))[..len].ToLowerInvariant();

    /// <summary>Write to a temp file first, keep three older copies, then swap. A crash never leaves half a file.</summary>
    public static void SafeWrite(string path, byte[] bytes, bool backups = true)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + ".tmp";
        var how = new FileStreamOptions { Mode = FileMode.Create, Access = FileAccess.Write }; if (!OperatingSystem.IsWindows() && path.StartsWith(Data, StringComparison.Ordinal)) { System.IO.File.Delete(tmp); how.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite; } // Pebbles' own files are for this user only
        using (var f = new FileStream(tmp, how)) { f.Write(bytes); f.Flush(true); }
        if (System.IO.File.Exists(path))
        {
            if (backups)
            {
                if (System.IO.File.Exists(path + ".bak2")) System.IO.File.Copy(path + ".bak2", path + ".bak3", true);
                if (System.IO.File.Exists(path + ".bak1")) System.IO.File.Copy(path + ".bak1", path + ".bak2", true);
                System.IO.File.Copy(path, path + ".bak1", true);
            }
            System.IO.File.Move(tmp, path, true);
        }
        else System.IO.File.Move(tmp, path);
    }

    /// <summary>Runs the action only if no other Pebbles process is doing the same job.</summary>
    public static bool Locked(string job, int waitMs, Action action)
    {
        using var m = new Mutex(false, $@"Local\Pebbles-{job}-{Hash(Data.ToLowerInvariant())}");
        bool got;
        try { got = m.WaitOne(waitMs); } catch (AbandonedMutexException) { got = true; }
        if (!got) return false;
        try { action(); return true; } finally { m.ReleaseMutex(); }
    }
}
