using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using Pebbles.Services;
using Windows.Security.Credentials.UI;

namespace Pebbles;

/// <summary>What only Windows can do. cross/MainWindow.Unix.cs has the same calls for macOS and Linux.</summary>
public partial class MainWindow
{
    /// <summary>Asks for the Windows PIN, face or fingerprint.</summary>
    private async Task<bool> IsOwner(string why, Action<string> say)
    {
        if (await UserConsentVerifier.CheckAvailabilityAsync() != UserConsentVerifierAvailability.Available) { say("Set a Windows PIN first. Windows Settings opens on the right page. Then try again."); Process.Start(new ProcessStartInfo("ms-settings:signinoptions") { UseShellExecute = true }); return false; }
        return await UserConsentVerifierInterop.RequestVerificationForWindowAsync(new WindowInteropHelper(this).Handle, why) == UserConsentVerificationResult.Verified;
    }
    private static void SetSecret(string v)
    {
        var d = new DataObject(); d.SetText(v); // kept out of clipboard history and cloud clipboard
        foreach (var f in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" }) d.SetData(f, new MemoryStream(new byte[4]));
        Clipboard.SetDataObject(d, true);
    }
    private static void OpenPath(string dir) => Process.Start(new ProcessStartInfo("explorer.exe", $"\"{dir}\"") { UseShellExecute = true });
    internal static void ShowFile(string file) => Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{file}\"") { UseShellExecute = true });
    private static void RunInTerminal(string exe, string args, string dir) => Process.Start(new ProcessStartInfo("cmd.exe", $"/k \"\"{exe}\"{args}\"") { WorkingDirectory = dir, UseShellExecute = true });
    private static void GiveBackMemory() { using var p = Process.GetCurrentProcess(); SetProcessWorkingSetSize(p.Handle, (IntPtr)(-1), (IntPtr)(-1)); }
    private void WatchUsb() => SourceInitialized += (_, _) => { if (PresentationSource.FromVisual(this) is HwndSource hs) hs.AddHook(UsbWndProc); };
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);
    private IntPtr UsbWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0219 && (wParam.ToInt64() == 0x0007 || wParam.ToInt64() == 0x8000) && UsbInbox.Paired && !UsbInbox.IsPaused && !_shutting)
        {
            _usbDebounce.Stop();
            _usbDebounce.Start();
        }
        return IntPtr.Zero;
    }
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static bool StartsWithWindows() { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("Pebbles") != null; }
    private void AutoStart_Click(object s, RoutedEventArgs e) => Try(() => { using var k = Registry.CurrentUser.CreateSubKey(RunKey); if (AutoStart.IsChecked == true) k.SetValue("Pebbles", $"\"{Services.Connect.Exe}\" --background"); else k.DeleteValue("Pebbles", false); });
    private bool _micRecording; private string _micWav = "";
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int mciSendString(string cmd, StringBuilder? ret, int retLen, IntPtr cb);
    private async void AskMic_Click(object s, RoutedEventArgs e)
    {
        if (!_micRecording)
        {
            try
            {
                _micWav = Path.Combine(Path.GetTempPath(), $"pebbles-mic-{Guid.NewGuid():n}.wav");
                mciSendString("close pebbles_mic", null, 0, IntPtr.Zero);
                mciSendString("open new Type waveaudio Alias pebbles_mic", null, 0, IntPtr.Zero);
                mciSendString("set pebbles_mic time format ms bitspersample 16 channels 1 samplespersec 16000", null, 0, IntPtr.Zero);
                mciSendString("record pebbles_mic", null, 0, IntPtr.Zero);
                _micRecording = true;
                AskMicBtn.Content = "\uE71A"; AskMicBtn.ToolTip = "Stop"; // a square
                AskInfo.Text = "Listening... press the square when finished.";
            }
            catch (Exception x) { Log.Write(x); Say("Could not start microphone."); }
            return;
        }
        _micRecording = false;
        AskMicBtn.Content = "\uE712"; // three dots
         AskMicBtn.IsEnabled = false;
        var wav = _micWav; _micWav = "";
        try
        {
            mciSendString("stop pebbles_mic", null, 0, IntPtr.Zero);
            mciSendString($"save pebbles_mic \"{wav}\"", null, 0, IntPtr.Zero);
            mciSendString("close pebbles_mic", null, 0, IntPtr.Zero);
            var text = await Task.Run(() => TranscribeAskWav(wav));
            if (!string.IsNullOrWhiteSpace(text))
            {
                AskBox.Text = string.IsNullOrWhiteSpace(AskBox.Text) ? text.Trim() : AskBox.Text.TrimEnd() + " " + text.Trim();
                AskBox.Focus(); AskBox.CaretIndex = AskBox.Text.Length;
            }
            else Say("Could not hear speech. Try again.");
        }
        catch (Exception x) { Log.Write(x); Say("Speech recognition failed."); }
        finally
        {
            try { if (wav != "" && File.Exists(wav)) File.Delete(wav); } catch { }
            AskMicBtn.Content = "\uE720"; AskMicBtn.ToolTip = "Speak your question"; AskMicBtn.IsEnabled = true; LoadAsk();
        }
    }
    private static string TranscribeAskWav(string wav)
    {
        if (!File.Exists(wav) || new FileInfo(wav).Length < 2000) return "";
        // Fallback using Windows built-in speech recognition via PowerShell (works offline without extra packages)
        var psi = new ProcessStartInfo("powershell.exe", $"-NoProfile -Command \"Add-Type -AssemblyName System.Speech; $r = New-Object System.Speech.Recognition.SpeechRecognitionEngine; $r.LoadGrammar((New-Object System.Speech.Recognition.DictationGrammar)); $r.SetInputToWaveFile('{wav.Replace("'", "''")}'); $res = $r.Recognize(); if ($res) {{ $res.Text }}\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
        using var p = Process.Start(psi);
        if (p == null) return "";
        var outp = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit(15000);
        return outp;
    }
    // while it reads on mains power, Windows does not put an unused PC to sleep; the screen may still go dark
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint f);
    private static void Awake(bool on) { if (!on || !ProjectScanner.IsOnBattery()) SetThreadExecutionState(on ? 0x80000001 : 0x80000000); }
    // ---- the shortcut works in every program ----
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr w, int id, uint mod, uint key); [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr w, int id);
    private bool SetKey()
    {
        var h = new WindowInteropHelper(this).Handle; UnregisterHotKey(h, 77); var k = _b.Settings().RefineKey; if (k == "") return true; var p = k.Split('+'); uint mod = 0x4000; foreach (var x in p[..^1]) mod |= x switch { "Alt" => 1u, "Ctrl" => 2u, "Shift" => 4u, _ => 0u };
        return Enum.TryParse<System.Windows.Input.Key>(p[^1], out var key) && RegisterHotKey(h, 77, mod, (uint)System.Windows.Input.KeyInterop.VirtualKeyFromKey(key));
    }
    private void StartKey() { HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook((IntPtr _, int m, IntPtr w, IntPtr _, ref bool done) => { if (m == 0x0312 && (int)w == 77) { done = true; if (_refining == null) _ = RefineNow(true); } return IntPtr.Zero; }); SetKey(); }
}
