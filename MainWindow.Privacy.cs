using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Pebbles.Models;
using Pebbles.Services;
using Windows.Security.Credentials.UI;

namespace Pebbles;

public class AccessRow
{
    public string App { get; init; } = ""; public HashSet<string> Parts { get; init; } = new(); public bool Contacts { get; init; }
    public bool Technical => Parts.Contains(Sections.Technical); public bool Professional => Parts.Contains(Sections.Professional); public bool Study => Parts.Contains(Sections.Study); public bool Personal => Parts.Contains(Sections.Personal);
    public string NameT => App + " may read Technical"; public string NameP => App + " may read Professional"; public string NameS => App + " may read Study"; public string NameX => App + " may read Personal"; public string NameC => App + " may read Contacts and Links";
}

/// <summary>Who may read what, the reading list, the local AI, saving new chats at once, and new projects.</summary>
public partial class MainWindow
{
    // ---- the Windows PIN ----
    private DateTime _shown = DateTime.MinValue;
    /// <summary>Asks for the Windows PIN, face or fingerprint. One answer counts for five minutes on this page.</summary>
    private async Task<bool> VerifyOwner(string why)
    {
        if (DateTime.Now - _shown < TimeSpan.FromMinutes(5)) return true;
        if (await UserConsentVerifier.CheckAvailabilityAsync() != UserConsentVerifierAvailability.Available) { Say("Set a Windows PIN first. Windows Settings opens on the right page."); Process.Start(new ProcessStartInfo("ms-settings:signinoptions") { UseShellExecute = true }); return false; }
        if (await UserConsentVerifierInterop.RequestVerificationForWindowAsync(new WindowInteropHelper(this).Handle, why) != UserConsentVerificationResult.Verified) return false; _shown = DateTime.Now; return true;
    }

    // ---- who may read what ----
    private void LoadPrivacy()
    {
        var a = Access.Load(); foreach (var c in Connect.Apps().Where(c => c.Connected)) a.TryAdd(c.Name, Access.Start.ToList());
        var ca = Access.ContactsApps();
        AccessList.ItemsSource = a.OrderBy(x => x.Key).Select(x => new AccessRow { App = x.Key, Parts = x.Value.ToHashSet(), Contacts = ca.Contains(x.Key) }).ToList(); AccessNone.Visibility = a.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var n = Sections.Count(_b); string C(string s) => n.GetValueOrDefault(s).ToString("N0");
        PartCount.Text = $"Your questions so far: {C(Sections.Technical)} technical, {C(Sections.Professional)} professional, {C(Sections.Study)} study, {C(Sections.Personal)} personal and {C(Sections.Unsure)} not clear. Unclear ones go only to an app that may read all four.";
        var l = Access.Reads(_b); ReadsList.ItemsSource = l; ReadsNone.Visibility = l.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var tel = Access.Stats(_b);
        TelemetrySummary.Text = tel.Calls == 0
            ? "No AI app has read anything yet."
            : $"{tel.Calls:N0} answers given, about {tel.TokensReturned:N0} tokens. The full chats behind them hold about {tel.EstimatedRawTokens:N0}."
              + (tel.TopTools.Count > 0 ? "\nTop: " + string.Join(" · ", tel.TopTools.Take(3).Select(t => $"{t.Tool} ({t.Count}×, ~{t.AvgTok} tok)")) : "");
        LoadScopeLocks(a.Keys.OrderBy(x => x).ToList());
    }
    private void LoadScopeLocks(List<string> apps)
    {
        var selApp = ScopeAppPick.SelectedItem as string;
        ScopeAppPick.ItemsSource = apps;
        if (apps.Count > 0) ScopeAppPick.SelectedItem = selApp != null && apps.Contains(selApp) ? selApp : apps[0];
        var projs = _b.Projects().Where(p => !Topics.Is(p.Name) && p.Name != Brain.Unsorted).Select(p => p.Name).ToList();
        var selProj = ScopeProjPick.SelectedItem as string;
        ScopeProjPick.ItemsSource = projs;
        if (projs.Count > 0) ScopeProjPick.SelectedItem = selProj != null && projs.Contains(selProj) ? selProj : projs[0];
        RefreshScopeButton();
    }
    private void RefreshScopeButton()
    {
        var app = ScopeAppPick.SelectedItem as string ?? "";
        var proj = ScopeProjPick.SelectedItem as string ?? "";
        var locked = app != "" ? Access.LockedProjects(app) : new HashSet<string>();
        bool isLocked = proj != "" && locked.Contains(proj);
        ScopeLockBtn.Content = isLocked ? "Unlock project" : "Lock project";
        ScopeLockBtn.IsEnabled = app != "" && proj != "";
        ScopeLockedInfo.Text = locked.Count == 0
            ? $"All projects open to {(app == "" ? "selected app" : app)} (subject to category checkboxes above)."
            : $"{app} cannot read: {string.Join(", ", locked.OrderBy(x => x))}";
    }
    private void ScopeApp_Changed(object s, SelectionChangedEventArgs e) => RefreshScopeButton();
    private void ScopeProj_Changed(object s, SelectionChangedEventArgs e) => RefreshScopeButton();
    private async void ScopeLock_Click(object s, RoutedEventArgs e)
    {
        if (ScopeAppPick.SelectedItem is not string app || ScopeProjPick.SelectedItem is not string proj) return;
        bool isLocked = Access.LockedProjects(app).Contains(proj);
        if (isLocked && !await VerifyOwner($"Allow {app} to read project '{proj}'")) return;
        Access.SetProjectLock(app, proj, !isLocked);
        Say(!isLocked ? $"{proj} is now locked for {app}" : $"{proj} unlocked for {app}");
        RefreshScopeButton();
    }
    private void CopyHook_Click(object s, RoutedEventArgs e) => Copy(Connect.HookSnippet(), "PreToolUse hook copied. Paste into Claude Code settings.json.");
    private async void Access_Click(object s, RoutedEventArgs e)
    {
        var box = (CheckBox)s; var row = (AccessRow)box.DataContext; var part = (string)box.Tag; bool on = box.IsChecked == true;
        try
        {
            if (part == "contacts")
            {
                if (on && !await VerifyOwner($"Let {row.App} read phone numbers, emails and public links")) { box.IsChecked = false; return; }
                Access.SetContacts(row.App, on);
                Say(on ? $"{row.App} may see phone numbers, emails and public links now" : $"{row.App} no longer sees phone numbers or emails");
                LoadPrivacy();
                return;
            }
            if (on && !await VerifyOwner($"Let {row.App} read your {part} part")) { box.IsChecked = false; return; } // closing needs no PIN, opening does
            var p = Access.Of(row.App); if (on) p.Add(part); else p.Remove(part); Access.Set(row.App, p); Say(on ? $"{row.App} may read {part} now" : $"{row.App} can no longer read {part}"); LoadPrivacy();
        }
        catch (Exception x) { Log.Write(x); box.IsChecked = !on; Say(x.Message); }
    }

