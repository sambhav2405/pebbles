using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Pebbles.Services;

namespace Pebbles.Cross;

/// <summary>The keyboard shortcut that works in every program. macOS: its own call for shortcuts, which needs no permission. Linux: X11, or the shortcut list of GNOME under Wayland.</summary>
internal static class Shortcut
{
    /// <summary>Another start of Pebbles leaves a word here: "show" or "read".</summary>
    internal static string Word => AppPaths.File("window.word");
    private static Action _hit = () => { };
    internal static void Start(Action hit) => _hit = hit;
    /// <returns>False when the shortcut could not be set.</returns>
    internal static bool Set(string keys)
    {
        try { return OperatingSystem.IsMacOS() ? Mac(keys) : !OperatingSystem.IsLinux() || (Environment.GetEnvironmentVariable("WAYLAND_DISPLAY") is { Length: > 0 } ? Gnome(keys) : X11(keys)); }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or IOException or System.ComponentModel.Win32Exception) { Log.Write(e); return keys == ""; }
    }
    private static (bool Ctrl, bool Alt, bool Shift, string Key) Read(string k) { var p = k.Split('+'); return (p.Contains("Ctrl"), p.Contains("Alt"), p.Contains("Shift"), p[^1]); }

    // ---- macOS ----
    private const string Carbon = "/System/Library/Frameworks/Carbon.framework/Carbon";
    [StructLayout(LayoutKind.Sequential)] private struct Id { public uint Sign, Number; }
    [DllImport(Carbon)] private static extern IntPtr GetApplicationEventTarget();
    [DllImport(Carbon)] private static extern int RegisterEventHotKey(uint key, uint mods, Id id, IntPtr target, uint options, out IntPtr r);
    [DllImport(Carbon)] private static extern int UnregisterEventHotKey(IntPtr r);
    [DllImport(Carbon)] private static extern int InstallEventHandler(IntPtr target, IntPtr handler, nuint n, uint[] types, IntPtr user, out IntPtr r);
    private delegate int Handler(IntPtr next, IntPtr e, IntPtr user); private static Handler? _keep; private static IntPtr _mac;
    private static bool Mac(string keys)
    {
        if (_mac != 0) { UnregisterEventHotKey(_mac); _mac = 0; } if (keys == "") return true; var (ctrl, alt, shift, key) = Read(keys);
        uint code = key switch { "P" => 35, "M" => 46, "R" => 15, "F9" => 101, _ => uint.MaxValue }; if (code == uint.MaxValue) return false; var to = GetApplicationEventTarget();
        if (_keep == null) { _keep = (_, _, _) => { Avalonia.Threading.Dispatcher.UIThread.Post(() => _hit()); return 0; }; if (InstallEventHandler(to, Marshal.GetFunctionPointerForDelegate(_keep), 1, new uint[] { 0x6B657962, 5 }, 0, out _) != 0) { _keep = null; return false; } }
        return RegisterEventHotKey(code, (ctrl ? 0x1000u : 0) | (alt ? 0x800u : 0) | (shift ? 0x200u : 0), new Id { Sign = 0x5065626C, Number = 77 }, to, 0, out _mac) == 0;
    }

    // ---- Linux with X11 ----
    private const string X = "libX11.so.6";
    [DllImport(X)] private static extern IntPtr XOpenDisplay(string? n);
    [DllImport(X)] private static extern int XCloseDisplay(IntPtr d);
    [DllImport(X)] private static extern IntPtr XDefaultRootWindow(IntPtr d);
    [DllImport(X)] private static extern UIntPtr XStringToKeysym(string s);
    [DllImport(X)] private static extern byte XKeysymToKeycode(IntPtr d, UIntPtr s);
    [DllImport(X)] private static extern int XGrabKey(IntPtr d, int code, uint mods, IntPtr w, int owner, int pointer, int keyboard);
    [DllImport(X)] private static extern int XSync(IntPtr d, int discard);
    [DllImport(X)] private static extern int XPending(IntPtr d);
    [DllImport(X)] private static extern int XNextEvent(IntPtr d, IntPtr e);
    [DllImport(X)] private static extern IntPtr XSetErrorHandler(IntPtr h);
    private delegate int OnError(IntPtr d, IntPtr e); private static CancellationTokenSource? _x; private static Thread? _t;
    private static bool X11(string keys)
    {
        _x?.Cancel(); _t?.Join(2000); _x = null; if (keys == "") return true; var (ctrl, alt, shift, key) = Read(keys); var d = XOpenDisplay(null); if (d == 0) return false;
        int code = XKeysymToKeycode(d, XStringToKeysym(key.Length == 1 ? key.ToLowerInvariant() : key)); uint mods = (ctrl ? 4u : 0) | (alt ? 8u : 0) | (shift ? 1u : 0); bool taken = false; IntPtr before = 0;
        OnError catcher = (at, e) => { if (at == d) { taken = true; return 0; } return before == 0 ? 0 : Marshal.GetDelegateForFunctionPointer<OnError>(before)(at, e); };
        before = XSetErrorHandler(Marshal.GetFunctionPointerForDelegate(catcher)); foreach (var locks in new uint[] { 0, 2, 16, 18 }) XGrabKey(d, code, mods | locks, XDefaultRootWindow(d), 0, 1, 1); XSync(d, 0); XSetErrorHandler(before); GC.KeepAlive(catcher); // caps lock and num lock do not matter
        if (taken || code == 0) { XCloseDisplay(d); return false; } var stop = _x = new();
        _t = new Thread(() => { var e = Marshal.AllocHGlobal(256); try { while (!stop.IsCancellationRequested) { while (XPending(d) > 0) { XNextEvent(d, e); if (Marshal.ReadInt32(e) == 2) Avalonia.Threading.Dispatcher.UIThread.Post(() => _hit()); } Thread.Sleep(120); } } finally { Marshal.FreeHGlobal(e); XCloseDisplay(d); } }) { IsBackground = true }; _t.Start(); return true;
    }

    // ---- Linux with Wayland: programs may not listen to keys there, so GNOME gets an entry in its own list ----
    private const string List = "org.gnome.settings-daemon.plugins.media-keys", At = "/org/gnome/settings-daemon/plugins/media-keys/custom-keybindings/pebbles/";
    private static bool Gnome(string keys)
    {
        if ((Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP") ?? "").Contains("GNOME", StringComparison.OrdinalIgnoreCase) == false) return keys == "";
        var all = Regex.Matches(Tell("get", List, "custom-keybindings"), "'([^']+)'").Select(m => m.Groups[1].Value).ToList(); bool there = all.Remove(At); if (keys == "" && !there) return true; if (keys != "") all.Add(At);
        if (keys != "") { var (ctrl, alt, shift, key) = Read(keys); var one = List + ".custom-keybinding:" + At; Tell("set", one, "name", "Pebbles"); Tell("set", one, "command", $"'{Connect.Exe}' --read-now"); Tell("set", one, "binding", (ctrl ? "<Control>" : "") + (alt ? "<Alt>" : "") + (shift ? "<Shift>" : "") + (key.Length == 1 ? key.ToLowerInvariant() : key)); }
        Tell("set", List, "custom-keybindings", "[" + string.Join(", ", all.Select(a => $"'{a}'")) + "]"); return true;
    }
    private static string Tell(params string[] a) { var i = new ProcessStartInfo("gsettings") { UseShellExecute = false, RedirectStandardOutput = true }; foreach (var x in a) i.ArgumentList.Add(x); using var p = Process.Start(i)!; var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000); return p.ExitCode == 0 ? o : throw new IOException("gsettings " + a[0]); }
}