    // ---- the part of one chat ----
    private bool _parting;
    private async void ShowPart(Chat c)
    {
        _parting = true; if (PartBox.Items.Count == 0) PartBox.ItemsSource = new[] { "Technical", "Professional", "Study", "Personal", "Not clear" }; PartBox.SelectedIndex = -1; _parting = false; UnlockChat.Visibility = Visibility.Collapsed;
        try
        {
            var (part, locked) = await Task.Run(() => (Sections.Mostly(_b, c.Id), _b.Messages(c.Id).Any(m => m.Text == Sections.Locked))); if (_open != c) return;
            _parting = true; PartBox.SelectedIndex = part == Sections.Unsure ? 4 : Array.IndexOf(new[] { Sections.Technical, Sections.Professional, Sections.Study, Sections.Personal }, part); _parting = false; UnlockChat.Visibility = locked ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception e) { Log.Write(e); }
    }
    private async void Part_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_parting || _open is not { } c || PartBox.SelectedIndex < 0) return; var to = new[] { Sections.Technical, Sections.Professional, Sections.Study, Sections.Personal, Sections.Unsure }[PartBox.SelectedIndex];
        try
        {
            if (to != Sections.Personal && _b.Messages(c.Id).Any(m => m.Text == Sections.Locked) && !await VerifyOwner("Unlock this chat")) { ShowPart(c); return; }
            await Task.Run(() => Sections.Set(_b, c.Id, to)); Say(to == Sections.Personal ? "This chat is personal and locked now" : $"This chat is {(to == Sections.Unsure ? "not clear" : to)} now"); await Find(true); if (_open == c && _b.Get(c.Id) is { } now) Read(now);
        }
        catch (Exception x) { Log.Write(x); Say(x.Message); }
    }
    private async void UnlockChat_Click(object s, RoutedEventArgs e)
    {
        if (_open is not { } c || !await VerifyOwner("Read this personal chat")) return;
        try { var v = _b.For(Sections.All); var (m, t) = await Task.Run(() => (v.Messages(c.Id), v.Get(c.Id)?.Title)); if (_open != c) return; Messages.ItemsSource = m; ReadTitle.Text = t ?? c.Title; UnlockChat.Visibility = Visibility.Collapsed; } catch (Exception x) { Log.Write(x); Say(x.Message); }
    }

    // ---- chats from the browser ----
    private string? _seen;
    private void LoadBrowser()
    {
        bool here = !AppPaths.Packaged && Directory.Exists(Browser.Folder); BrowserBox.Visibility = here ? Visibility.Visible : Visibility.Collapsed; if (!here) return;
        BrowserList.ItemsSource = Browser.Installed(); BrowserState.Text = Browser.LastSaved is { } t ? $"Working. Last chat saved {(t.Date == DateTime.Today ? "today at " + t.ToString("HH:mm") : t.ToString("d MMM"))}." : "Not set up yet.";
    }
    private void BrowserSet_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var a = (Browser.App)((FrameworkElement)s).DataContext; Browser.Register(); Browser.Open(a); BrowserSteps.Visibility = Visibility.Visible;
        BrowserHow.Text = $"1. In {a.Name}, turn on Developer mode.\n2. Press Load unpacked.\n3. Paste this folder into the window that opens and press Select Folder:\n{Browser.Folder}\n\nIf {a.Name} opened without the extensions page, type {a.Page} in its address bar."; Copy(Browser.Folder, "The folder is copied. Follow the three steps in the browser.");
    });

    // ---- saving new chats at once ----
    private Live? _live;
    private void StartLive() { _live = new Live(() => { if (!_shutting) Dispatcher.Invoke(() => Scan(false, true)).GetAwaiter().GetResult(); }); Closed += (_, _) => _live.Dispose(); }

    // ---- the local AI ----
    private CancellationTokenSource? _refining, _fetching; private string _llmSay = ""; private bool _llmLoading;
    private static readonly string[] Times = { "Only when I ask", "02:00", "07:00", "13:00", "18:00", "21:00", "23:00" }, Keys = { "No shortcut", "Ctrl+Alt+P", "Ctrl+Alt+M", "Ctrl+Alt+R", "Ctrl+Shift+F9" };
    private async void LoadLocal()
    {
        var s = _b.Settings(); _llmLoading = true; if (RefAt.Items.Count == 0) { RefAt.ItemsSource = Times; RefKey.ItemsSource = Keys; } RefAt.Text = s.RefineAt == "" ? Times[0] : s.RefineAt; RefKey.SelectedItem = s.RefineKey == "" ? Keys[0] : s.RefineKey; _llmLoading = false; ShowLocal();
        var o = await LocalAi.Ollama(); _llmLoading = true; OllamaBox.Visibility = o.Count > 0 ? Visibility.Visible : Visibility.Collapsed; OllamaNone.Visibility = o.Count > 0 ? Visibility.Collapsed : Visibility.Visible; OllamaList.ItemsSource = o; OllamaList.SelectedItem = s.LocalAi.StartsWith("ollama:") ? s.LocalAi[7..] : null; _llmLoading = false;
    }
    private void ShowLocal()
    {
        var s = _b.Settings(); foreach (var (c, b, r) in new[] { (LocalAi.Models[0], SmallBtn, SmallRemove), (LocalAi.Models[1], LargeBtn, LargeRemove), (LocalAi.Models[2], TinyBtn, TinyRemove) })
        {
            bool have = LocalAi.Have(c) && LocalAi.HaveEngine; b.Content = _fetching != null && (string)b.Tag == _fetchId ? "Stop" : s.LocalAi == c.Id && have ? "In use" : have ? "Use" : $"Get it, {LocalAi.Missing(c) / 1e9:0.0} GB"; b.IsEnabled = !(s.LocalAi == c.Id && have) && (_fetching == null || (string)b.Tag == _fetchId); r.Visibility = LocalAi.Have(c) && _refining == null ? Visibility.Visible : Visibility.Collapsed;
        }
        var best = LocalAi.BestHere; PcInfo.Text = LocalAi.PcText + (best == "" ? " That is too little for a local AI. Saving, searching and sharing chats work without one." : $" {LocalAi.Models.First(m => m.Id == best).Name} suits it best.{(LocalAi.Light("2b") ? $" The processor does the work, so it is slower: it reads the chats of the last {Refine.LightDays} days, newest first. Older ones can still be searched." : "")}");
        foreach (var (id, b) in new[] { ("2b", TinyBtn), ("4b", SmallBtn), ("9b", LargeBtn) }) { b.Style = (Style)FindResource(id == best && s.LocalAi == "" ? "Main" : "Btn"); }
        FastBox.Visibility = LocalAi.CanCuda && !LocalAi.HaveCuda && LocalAi.HaveEngine ? Visibility.Visible : Visibility.Collapsed; FastBtn.Content = _fetching != null && _fetchId == "cuda" ? "Stop" : $"Get it, {LocalAi.Missing(null) / 1e9:0.0} GB"; FastBtn.IsEnabled = _fetching == null || _fetchId == "cuda";
        FileName.Text = s.LocalAi.StartsWith("file:") ? s.LocalAi[5..] : "A .gguf file you already have"; bool ready = s.LocalAi != "" && LocalAi.Ready(s.LocalAi); int left = ready ? new Refine(_b).Left() : 0; ShowLearned();
        RefBtn.Content = _refining != null ? "Stop" : "Read new chats now"; RefBtn.IsEnabled = ready; LocalOff.Visibility = s.LocalAi != "" ? Visibility.Visible : Visibility.Collapsed;
        if (_fetching == null && _refining == null) RefInfo.Text = _llmSay != "" ? _llmSay : !ready ? "Off. Simple rules sort new chats at once, also without a local AI." : left == 0 ? $"{LocalAi.Name(s.LocalAi)} has read every chat." : $"{LocalAi.Name(s.LocalAi)} still has {left:N0} chats to read.";
    }
    private string _fetchId = "";
    private async void Model_Click(object s, RoutedEventArgs e)
    {
        if (_fetching != null) { _fetching.Cancel(); return; } var c = LocalAi.Models.First(m => m.Id == (string)((Button)s).Tag); _llmSay = "";
        if (!LocalAi.Have(c) || !LocalAi.HaveEngine)
        {
            _fetching = new(); _fetchId = c.Id; ShowLocal(); RefInfo.Text = "Getting the model. You can stop and go on later.";
            try { await Task.Run(() => LocalAi.Download(c, p => Dispatcher.BeginInvoke(() => { if (_fetching != null) RefInfo.Text = $"Getting {c.Name}, {p}%. You can stop and go on later."; }), _fetching.Token)); }
            catch (OperationCanceledException) { _llmSay = "Stopped. Press the button again and it goes on from there."; return; }
            catch (Exception x) { Log.Write(x); _llmSay = x is LocalAi.Problem ? x.Message : "The download did not finish. Check the internet connection and press the button again."; return; }
            finally { _fetching = null; ShowLocal(); }
        }
        Choose(c.Id);
    }
    /// <summary>For PCs that already use a local AI: only the engine for NVIDIA cards.</summary>
    private async void Fast_Click(object s, RoutedEventArgs e)
    {
        if (_fetching != null) { _fetching.Cancel(); return; } _fetching = new(); _fetchId = "cuda"; _llmSay = ""; ShowLocal(); RefInfo.Text = "Getting the faster engine. You can stop and go on later.";
        try { await Task.Run(() => LocalAi.Download(null, p => Dispatcher.BeginInvoke(() => { if (_fetching != null) RefInfo.Text = $"Getting the faster engine, {p}%. You can stop and go on later."; }), _fetching.Token, true)); Say("The faster engine is ready. It is used from the next start of the local AI."); }
        catch (OperationCanceledException) { _llmSay = "Stopped. Press the button again and it goes on from there."; } catch (Exception x) { Log.Write(x); _llmSay = x is LocalAi.Problem ? x.Message : "The download did not finish. Check the internet connection and press the button again."; }
        finally { _fetching = null; ShowLocal(); }
    }
    private void Choose(string id) { Try(() => { var x = _b.Settings(); x.LocalAi = id; _b.SaveSettings(x); }); _llmSay = ""; ShowLocal(); LoadAi(); if (id != "") _ = RefineNow(true); }
    private void ModelRemove_Click(object s, RoutedEventArgs e) => Try(() => { var c = LocalAi.Models.First(m => m.Id == (string)((Button)s).Tag); LocalAi.Remove(c); if (_b.Settings().LocalAi == c.Id) Choose(""); else ShowLocal(); Say($"{c.Name} is removed from this PC"); });
    private async void ModelFile_Click(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = "AI model|*.gguf", Title = "Choose a model file" }; if (d.ShowDialog(this) != true) return; if (!LocalAi.IsModel(d.FileName)) { Say("This is not a model file that Pebbles can use. It needs a .gguf file."); return; }
        if (!LocalAi.HaveEngine)
        {
            _fetching = new(); _fetchId = "engine"; ShowLocal(); RefInfo.Text = "Getting the small program that runs the model, 31 MB."; try { await Task.Run(() => LocalAi.Download(null, _ => { }, _fetching.Token)); } catch (Exception x) { Log.Write(x); _llmSay = x is LocalAi.Problem ? x.Message : "The download did not finish. Try again."; return; } finally { _fetching = null; ShowLocal(); }
        }
        Choose("file:" + d.FileName);
    }
    private void Ollama_Changed(object s, SelectionChangedEventArgs e) { if (!_llmLoading && OllamaList.SelectedItem is string m) Choose("ollama:" + m); }
    private void OllamaGet_Click(object s, RoutedEventArgs e) => Process.Start(new ProcessStartInfo("https://ollama.com/download") { UseShellExecute = true });
    private void LocalOff_Click(object s, RoutedEventArgs e) { _refining?.Cancel(); Choose(""); }
    private void RefAt_Changed(object s, RoutedEventArgs e)
    {
        if (_llmLoading) return; var t = RefAt.Text.Trim(); var x = _b.Settings(); string at = t == Times[0] || t == "" ? "" : TimeOnly.TryParse(t, out var o) ? o.ToString("HH:mm") : "?"; if (at == "?") { Say("Write a time like 21:30."); RefAt.Text = x.RefineAt == "" ? Times[0] : x.RefineAt; return; }
        if (at == x.RefineAt) return; Try(() => { x.RefineAt = at; _b.SaveSettings(x); Say(at == "" ? "The local AI reads only when you ask" : $"The local AI reads new chats every day at {at}"); });
    }
    private void RefAt_Picked(object s, SelectionChangedEventArgs e) { if (!_llmLoading && RefAt.SelectedItem is string) Dispatcher.BeginInvoke(() => RefAt_Changed(s, e)); }
    private void RefKey_Changed(object s, SelectionChangedEventArgs e) { if (_llmLoading || RefKey.SelectedItem is not string k) return; Try(() => { var x = _b.Settings(); x.RefineKey = k == Keys[0] ? "" : k; _b.SaveSettings(x); if (!SetKey()) Say("Another program already uses this shortcut. Choose a different one."); }); }
    private void Refine_Click(object s, RoutedEventArgs e) { if (_refining != null) { Keep(false); _refining.Cancel(); } else _ = RefineNow(true); }
    /// <param name="asked">The user wants it now. Otherwise it waits while the PC runs on battery.</param>
    private async Task RefineNow(bool asked)
    {
        var s = _b.Settings(); if (_refining != null || _shutting) return; if (s.LocalAi == "" || !LocalAi.Ready(s.LocalAi)) { if (asked) Say("Choose a local AI in Settings first."); return; }
        var stop = _refining = new(); _llmSay = ""; ShowLocal(); RefInfo.Text = "Starting the local AI."; var w = Stopwatch.StartNew(); int n = 0;
        try
        {
            await Scan(false, true);
            if (asked) Keep(true); Awake(true); long shown = 0;
            // finding the right project or topic takes a few minutes once, and seconds later
            var moved = await Task.Run(() => new Topics(_b).Run(s.LocalAi, (i, k) => Dispatcher.BeginInvoke(() => { if (_refining == stop) RefInfo.Text = $"Finding the project or topic of each chat, {i:N0} of {k:N0} done. Then it reads new messages. You can keep working."; }), () => !_shutting && !stop.IsCancellationRequested && (asked || !ProjectScanner.IsOnBattery()), stop.Token)); if (moved > 0 && NavProjects.IsChecked == true) LoadProjects(); w.Restart();
            n = await Task.Run(() => new Refine(_b).Run(s.LocalAi, t => Dispatcher.BeginInvoke(() =>
            {
                if (_refining != stop) return; var left = t.Done > 40 ? TimeSpan.FromSeconds(w.Elapsed.TotalSeconds / t.Done * (t.All - t.Done)) : TimeSpan.Zero;
                if (t.Waits) { RefInfo.Text = $"Another program needs the whole graphics card, so reading waits and goes on by itself. {t.Done:N0} of {t.All:N0} messages are read and saved."; return; }
                RefInfo.Text = $"Read {t.Done:N0} of {t.All:N0} messages{(left > TimeSpan.Zero ? $", about {(left.TotalMinutes < 90 ? $"{Math.Max(1, left.TotalMinutes):0} min" : $"{left.TotalHours:0.0} hours")} left" : "")}. You can keep working. What is read is saved.{(t.Shared ? " Other programs are using the graphics card, so it is slower now." : "")}";
                if (SettingsView.IsVisible && Environment.TickCount64 - shown > 5000) { shown = Environment.TickCount64; ShowLearned(); }
            }), () => !_shutting && !stop.IsCancellationRequested && (asked || !ProjectScanner.IsOnBattery()), stop.Token));
            if (!_shutting) Keep(false);
            _llmSay = ""; if (!_shutting) _ = BuildStory(false); if (asked && n > 0) Say($"The local AI read {n:N0} chats");
        }
        catch (OperationCanceledException) { _llmSay = "Stopped. What it has read is saved."; }
        catch (Exception x) { Log.Write(x); _llmSay = x is LocalAi.Problem ? x.Message : "The local AI stopped. What it has read is saved."; if (asked) Say(_llmSay); }
        finally { _refining = null; Awake(false); if (!IsVisible && !_shutting) { _shutting = true; Close(); } if (!_shutting) { Try(() => { var x = _b.Settings(); x.RefineLast = DateTime.Now; _b.SaveSettings(x); }); ShowLocal(); if (PrivacyView.IsVisible) LoadPrivacy(); } }
    }
    private void Keep(bool on) => Try(() => { var x = _b.Settings(); if (x.RefineOn == on) return; x.RefineOn = on; _b.SaveSettings(x); });
    // while it reads on mains power, Windows does not put an unused PC to sleep; the screen may still go dark
    [DllImport("kernel32.dll")] private static extern uint SetThreadExecutionState(uint f);
    private static void Awake(bool on) { if (!on || !ProjectScanner.IsOnBattery()) SetThreadExecutionState(on ? 0x80000001 : 0x80000000); }
    private void ShowLearned()
    {
        try { var r = new Refine(_b).Result(6); LearnedBox.Visibility = r.Sorted + r.Facts > 0 ? Visibility.Visible : Visibility.Collapsed; LearnedInfo.Text = $"{r.Facts:N0} facts noted, {r.Sorted:N0} messages sorted. AI apps you connect get the facts of the parts you allow. Personal facts stay locked and are not shown here."; } catch (Exception e) { Log.Write(e); }
    }
    /// <summary>Closing the window must not silently end a long reading.</summary>
    private void AskClose(System.ComponentModel.CancelEventArgs e)
    {
        if (_refining == null || _shutting || !IsVisible) return;
        var a = MessageBox.Show(this, "The local AI is still reading your chats. Keep reading in the background?\n\nYes: the window closes and Pebbles ends when it is done. Open Pebbles again to see it.\nNo: it stops now and goes on the next time you open Pebbles.", "Pebbles", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
        if (a == MessageBoxResult.No) return; e.Cancel = true; if (a == MessageBoxResult.Yes) { LockVault(); Hide(); }
    }
    /// <summary>Checked each minute. A time missed while the PC was off is made up for the same day.</summary>
    private void DailyRefine()
    {
        var s = _b.Settings(); if (s.RefineAt == "" || s.LocalAi == "" || _refining != null || !TimeOnly.TryParse(s.RefineAt, out var at) || ProjectScanner.IsOnBattery()) return; var due = DateTime.Today + at.ToTimeSpan();
        if (DateTime.Now >= due && (s.RefineLast ?? DateTime.MinValue) < due) _ = RefineNow(false);
    }

    // ---- the shortcut works in every program ----
    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr w, int id, uint mod, uint key); [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr w, int id);
    private bool SetKey()
    {
        var h = new WindowInteropHelper(this).Handle; UnregisterHotKey(h, 77); var k = _b.Settings().RefineKey; if (k == "") return true; var p = k.Split('+'); uint mod = 0x4000; foreach (var x in p[..^1]) mod |= x switch { "Alt" => 1u, "Ctrl" => 2u, "Shift" => 4u, _ => 0u };
        return Enum.TryParse<System.Windows.Input.Key>(p[^1], out var key) && RegisterHotKey(h, 77, mod, (uint)System.Windows.Input.KeyInterop.VirtualKeyFromKey(key));
    }
    private void StartKey() { HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook((IntPtr _, int m, IntPtr w, IntPtr _, ref bool done) => { if (m == 0x0312 && (int)w == 77) { done = true; if (_refining == null) _ = RefineNow(true); } return IntPtr.Zero; }); SetKey(); }

}
