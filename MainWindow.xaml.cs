using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Win32;
using Pebbles.Models;
using Pebbles.Services;
using Windows.Security.Credentials.UI;

namespace Pebbles;

public class KeyRow : INotifyPropertyChanged
{
    public VaultSecret S = new(); private bool _show, _sure, _selected;
    public bool Show { get => _show; set { _show = value; All(); } }
    public bool Sure { get => _sure; set { _sure = value; All(); } }
    public bool Selected { get => _selected; set { _selected = value; All(); } }
    public string[] Services => VaultService.ServicesList;
    public string Service { get => string.IsNullOrEmpty(S.Service) ? "Other" : S.Service; set { S.Service = value; All(); } }
    public string Label => S.Label;
    public string Info => $"{Service} · {(S.Places.Count > 1 ? $"{S.Places.Count} places" : S.Source)}, {S.AddedAt:d MMM yyyy}";
    public string Shown => S.IsFile ? $"[File: {S.FileName} — private key hidden]" : Show ? S.Value : S.Value.Length > 14 ? S.Value[..4] + "••••••••" + S.Value[^3..] : "••••••••";
    public string ShowText => Show ? "Hide" : "Show"; public string DeleteText => Sure ? "Delete for good" : "Delete";
    public Visibility SaveFileSeen => S.IsFile ? Visibility.Visible : Visibility.Collapsed;
    public Visibility ShowBtnSeen => S.IsFile ? Visibility.Collapsed : Visibility.Visible;
    public event PropertyChangedEventHandler? PropertyChanged; private void All() => PropertyChanged?.Invoke(this, new(null));
}
public class ShareRow { public Chat Chat { get; set; } = new(); public bool On { get; set; } }
public class RepoRow : INotifyPropertyChanged
{
    public Repo R { get; } public RepoRow(Repo r) => R = r; private bool _sure; public bool Sure { get => _sure; set { _sure = value; PropertyChanged?.Invoke(this, new(null)); } }
    public string Name => R.Name; public string Info => string.Join(", ", new[] { R.Private ? "Private" : "Public", R.Archived ? "archived" : "", R.Fork ? "fork" : "", R.Language, R.Pushed.Year > 2000 ? R.Pushed.ToString("d MMM yyyy") : "" }.Where(x => x != ""));
    public string Tips => R.Tips() is { Count: > 0 } t ? "Improve: " + string.Join(", ", t) : ""; public Visibility HasTips => Tips == "" ? Visibility.Collapsed : Visibility.Visible;
    public string Act => R.Private ? "Use for Team" : Sure ? "Yes, make private" : "Make private"; public event PropertyChangedEventHandler? PropertyChanged;
}
public record AppRow(Connect.App App, bool SeenInAccess = false)
{
    public string Name => App.Name;
    public string Action => App.Config == "" ? (SeenInAccess ? "Connected" : "Not installed") : !App.Installed ? "Not installed" : App.Connected ? "Connect again" : "Connect";
    public bool Can => App.Config != "" && App.Installed;
    public Visibility DisconnectSeen => (App.Connected || SeenInAccess) ? Visibility.Visible : Visibility.Collapsed;
}

public partial class MainWindow : Window
{
    private readonly Brain _b; private readonly DispatcherTimer _type, _scan, _lock, _toast, _usbDebounce; private Chat? _open; private string _project = ""; private bool _busy, _loading, _shutting, _usbBusy; private DateTime _lastCodeScan = DateTime.MinValue, _lastBgScan = DateTime.MinValue;
    private List<KeyRow> _keys = new();
    [DllImport("kernel32.dll")] private static extern bool SetProcessWorkingSetSize(IntPtr proc, IntPtr min, IntPtr max);

    public MainWindow(Brain b)
    {
        _b = b; _way = new(b); InitializeComponent(); Try(() => Teams.Repair(b)); _way.Got += (r, by, n) => Dispatcher.BeginInvoke(() => LiveGot(r, by, n)); _way.Changed += () => Dispatcher.BeginInvoke(() => { if (TeamOpen.IsVisible) ShowState(); });
        _type = Timer(160, () => { _type!.Stop(); _ = Find(); });
        _toast = Timer(4500, () => { _toast!.Stop(); Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(180))); });
        _lock = Timer(300_000, () => LockVault());
        _usbDebounce = Timer(2200, () => { _usbDebounce!.Stop(); _ = PollUsbNow(false); });
        _scan = Timer(300_000, () => _ = Scan(false)); _scan.Start(); Timer(30_000, () => _ = AutoSync()).Start(); Timer(45_000, () => _ = PollUsbNow(false)).Start(); Timer(120_000, () => { Try(DailyRefine); _ = LookForNew(); _ = AutoCode(); }).Start();
        Map.Open += c => { NavHome.IsChecked = true; Read(c); }; Map.Hint += t => MapTip.Text = t;
        Map.OpenProject += p => { _project = p; NavProjects.IsChecked = true; };
        Map.HoverChanged += h => { if (h == null) { MapHoverCard.Visibility = Visibility.Collapsed; return; } MapHoverBadge.Text = h.Badge; MapHoverTitle.Text = h.Title; MapHoverStats.Text = h.Stats; MapHoverDetail.Text = h.Detail; MapHoverCard.Visibility = Visibility.Visible; };
        MapModePick.ItemsSource = new[] { "Solar Orbit", "Mind Branch", "3D Galaxy" }; MapModePick.SelectedIndex = 0;
        MapThemePick.ItemsSource = new[] { "Aurora Dark", "Cyber Midnight", "Solaris Warm", "Minimal Paper" }; MapThemePick.SelectedIndex = 0;
        SourceInitialized += (_, _) => { if (PresentationSource.FromVisual(this) is HwndSource hs) hs.AddHook(UsbWndProc); };
        StateChanged += (_, _) =>
        {
            if (WindowState == WindowState.Minimized) { LockVault(); _shown = DateTime.MinValue; TrimIdleMemory(); }
            else if (ChatList.ItemsSource == null && Browse.IsVisible) { _ = Find(); ShowNotes(); }
        };
        PreviewKeyDown += (_, e) => { if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { NavHome.IsChecked = true; Search.Focus(); Search.SelectAll(); e.Handled = true; } else if (e.Key == Key.Escape && Reader.IsVisible) CloseReader_Click(this, e); };
        SizeChanged += (_, _) => Fit(); Closing += (_, e) => AskClose(e); Closed += (_, _) => { _shutting = true; _lan?.Dispose(); _way.Dispose(); _cloud?.Cancel(); _asking?.Cancel(); LocalAi.Quit(); };
        Loaded += async (_, _) =>
        {
            bool bg = WindowState == WindowState.Minimized;
            if (!bg)
            {
                if (_b.Settings().LocalAi is { Length: > 0 } ai && LocalAi.Ready(ai)) NavAsk.IsChecked = true;
                else Search.Focus();
                await Find(); ShowNotes();
            }
            StartKey();
            if (UsbInbox.Paired && !UsbInbox.IsPaused) _ = PollUsbNow(false);
            await Scan(false); StartLive(); Updates.Clean(); ShowNew(); _ = LookForNew();
            if (_b.Settings().RefineOn && !ProjectScanner.IsOnBattery()) _ = RefineNow(true);
            if (bg) TrimIdleMemory();
        };
    }
    private IntPtr UsbWndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x0219 && (wParam.ToInt64() == 0x0007 || wParam.ToInt64() == 0x8000) && UsbInbox.Paired && !UsbInbox.IsPaused && !_shutting)
        {
            _usbDebounce.Stop();
            _usbDebounce.Start();
        }
        return IntPtr.Zero;
    }
    private async Task PollUsbNow(bool tell)
    {
        if (_usbBusy || _shutting || !UsbInbox.Paired || UsbInbox.IsPaused) return;
        _usbBusy = true;
        try
        {
            var res = await Task.Run(() => UsbInbox.Poll(_b));
            var full = res;
            try { File.WriteAllText(AppPaths.File("usb-status.txt"), DateTime.Now.ToString("g") + " · " + full); } catch { }
            if (PhoneStatus != null) PhoneStatus.Text = full;
            if (TabBrowser.IsChecked == true) LoadPhoneReceipts();
            if (!res.Contains("0 new") && res.StartsWith("USB · "))
            {
                if (WindowState != WindowState.Minimized) { LoadProjects(); await Find(true); }
                Say(full);
            }
            else if (tell) Say(full);
        }
        catch (Exception ex) { Log.Write(ex); }
        finally { _usbBusy = false; }
    }
    private void TrimIdleMemory()
    {
        if (_shutting || _busy || _refining != null) return;
        try
        {
            if (WindowState == WindowState.Minimized)
            {
                if (!Reader.IsVisible) Messages.ItemsSource = null;
                MeaningHost.Close();
            }
            GC.Collect(2, GCCollectionMode.Optimized, false);
            using var p = Process.GetCurrentProcess();
            SetProcessWorkingSetSize(p.Handle, (IntPtr)(-1), (IntPtr)(-1));
        }
        catch { }
    }
    private static DispatcherTimer Timer(int ms, Action a) { var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) }; t.Tick += (_, _) => a(); return t; }

    private void Say(string s) { ToastText.Text = s; Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140))); _toast.Stop(); _toast.Interval = TimeSpan.FromMilliseconds(Math.Clamp(s.Length * 70, 2600, 9000)); _toast.Start(); }
    private void Try(Action a) { try { a(); } catch (Exception e) { Log.Write(e); Say(e.Message); } }

    // ---- pages ----
    private void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (SettingsView == null) return; var n = (RadioButton)sender;
        bool home = n == NavHome, proj = n == NavProjects, set = n == NavSettings;
        foreach (var (v, on) in new (UIElement, bool)[] { (Browse, home || proj), (MapView, n == NavMap), (JourneyView, false), (CodeMapPage, false), (VaultView, n == NavVault), (TeamView, n == NavTeam), (AskView, n == NavAsk), (AboutView, n == NavAbout), (GuideView, n == NavGuide), (SettingsTop, set) }) v.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        if (n != NavVault) LockVault(); if (n != NavAbout) _storyOpen = false;
        if (!set) { foreach (UIElement v in new UIElement[] { SettingsView, PrivacyView, AccountsView }) v.Visibility = Visibility.Collapsed; foreach (var x in Tabs) x.IsChecked = false; }
        Try(() =>
        {
            if (home || proj)
            {
                ProjectCol.Width = new GridLength(proj ? 216 : 0); ProjectList.Visibility = MapBtn.Visibility = proj ? Visibility.Visible : Visibility.Collapsed; ProjectBar.Visibility = Visibility.Collapsed; CloseReader(); _project = "";
                if (proj) { LoadProjects(); if (ProjectList.SelectedIndex < 0 && ProjectList.Items.Count > 0) ProjectList.SelectedIndex = 0; } else ProjectList.SelectedIndex = -1;
                _ = Find(); if (home) ShowNotes(); else NotesBox.Visibility = Visibility.Collapsed;
            }
            else if (n == NavMap)
            {
                Map.Load(_b.List(), KnowledgeGraph.AllFacts(_b, "", true, 160));
                var (_, maxD) = Map.DateBounds();
                MapTimeSlider.Value = 100;
                MapTimeText.Text = "All dates";
                Map.SetCutoff(null);
                Map.Focus();
            }
            else if (n == NavVault) { int k = _b.Vault.Count(); VaultInfo.Text = k < 0 ? "The vault file could not be read. Nothing was changed. Older copies are in the data folder." : $"{k} {(k == 1 ? "key" : "keys")} found in your chats or added by you. Unlock with your Windows PIN, face or fingerprint."; }
            else if (n == NavTeam) LoadTeam();
            else if (n == NavAsk) LoadAsk();
            else if (n == NavAbout) LoadAbout();
            else if (n == NavGuide) { }
            else ShowTab();
        });
    }
    private RadioButton[] Tabs => new[] { TabApps, NavPrivacy, TabBrowser, TabLocal, NavAccounts, TabThis }; private RadioButton? _tab;
    private void Tab_Checked(object s, RoutedEventArgs e) { _tab = (RadioButton)s; if (NavSettings.IsChecked != true) NavSettings.IsChecked = true; else ShowTab(); }
    private void ShowTab()
    {
        _tab ??= TabApps; if (_tab.IsChecked != true) { _tab.IsChecked = true; return; } bool own = _tab == NavPrivacy || _tab == NavAccounts;
        PrivacyView.Visibility = _tab == NavPrivacy ? Visibility.Visible : Visibility.Collapsed; AccountsView.Visibility = _tab == NavAccounts ? Visibility.Visible : Visibility.Collapsed; SettingsView.Visibility = own ? Visibility.Collapsed : Visibility.Visible;
        foreach (var (v, x) in new (UIElement, RadioButton)[] { (SetApps, TabApps), (SetBrowser, TabBrowser), (SetLocal, TabLocal), (SetThis, TabThis) }) v.Visibility = _tab == x ? Visibility.Visible : Visibility.Collapsed; SettingsView.ScrollToTop();
        Try(() =>
        {
            if (_tab == NavPrivacy) LoadPrivacy();
            else if (_tab == NavAccounts) { LoadAccounts(); LoadCloud(); if (new Accounts(_b).Data().GitHubAt is { } t && DateTime.Now - t > TimeSpan.FromHours(24)) _ = GitHub(false); }
            else if (_tab == TabApps) { LoadAppsList(); AdvancedToolsBox.IsChecked = _b.Settings().AdvancedMcpTools; }
            else if (_tab == TabBrowser) { LoadWeb(); LoadExports(); LoadBrowser(); LoadPhoneStatus(); }
            else if (_tab == TabLocal) { ShowMeaning(); LoadLocal(); }
            else { LoadScanRoots(); AutoStart.IsChecked = StartsWithWindows(); IdleCleanupBox.IsChecked = _b.Settings().IdleCleanup; LookText.Text = ""; AutoStart.Visibility = TellNew.Visibility = TellNote.Visibility = LookBtn.Visibility = AppPaths.Packaged ? Visibility.Collapsed : Visibility.Visible; TellNew.IsChecked = _b.Settings().TellUpdates; GitHubUpdatesOptions.Visibility = AppPaths.Packaged ? Visibility.Collapsed : Visibility.Visible;
            AutoUpdate.IsChecked = Updates.CanInstall && _b.Settings().AutoInstallUpdates;
            AutoUpdate.IsEnabled = Updates.CanInstall;
            if (!Updates.CanInstall) AutoUpdateNote.Text = "Automatic installation is available for the Windows setup edition. Portable users can download the new ZIP from GitHub.";
            VersionText.Text = $"Pebbles {Updates.Now.ToString(3)}"; }
        });
    }
    private void Map_Click(object s, RoutedEventArgs e) => NavMap.IsChecked = true;
    private void MapBack_Click(object s, RoutedEventArgs e) => NavProjects.IsChecked = true;
    private void MapReset_Click(object s, RoutedEventArgs e) { MapSearchBox.Text = ""; MapTimeSlider.Value = 100; Map.SetCutoff(null); Map.ResetView(); }
    private void MapMode_Changed(object s, SelectionChangedEventArgs e) { if (MapModePick.SelectedIndex >= 0) Map.SetMode((Controls.MapMode)MapModePick.SelectedIndex); }
    private void MapTheme_Changed(object s, SelectionChangedEventArgs e) { if (MapThemePick.SelectedIndex >= 0) Map.SetTheme((Controls.MapTheme)MapThemePick.SelectedIndex); }
    private void MapSearch_Changed(object s, TextChangedEventArgs e) => Map.SetFilter(MapSearchBox.Text);
    private void MapKg_Changed(object s, RoutedEventArgs e) => Map?.SetShowKg(MapKgCheck.IsChecked == true);
    private void MapTime_Changed(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (Map == null || MapTimeText == null) return;
        if (MapTimeSlider.Value >= 99.5) { MapTimeText.Text = "All dates"; Map.SetCutoff(null); return; }
        var (min, max) = Map.DateBounds();
        var span = Math.Max(1, (max - min).TotalDays);
        var cut = min.AddDays(span * (MapTimeSlider.Value / 100.0));
        MapTimeText.Text = cut.ToString("d MMM yy");
        Map.SetCutoff(cut);
    }
    private void MapSavePng_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var dlg = new SaveFileDialog { FileName = "pebbles-work-map.png", Filter = "PNG image (*.png)|*.png", DefaultExt = "png" };
        if (dlg.ShowDialog(this) != true) return;
        int w = Math.Max(1, (int)Math.Round(MapView.ActualWidth)), h = Math.Max(1, (int)Math.Round(MapView.ActualHeight));
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bmp.Render(MapView);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var fs = File.Create(dlg.FileName);
        enc.Save(fs);
        Say($"Saved map image: {Path.GetFileName(dlg.FileName)}");
    });
    private void ProjectMore_Click(object s, RoutedEventArgs e) => ProjectMore.Visibility = ProjectMore.IsVisible ? Visibility.Collapsed : Visibility.Visible;

    /// <summary>Gives the open chat the room of the project list when the window is narrow.</summary>
    private void Fit() { bool proj = NavProjects.IsChecked == true; ProjectCol.Width = new GridLength(proj && !(Reader.Visibility == Visibility.Visible && ActualWidth < 1100) ? 216 : 0); }

    // ---- chats ----
    private int _q;
    private async Task Find(bool keep = false)
    {
        var text = Search.Text.Trim(); var project = _project; int q = ++_q; var id = keep ? (ChatList.SelectedItem as Chat)?.Id : null;
        try
        {
            var also = new List<string>(); var r = await Task.Run(() => text == "" ? project == "" ? _b.List("c.source NOT IN ('GitHub','LinkedIn')", 150) : _b.List("c.project=$p", 3000, ("$p", project)) : Services.Evidence.Chats(_b, text, 80, project, out also)); if (q != _q) return;
            _loading = true; ChatList.ItemsSource = r; if (id != null) ChatList.SelectedItem = r.FirstOrDefault(c => c.Id == id); _loading = false;
            ListTitle.Text = text == "" ? project == "" ? "Recent" : "" : r.Count == 1 ? "1 result" : $"{r.Count}{(r.Count == 80 ? "+" : "")} results"; if (also.Count > 0 && r.Count > 0) ListTitle.Text += $", also for {string.Join(", ", also.Take(2))}"; ListTitle.Visibility = ListTitle.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            Empty.Visibility = r.Count == 0 ? Visibility.Visible : Visibility.Collapsed; Empty.Text = text != "" ? "No chat has these words. Try fewer words, or a different spelling." : _busy ? "Reading your chats. This takes a minute the first time." : "No chats yet. Use Claude Code, Codex or Antigravity on this PC and they appear here.";
        }
        catch (Exception e) { Log.Write(e); Say(e.Message); }
    }
    private void Search_Changed(object s, TextChangedEventArgs e) { SearchHint.Visibility = Search.Text == "" ? Visibility.Visible : Visibility.Collapsed; _type.Stop(); _type.Start(); }
    private void Search_Key(object s, KeyEventArgs e) { if (e.Key == Key.Down && ChatList.Items.Count > 0) { ChatList.SelectedIndex = 0; (ChatList.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus(); e.Handled = true; } else if (e.Key == Key.Escape && Search.Text != "") { Search.Clear(); e.Handled = true; } }
    private void Chat_Selected(object s, SelectionChangedEventArgs e) { if (!_loading && ChatList.SelectedItem is Chat c) Read(c); }

    private async void Read(Chat c)
    {
        _open = c; ReadTitle.Text = c.Title; ReadInfo.Text = $"{c.Project} from {c.From}, {c.Started:d MMM yyyy}, {c.Count} messages"; MoveBox.Visibility = Visibility.Collapsed; MoveBtn.Visibility = c.Member == "" ? Visibility.Visible : Visibility.Collapsed; ShowExtras(c); ShowPart(c);
        if (!Reader.IsVisible) { ReaderCol.Width = new GridLength(6, GridUnitType.Star); Reader.Visibility = Visibility.Visible; Fit(); if (SystemParameters.ClientAreaAnimation) Reader.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160))); }
        try { var m = await Task.Run(() => _b.Messages(c.Id)); if (_open == c) { Messages.ItemsSource = m; if (m.Count > 0) Messages.ScrollIntoView(m[0]); } } catch (Exception e) { Say(e.Message); }
    }
    private void CloseReader() { _open = null; Reader.Visibility = Visibility.Collapsed; ReaderCol.Width = new GridLength(0); Fit(); Messages.ItemsSource = null; }
    private void CloseReader_Click(object s, RoutedEventArgs e) { CloseReader(); ChatList.SelectedIndex = -1; }
    private void CopyChat_Click(object s, RoutedEventArgs e)
    {
        if (_open == null) return; var sb = new StringBuilder($"# {_open.Title}\n\n"); foreach (var m in _b.Messages(_open.Id)) sb.Append($"## {(m.Role == "user" ? "User" : m.Role == "note" ? "Note" : "AI")}\n{m.Text}\n\n"); Copy(sb.ToString(), "Chat copied");
    }
    private void Copy(string t, string say) => Try(() => { Clipboard.SetDataObject(t, true); Say(say); });
    private async void PairUsb_Click(object sender, RoutedEventArgs e)
    {
        var adb = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Android", "Sdk", "platform-tools", "adb.exe");
        if (!File.Exists(adb))
        {
            var picker = new Microsoft.Win32.OpenFileDialog { Title = "Choose adb.exe from Android SDK Platform-Tools", Filter = "Android Debug Bridge (adb.exe)|adb.exe" };
            if (picker.ShowDialog(this) != true) return;
            adb = picker.FileName;
        }
        if (MessageBox.Show(this, "Open Pebbles on your phone. Connect the USB cable and authorize USB debugging for this PC. This replaces the currently selected phone. Use a trusted device.", "Pair phone by USB", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        PairUsbButton.IsEnabled = false;
        try
        {
            await Task.Run(() => UsbInbox.PairPhone(adb));
            PhoneStatus.Text = "On the phone, tap Pair PC and confirm the receiver key.";
        }
        catch (Exception error) { Log.Write(error); PhoneStatus.Text = "Pairing failed. Open Pebbles on the phone and check the cable and USB debugging authorization."; }
        finally { PairUsbButton.IsEnabled = true; }
    }

    private async void CheckUsb_Click(object s, RoutedEventArgs e)
    {
        PhoneStatus.Text = "Syncing USB…";
        try
        {
            var status = await Task.Run(() => UsbInbox.Poll(_b));
            var full = status;
            PhoneStatus.Text = full;
            LoadPhoneReceipts();
            try { File.WriteAllText(AppPaths.File("usb-status.txt"), DateTime.Now.ToString("g") + " · " + full); } catch { }
            LoadProjects(); await Find();
        }
        catch (Exception error) { Log.Write(error); PhoneStatus.Text = "USB sync unavailable"; }
    }
    private async void PushUsb_Click(object s, RoutedEventArgs e)
    {
        if (MessageBox.Show(this, "Send up to 40 eligible chat excerpts to the paired phone for 24 hours? Chats that have changed or have not been sent go first.", "Send laptop chats", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        PhoneStatus.Text = "Encrypting & pushing laptop chats to phone…";
        try
        {
            var pushed = await Task.Run(() => UsbInbox.PushChatsToPhone(_b));
            PhoneStatus.Text = pushed;
            LoadPhoneReceipts();
            Say(pushed);
        }
        catch (Exception error) { Log.Write(error); PhoneStatus.Text = "Could not push chats to phone"; }
    }
    private void LoadPhoneReceipts()
    {
        var summary = UsbInbox.Receipts(_b);
        PhoneSummary.Text = $"{summary.Received:N0} received on this PC · {summary.Pinned:N0} pinned" +
            (summary.LastSent is int sent ? $" · Last sent to Android: {sent:N0}" : "") +
            "\n" + UsbInbox.TransferSummary(_b);
        PhoneReceipts.ItemsSource = summary.Recent;
    }
    private void PinReceipt_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (sender is Button { DataContext: UsbInbox.Receipt receipt })
        {
            UsbInbox.SetPinned(_b, receipt.Id, !receipt.Pinned);
            LoadPhoneReceipts();
        }
    });
    private void OpenReceipt_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        if (sender is Button { DataContext: UsbInbox.Receipt receipt } && _b.Get(receipt.Id) is { } chat)
        {
            NavHome.IsChecked = true;
            Read(chat);
        }
    });
    private void LoadPhoneStatus()
    {
        LoadPhoneReceipts();
        var p = AppPaths.File("usb-status.txt");
        if (UsbInbox.IsPaused) PhoneStatus.Text = "USB import paused.";
        else if (File.Exists(p)) PhoneStatus.Text = File.ReadAllText(p).Trim();
        else PhoneStatus.Text = UsbInbox.Paired ? "Paired. Plug in USB cable to auto-import." : "Open Pebbles on your phone, connect by USB and choose Pair phone.";
    }
    private void PauseUsb_Click(object s, RoutedEventArgs e) => Try(() => { UsbInbox.Pause(true); PhoneStatus.Text = "USB import paused"; });
    private void ResumeUsb_Click(object s, RoutedEventArgs e) => Try(() => { UsbInbox.Pause(false); PhoneStatus.Text = UsbInbox.Paired ? "Ready for paired USB phone" : "Pair a USB phone first"; });
    private void ImportLog_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var path = AppPaths.File("import-counts.log");
        PhoneStatus.Text = System.IO.File.Exists(path) ? string.Join(Environment.NewLine, System.IO.File.ReadLines(path).TakeLast(8)) : "No imports recorded yet.";
    });
    private void Move_Click(object s, RoutedEventArgs e) { MoveName.ItemsSource = _b.Projects().Select(p => p.Name); MoveName.Text = _open?.Project ?? ""; MoveBox.Visibility = Visibility.Visible; MoveName.Focus(); }
    private void MoveSave_Click(object s, RoutedEventArgs e) => Try(() => { if (_open == null || MoveName.Text.Trim() == "") return; var to = MoveName.Text.Trim(); _b.MoveChat(_open.Id, to); using (var c = _b.Open()) ProjectHierarchy.SetThreadMetadata(c, _open.Id, to, "", "", "", "execution", 1.0, lockScope: true); Say($"Moved and locked to {to}"); MoveBox.Visibility = Visibility.Collapsed; LoadProjects(); _ = Find(); });

    // ---- projects ----
    private void LoadProjects() { var l = _b.Projects(); _loading = true; var v = new System.Windows.Data.ListCollectionView(l); v.GroupDescriptions.Add(new System.Windows.Data.PropertyGroupDescription("Kind")); ProjectList.ItemsSource = v; ProjectList.SelectedItem = l.FirstOrDefault(p => p.Name == _project); _loading = false; ShowSuggestions(); }
    private void ShowSuggestions()
    {
        try
        {
            var sugs = ProjectHierarchy.ListSuggestions(_b);
            if (sugs.Count == 0) { ProjectHierarchy.GenerateSuggestions(_b); sugs = ProjectHierarchy.ListSuggestions(_b); }
            SugList.ItemsSource = sugs.Take(4).ToList();
            SugBox.Visibility = sugs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex) { Log.Write(ex); }
    }
    private void SugAccept_Click(object s, RoutedEventArgs e) => Try(() => { Say(ProjectHierarchy.RespondSuggestion(_b, (string)((Button)s).Tag, true)); LoadProjects(); _ = Find(true); });
    private void SugReject_Click(object s, RoutedEventArgs e) => Try(() => { Say(ProjectHierarchy.RespondSuggestion(_b, (string)((Button)s).Tag, false)); ShowSuggestions(); });
    private async void ReportPdf_Click(object s, RoutedEventArgs e)
    {
        if (_project == "") return;
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = $"{System.Text.RegularExpressions.Regex.Replace(_project, @"[^\w-]", "_")}_Report.pdf", Filter = "PDF file|*.pdf" };
        if (dlg.ShowDialog() != true) return;
        try { var art = await Task.Run(() => ArtifactEngine.GenerateArtifact(_b, "project_dossier", _project, outputPdfPath: dlg.FileName)); Say($"Saved {art.PdfPages}-page report PDF to {Path.GetFileName(dlg.FileName)}"); }
        catch (Exception x) { Log.Write(x); Say(x.Message); }
    }
    private async void LinkedInPost_Click(object s, RoutedEventArgs e)
    {
        if (_project == "") return;
        try { var art = await Task.Run(() => ArtifactEngine.GenerateArtifact(_b, "linkedin_post", _project)); Copy(art.Markdown, "LinkedIn post copied."); }
        catch (Exception x) { Log.Write(x); Say(x.Message); }
    }
    private async void WhatBuilt_Click(object s, RoutedEventArgs e)
    {
        if (_project == "") return;
        try { var fps = await Task.Run(() => ExecutionMap.Query(_b, _project, limit: 15)); var text = fps.Count == 0 ? "No verified Git/code footprints recorded for this project yet." : string.Join("\n", fps.Select(f => $"[{f.Timestamp}] {(f.DiffSummary != "" ? f.DiffSummary : f.ToolActionSummary)} ({f.TouchedFilesJson})")); Copy(text, $"{fps.Count} verified code items copied."); }
        catch (Exception x) { Log.Write(x); Say(x.Message); }
    }
    private async void Decisions_Click(object s, RoutedEventArgs e)
    {
        if (_project == "") return;
        try { var t = await Task.Run(() => ProjectHierarchy.GetDecisionsAndTasks(_b, _project)); Copy(t, "Decisions & open tasks copied."); }
        catch (Exception x) { Log.Write(x); Say(x.Message); }
    }
    private string _projectDir = "";
    private void Project_Selected(object s, SelectionChangedEventArgs e)
    {
        if (_loading || ProjectList.SelectedItem is not ProjectInfo p) return; _project = p.Name; CloseReader(); JoinBox.Visibility = Visibility.Collapsed; ProjectName.Text = p.Name; var a = _b.Rules().FirstOrDefault(r => r.Name == p.Name)?.About ?? Topics.All.Where(t => t.Name == p.Name).Select(t => "Chats without a project: " + t.About + ". Move a chat if it belongs somewhere else.").FirstOrDefault() ?? "";
        var cp = CodeMap.ResolveProject(_b, p.Name);
        _projectDir = cp?.Root ?? _b.List(Topics.Is(p.Name) ? "0" : "c.project=$p AND c.member='' AND c.cwd != ''", 5, ("$p", p.Name)).Select(c => c.Cwd).FirstOrDefault(Directory.Exists) ?? "";
        var meta = cp != null ? $"{cp.Kind}{(cp.Branch != "" ? " (" + cp.Branch + ")" : "")} · {cp.Files:N0} files · {cp.Symbols:N0} symbols · {cp.Root}" : (_projectDir != "" ? _projectDir : "");
        var full = string.Join("\n", new[] { a, meta }.Where(x => x != ""));
        ProjectAbout.Text = full; ProjectAbout.Visibility = full == "" ? Visibility.Collapsed : Visibility.Visible; ProjectBar.Visibility = Visibility.Visible;
        JoinBtn.Visibility = Topics.Is(p.Name) ? Visibility.Collapsed : Visibility.Visible;
        RepoMapBtn.Visibility = cp != null ? Visibility.Visible : Visibility.Collapsed;
        CodeBox.Visibility = Visibility.Collapsed; CodeBtn.Visibility = _projectDir != "" && !Topics.Is(p.Name) && Directory.Exists(_projectDir) ? Visibility.Visible : Visibility.Collapsed; CodeMapBtn.Visibility = CodeBtn.Visibility; OpenFolderBtn.Visibility = _projectDir != "" && Directory.Exists(_projectDir) ? Visibility.Visible : Visibility.Collapsed; ProtectBtn.Visibility = OpenFolderBtn.Visibility;
        OldCopyText.Visibility = Visibility.Collapsed;
        if (_projectDir != "" && Directory.Exists(_projectDir))
        {
            var dirCopy = _projectDir; var projCopy = p.Name;
            _ = Task.Run(() => CodeGuard.CheckBeforeWork(_b, dirCopy)).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully && t.Result.Stop && _project == projCopy)
                    Dispatcher.BeginInvoke(() => { OldCopyText.Text = $"Old copy. Newest is {t.Result.NewestFolder}, {t.Result.NewestVersion}"; OldCopyText.Visibility = Visibility.Visible; });
            });
        }
        _ = Find();
    }
    private void Brief_Click(object s, RoutedEventArgs e) => Copy(_b.ProjectContext(_project), "Brief copied. Paste it into any AI.");
    private async void LimitHandoff_Click(object s, RoutedEventArgs e)
    {
        if (_project == "") return;
        try
        {
            var proj = _project;
            var dir = _projectDir;
            var text = await Task.Run(() =>
            {
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"# 1-CLICK AI LIMIT HANDOFF: {proj}");
                if (dir != "")
                {
                    var guard = CodeGuard.CheckBeforeWork(_b, dir);
                    if (guard.Stop && !string.IsNullOrWhiteSpace(guard.NewestFolder) && Directory.Exists(guard.NewestFolder))
                        dir = guard.NewestFolder;
                }
                if (dir != "" && Directory.Exists(Path.Combine(dir, ".git")))
                {
                    static string GitOut(string d, string args)
                    {
                        try
                        {
                            var psi = new ProcessStartInfo("git", $"-C \"{d}\" {args}") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                            using var p = Process.Start(psi);
                            var o = p?.StandardOutput.ReadToEnd().Trim() ?? "";
                            p?.WaitForExit(1500);
                            return o;
                        }
                        catch { return ""; }
                    }
                    var st = GitOut(dir, "status --short");
                    var lg = GitOut(dir, "log -n 5 --oneline");
                    var br = GitOut(dir, "branch --show-current");
                    sb.AppendLine($"Repo: {dir} (branch: {(br == "" ? "unknown" : br)})");
                    if (st != "") sb.AppendLine("## Uncommitted files\n" + string.Join("\n", st.Split('\n').Take(15)));
                    if (lg != "") sb.AppendLine("## Recent commits\n" + lg);
                }
                var latest = _b.List("c.project=$p AND c.member='' AND c.title<>$l", 1, ("$p", proj), ("$l", Sections.LockedTitle)).FirstOrDefault();
                if (latest != null)
                {
                    var ho = new CodeLinks(_b).Handoff(latest);
                    if (ho.Length > 1800) ho = ho[..1800] + "\n... (trimmed for fast paste)";
                    sb.AppendLine("\n## Latest work session\n" + ho);
                }
                var ctx = _b.ProjectContext(proj);
                if (ctx.Length > 2400) ctx = ctx[..2400] + "\n... (use Pebbles search_chats for older history)";
                sb.AppendLine("\n## Decisions & project context\n" + ctx);
                return Scrubber.Clean(sb.ToString());
            });
            Copy(text, "Copied. Paste it into the other AI.");
        }
        catch (Exception x) { Log.Write(x); Say(x.Message); }
    }
    private async void PitchGen_Click(object s, RoutedEventArgs e)
    {
        if (_project == "") return;
        try
        {
            var proj = _project;
            var dir = _projectDir;
            var text = await Task.Run(() =>
            {
                if (dir != "")
                {
                    var guard = CodeGuard.CheckBeforeWork(_b, dir);
                    if (guard.Stop && !string.IsNullOrWhiteSpace(guard.NewestFolder) && Directory.Exists(guard.NewestFolder))
                        dir = guard.NewestFolder;
                }
                var j = JourneyService.Compute(_b, proj, true);
                var dossier = ProjectDossier.Build(_b, proj);
                var map = CodeMap.BuildRepoMap(_b, dir != "" ? dir : proj, "", 45);
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"# VIVA / PLACEMENT / HACKATHON PITCH: {proj}");
                sb.AppendLine($"Stats: {j.HoursWorked:0.1} h worked | {j.ActiveDays} active days | {j.Commits} commits | {j.LinesNow:N0} LOC | {j.Chats} AI sessions");
                sb.AppendLine("\n## 1. 60-Second Pitch\n- Problem & Solution: Built " + proj + $" over {j.ActiveDays} active days ({j.HoursWorked:0.1} h), backed by {j.Commits} commits and {j.LinesNow:N0} lines of code.");
                sb.AppendLine("\n## 2. Architecture & Code Structure\n" + map);
                sb.AppendLine("\n## 3. Real Engineering Evidence (Challenges, Fixes & Decisions)\n" + dossier);
                sb.AppendLine("\n## 4. Live Demo Checklist (2 Minutes)\n1. Show working app / entry point.\n2. Walk through core architecture files listed above.\n3. Highlight key technical challenge solved from Section 3.");
                return Scrubber.Clean(sb.ToString());
            });
            Copy(text, "Viva / Placement / Hackathon Pitch copied to clipboard.");
        }
        catch (Exception x) { Log.Write(x); Say(x.Message); }
    }
    private async void Dossier_Click(object s, RoutedEventArgs e) { if (_project == "") return; try { var t = await Task.Run(() => ProjectDossier.Build(_b, _project)); Copy(t, "Project dossier copied (days, tokens, files, problems solved)."); } catch (Exception x) { Log.Write(x); Say(x.Message); } }
    private async void RepoMap_Click(object s, RoutedEventArgs e) { if (_project == "") return; try { var t = await Task.Run(() => CodeMap.BuildRepoMap(_b, _project)); Copy(t, "RepoMap copied. Paste it into any AI to avoid full-codebase reads."); } catch (Exception x) { Log.Write(x); Say(x.Message); } }
    private void CodeMap_Click(object s, RoutedEventArgs e) => Try(() => { if (_projectDir == "" || !Directory.Exists(_projectDir)) return; ShowCodeMap(_projectDir, _project); });
    private bool _codeMapReady;
    /// <summary>The code of a project, on the same page where its chats are.</summary>
    public void ShowCodeMap(string dir, string name)
    {
        if (!_codeMapReady) { _codeMapReady = true; CodeMapPage.Leave += () => { CodeMapPage.Visibility = Visibility.Collapsed; Browse.Visibility = Visibility.Visible; CodeMapBtn.Focus(); }; }
        Browse.Visibility = Visibility.Collapsed; CodeMapPage.Visibility = Visibility.Visible; _ = CodeMapPage.Show(dir, name, ProjectScanner.ListProjects(_b).Where(x => x.Symbols > 0 && Directory.Exists(x.Root)).Select(x => new CodeMapPage.Place(x.Name, x.Root)));
    }
    private void OpenFolder_Click(object s, RoutedEventArgs e) => Try(() => { if (_projectDir != "" && Directory.Exists(_projectDir)) Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_projectDir}\"") { UseShellExecute = true }); });
    private void Protect_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        if (_projectDir == "" || !Directory.Exists(_projectDir)) return;
        var block = CodeGuard.ProtectBlockText();
        if (MessageBox.Show(this, $"Add or update this block in AGENTS.md, CLAUDE.md, and GEMINI.md in:\n{_projectDir}\n\n{block}", "Protect this project", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        int n = CodeGuard.ApplyProtect(_projectDir);
        Say($"Updated {n} instruction files in {Path.GetFileName(_projectDir)}.");
    });
    private void Join_Click(object s, RoutedEventArgs e) { JoinName.ItemsSource = _b.Projects().Select(p => p.Name).Where(n => n != _project && !Topics.Is(n)); JoinName.Text = _project; JoinBox.Visibility = Visibility.Visible; JoinName.Focus(); }
    private void JoinSave_Click(object s, RoutedEventArgs e) => Try(() => { var to = JoinName.Text.Trim(); if (to == "" || to == _project) return; _b.JoinProject(_project, to); Say($"{_project} is now part of {to}"); _project = to; JoinBox.Visibility = Visibility.Collapsed; LoadProjects(); var i = ProjectList.SelectedItem; ProjectList.SelectedItem = null; ProjectList.SelectedItem = i; });

    // ---- notes from AI apps ----
    private void ShowNotes() { var n = _b.Pending(); NotesList.ItemsSource = n.Take(4); NotesTitle.Text = n.Count == 1 ? "An AI wants to remember this" : $"AI apps want to remember {n.Count} things"; NotesBox.Visibility = n.Count > 0 && NavHome.IsChecked == true ? Visibility.Visible : Visibility.Collapsed; }
    private void NoteYes_Click(object s, RoutedEventArgs e) => Try(() => { _b.Approve((string)((Button)s).Tag, true); ShowNotes(); _ = Find(true); });
    private void NoteNo_Click(object s, RoutedEventArgs e) => Try(() => { _b.Approve((string)((Button)s).Tag, false); ShowNotes(); });

    // ---- reading new chats ----
    /// <param name="live">An AI app just wrote something: only chats are read, nothing else is checked.</param>
    private async Task Scan(bool tell, bool live = false)
    {
        for (int i = 0; live && _busy && i < 100; i++) await Task.Delay(300); if (_busy) return;
        if (!tell && !live && ProjectScanner.IsOnBattery() && DateTime.Now - _lastBgScan < TimeSpan.FromMinutes(6)) return;
        _busy = true; var (before, _) = _b.Totals();
        try
        {
            if (!tell) _lastBgScan = DateTime.Now;
            var im = new Importer(_b); int last = 0; im.Progress = (i, n) => { if (n > 20 && Environment.TickCount - last > 250) { last = Environment.TickCount; Dispatcher.BeginInvoke(() => Status.Text = $"Reading chats, {i * 100 / n}%"); } };
            var r = await Task.Run(() => { var x = im.Run(); _b.Warm(); return x; }); if (_shutting) return;
            if (!live) foreach (var w in await Task.Run(() => im.FromDownloads())) { WebAdded(w); tell = false; }
            if (tell || (!live && !ProjectScanner.IsOnBattery() && DateTime.Now - _lastCodeScan > TimeSpan.FromMinutes(15)))
            {
                _lastCodeScan = DateTime.Now;
                await Task.Run(() => new ProjectScanner(_b).Scan(background: !tell));
            }
            var (now, _) = _b.Totals(); Status.Text = $"{now:N0} chats\nChecked {DateTime.Now:HH:mm}";
            var sum = _b.Totals(); bool grew = r is { NewMessages: > 0 } || _seen != null && sum.ToString() != _seen; _seen = sum.ToString(); if (grew) _ = AutoSync(true); if (grew) { if (Browse.IsVisible && Search.Text == "") await Find(true); if (NavProjects.IsChecked == true) LoadProjects(); if (PrivacyView.IsVisible) LoadPrivacy(); }
            if (r is { Problems.Count: > 0 }) { foreach (var p in r.Problems) Log.Write(new IOException(p)); Say($"{r.Problems.Count} files could not be read. They will be tried again."); }
            else if (tell) Say(r == null ? "Pebbles is already reading your chats." : now > before ? $"{now - before} new chats" : "Everything is up to date");
            ShowNotes(); Learn(); _ = ResumeStory();
        }
        catch (Exception e) { Log.Write(e); Status.Text = "Could not read new chats"; Say(e.Message); }
        finally { _busy = false; if (ChatList.Items.Count == 0) _ = Find(); }
    }
    private void Rescan_Click(object s, RoutedEventArgs e) => _ = Scan(true);
    private void LoadScanRoots()
    {
        var roots = _b.Settings().CodeScanRoots;
        ScanRootsList.ItemsSource = roots.ToList();
        var projs = ProjectScanner.ListProjects(_b);
        CodeScanInfo.Text = projs.Count == 0
            ? "Pebbles scans your dev folders automatically when plugged in. Add any extra drive or project folder here."
            : $"{projs.Count} projects indexed ({projs.Sum(p => p.Files):N0} files, {projs.Sum(p => p.Symbols):N0} symbols). Add any extra folder below.";
    }
    private void AddScanRoot_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var d = new OpenFolderDialog { Title = "Choose a folder with your code projects" };
        if (d.ShowDialog(this) != true) return;
        var st = _b.Settings();
        if (!st.CodeScanRoots.Contains(d.FolderName, StringComparer.OrdinalIgnoreCase))
        {
            st.CodeScanRoots.Add(d.FolderName);
            _b.SaveSettings(st);
        }
        LoadScanRoots();
        Say("Folder added. Click 'Scan projects now' to index it.");
    });
    private void RemoveScanRoot_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        if (((Button)s).Tag is not string path) return;
        var st = _b.Settings();
        st.CodeScanRoots.RemoveAll(r => r.Equals(path, StringComparison.OrdinalIgnoreCase));
        _b.SaveSettings(st);
        LoadScanRoots();
    });
    private async void ScanCodeNow_Click(object s, RoutedEventArgs e)
    {
        ScanCodeBtn.IsEnabled = false; ScanCodeBtn.Content = "Scanning…";
        try { var r = await Task.Run(() => new ProjectScanner(_b).Scan(false)); LoadScanRoots(); Say($"Indexed {r.Projects} projects in {r.ElapsedMs} ms"); }
        catch (Exception ex) { Log.Write(ex); Say(ex.Message); }
        finally { ScanCodeBtn.IsEnabled = true; ScanCodeBtn.Content = "Scan projects now"; }
    }

    // ---- vault ----
    private async void Unlock_Click(object s, RoutedEventArgs e)
    {
        UnlockBtn.IsEnabled = false;
        try
        {
            if (await UserConsentVerifier.CheckAvailabilityAsync() != UserConsentVerifierAvailability.Available) { VaultInfo.Text = "Set a Windows PIN first. Windows Settings opens on the right page. Then press Unlock again."; Process.Start(new ProcessStartInfo("ms-settings:signinoptions") { UseShellExecute = true }); return; }
            var ok = await UserConsentVerifierInterop.RequestVerificationForWindowAsync(new WindowInteropHelper(this).Handle, "Open your Pebbles vault");
            if (ok != UserConsentVerificationResult.Verified || NavVault.IsChecked != true) return;
            LoadKeys(); VaultLocked.Visibility = Visibility.Collapsed; VaultOpen.Visibility = Visibility.Visible; VaultFind.Focus(); _lock.Stop(); _lock.Start();
        }
        catch (Exception x) { Log.Write(x); VaultInfo.Text = x.Message; }
        finally { UnlockBtn.IsEnabled = true; }
    }
    private string _vaultChip = "All";
    private record VaultChipRow(string Key, string Text, System.Windows.Media.Brush Back);
    private class ScanFileRow { public string Path { get; set; } = ""; public bool On { get; set; } = true; }
    private void LoadKeys()
    {
        if (VaultSort.Items.Count == 0)
        {
            VaultSort.ItemsSource = new[] { "Newest", "Name" }; VaultSort.SelectedIndex = 0;
            VaultCopyFmt.ItemsSource = new[] { "One per line", "NAME=value", "JSON" };
            VaultCopyFmt.SelectedIndex = _b.Settings().VaultCopyFormat switch { "env" => 1, "json" => 2, _ => 0 };
        }
        _keys = _b.Vault.All().Select(k => new KeyRow { S = k }).ToList();
        BuildVaultChips();
        FilterKeys();
    }
    private void BuildVaultChips()
    {
        var all = _keys.Select(k => k.S).ToList();
        var chips = new List<(string Key, string Label)> { ("All", $"All {all.Count}") };
        var filesCount = all.Count(s => s.IsFile);
        foreach (var g in all.GroupBy(s => string.IsNullOrEmpty(s.Service) ? "Other" : s.Service).OrderByDescending(g => g.Count()))
            chips.Add((g.Key, $"{g.Key} {g.Count()}"));
        if (filesCount > 0) chips.Add(("Files", $"Files {filesCount}"));
        var active = (System.Windows.Media.Brush)FindResource("Teal");
        var idle = (System.Windows.Media.Brush)FindResource("Side");
        VaultChips.ItemsSource = chips.Select(c => new VaultChipRow(c.Key, c.Label, c.Key == _vaultChip ? active : idle)).ToList();
    }
    private void FilterKeys()
    {
        var f = VaultFind.Text.Trim();
        IEnumerable<KeyRow> q = _keys;
        if (_vaultChip == "Files") q = q.Where(k => k.S.IsFile);
        else if (_vaultChip != "All") q = q.Where(k => k.Service.Equals(_vaultChip, StringComparison.OrdinalIgnoreCase));
        if (f != "") q = q.Where(k => $"{k.Label} {k.Service} {k.S.Project} {k.S.FileName} {k.Info}".Contains(f, StringComparison.OrdinalIgnoreCase));
        q = VaultSort.SelectedIndex == 1 ? q.OrderBy(k => k.Label, StringComparer.OrdinalIgnoreCase) : q.OrderByDescending(k => k.S.AddedAt);
        VaultList.ItemsSource = q.ToList();
    }
    private void VaultChip_Click(object s, RoutedEventArgs e) { _vaultChip = (string)((Button)s).Tag; BuildVaultChips(); FilterKeys(); }
    private void VaultSort_Changed(object s, SelectionChangedEventArgs e) { if (VaultOpen.IsVisible) FilterKeys(); }
    private void VaultFmt_Changed(object s, SelectionChangedEventArgs e)
    {
        if (!VaultOpen.IsVisible) return;
        var fmt = VaultCopyFmt.SelectedIndex switch { 1 => "env", 2 => "json", _ => "lines" };
        var x = _b.Settings(); x.VaultCopyFormat = fmt; _b.SaveSettings(x);
    }
    private void VaultSelectAll_Click(object s, RoutedEventArgs e)
    {
        bool on = VaultSelectAll.IsChecked == true;
        if (VaultList.ItemsSource is IEnumerable<KeyRow> rows)
            foreach (var r in rows) r.Selected = on && !r.S.IsFile;
    }
    private void VaultCopySelected_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var sel = _keys.Where(k => k.Selected).Select(k => k.S).ToList();
        if (sel.Count == 0) { Say("Tick one or more keys first."); return; }
        var fmt = VaultCopyFmt.SelectedIndex switch { 1 => "env", 2 => "json", _ => "lines" };
        var text = VaultService.FormatSelected(sel, fmt);
        CopySecretText(text, $"Copied {sel.Count} {(sel.Count == 1 ? "item" : "items")}. Clipboard clears in 60 seconds.");
    });
    private void VaultAddFiles_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var d = new OpenFileDialog { Multiselect = true, Filter = "Key files|*.env*;*.json;*.sh;*.txt;*.pem;*.key;*.yaml;*.yml|All files|*.*" };
        if (d.ShowDialog(this) == true) ImportVaultFiles(d.FileNames);
    });
    private void Vault_DragOver(object s, DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
    private void Vault_Drop(object s, DragEventArgs e) { if (e.Data.GetData(DataFormats.FileDrop) is string[] files) Try(() => ImportVaultFiles(files)); }
    private void ImportVaultFiles(IEnumerable<string> paths)
    {
        var (keys, files, unprot) = _b.Vault.AddFiles(paths);
        LoadKeys();
        var note = unprot.Count > 0 ? $" An unprotected copy still exists at {unprot[0]}." : "";
        Say($"Added {keys} keys and {files} files.{note}");
    }
    private void VaultFindFolder_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var d = new OpenFolderDialog { Title = "Choose a folder to scan for key files" };
        if (d.ShowDialog(this) != true) return;
        var found = VaultService.FindKeyFiles(d.FolderName);
        if (found.Count == 0) { Say("No key files found in that folder."); return; }
        VaultScanList.ItemsSource = found.Select(p => new ScanFileRow { Path = p, On = true }).ToList();
        VaultScanBox.Visibility = Visibility.Visible;
    });
    private void VaultScanAdd_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        if (VaultScanList.ItemsSource is IEnumerable<ScanFileRow> rows)
            ImportVaultFiles(rows.Where(r => r.On).Select(r => r.Path));
        VaultScanBox.Visibility = Visibility.Collapsed;
    });
    private void VaultScanClose_Click(object s, RoutedEventArgs e) => VaultScanBox.Visibility = Visibility.Collapsed;
    private void KeyService_Changed(object s, SelectionChangedEventArgs e)
    {
        if (s is ComboBox cb && cb.DataContext is KeyRow r && cb.SelectedItem is string svc && svc != r.S.Service)
        {
            _b.Vault.SetService(r.S.Id, svc);
            r.S.Service = svc;
            BuildVaultChips();
        }
    }
    private void KeySaveFile_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var r = Row(s);
        var d = new SaveFileDialog { FileName = string.IsNullOrEmpty(r.S.FileName) ? "secret.txt" : r.S.FileName };
        if (d.ShowDialog(this) == true) { File.WriteAllText(d.FileName, r.S.Value); Say($"Saved {Path.GetFileName(d.FileName)}"); }
    });
    private void LockVault() { _lock.Stop(); _keys = new(); VaultList.ItemsSource = null; VaultFind.Clear(); VaultValue.Clear(); VaultOpen.Visibility = Visibility.Collapsed; VaultLocked.Visibility = Visibility.Visible; }
    private void Lock_Click(object s, RoutedEventArgs e) => LockVault();
    private void VaultFind_Changed(object s, TextChangedEventArgs e) { if (VaultOpen.IsVisible) FilterKeys(); }
    private void VaultAdd_Click(object s, RoutedEventArgs e) => Try(() => { if (VaultValue.Password.Trim() == "") { Say("Paste the key first"); return; } _b.Vault.Add(VaultLabel.Text, VaultValue.Password); VaultLabel.Clear(); VaultValue.Clear(); LoadKeys(); Say("Key saved"); });
    private static KeyRow Row(object s) => (KeyRow)((FrameworkElement)s).DataContext;
    private void KeyShow_Click(object s, RoutedEventArgs e) => Row(s).Show = !Row(s).Show;
    private void KeyDelete_Click(object s, RoutedEventArgs e) => Try(() => { var k = Row(s); if (!k.Sure) { k.Sure = true; return; } _b.Vault.Delete(k.S.Id); LoadKeys(); Say("Key deleted from the vault"); });
    private void KeyCopy_Click(object s, RoutedEventArgs e) => Try(() => CopySecretText(Row(s).S.Value, "Copied. It is cleared from the clipboard in 60 seconds."));
    private void CopySecretText(string v, string msg)
    {
        var d = new DataObject(); d.SetText(v); // kept out of clipboard history and cloud clipboard
        foreach (var f in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" }) d.SetData(f, new MemoryStream(new byte[4]));
        Clipboard.SetDataObject(d, true); Say(msg);
        var t = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) }; t.Tick += (_, _) => { t.Stop(); try { if (Clipboard.GetText() == v) Clipboard.Clear(); } catch { } }; t.Start();
    }

    // ---- accounts ----
    private void LoadAccounts()
    {
        var d = new Accounts(_b).Data(); bool on = d.GitHubAt != null; GitHubBtn.Content = on ? "Refresh" : "Connect GitHub"; GitHubOff.Visibility = RepoBox.Visibility = NewRepoBtn.Visibility = GitHubSwitch.Visibility = on ? Visibility.Visible : Visibility.Collapsed; PickBox.Visibility = Visibility.Collapsed;
        GitHubInfo.Text = on ? $"{d.GitHub}, {d.Repos.Count(r => !r.Private)} public and {d.Repos.Count(r => r.Private)} private. Read {d.GitHubAt:d MMM, HH:mm}." : "See your repositories here, make new ones, and let your AI apps know them. Your browser opens if you need to sign in.";
        RepoList.ItemsSource = d.Repos.Select(r => new RepoRow(r)).ToList(); bool li = d.LinkedInAt != null; LinkedInOff.Visibility = li ? Visibility.Visible : Visibility.Collapsed; LinkedInBtn.Content = li ? "Open a newer file" : "Open the file";
        LinkedInInfo.Text = li ? $"{(d.Headline == "" ? "Posts only" : d.Headline)}\n{d.Posts} posts, {d.Recent} in the last 90 days{(d.LastPost is { } t ? $", latest {t:d MMM yyyy}" : "")}. Read {d.LinkedInAt:d MMM}." : "LinkedIn does not let apps read your old posts, but it gives you a file of them. Ask for the larger archive, and open the .zip here when LinkedIn emails you.";
        ReviewBox.Visibility = on || li ? Visibility.Visible : Visibility.Collapsed;
    }
    private async Task GitHub(bool tell)
    {
        GitHubBtn.IsEnabled = false; if (tell) GitHubInfo.Text = "Reading GitHub. If your browser opens, sign in.";
        try { var d = await Task.Run(() => new Accounts(_b).ReadGitHub(tell)); LoadAccounts(); if (tell) Say($"{d.Repos.Count} repositories read"); }
        catch (Exception x) { Log.Write(x); LoadAccounts(); if (tell) GitHubInfo.Text = x.Message; } finally { GitHubBtn.IsEnabled = true; }
    }
    private async void GitHub_Click(object s, RoutedEventArgs e)
    {
        _forTeam = false;
        if (Accounts.Login() == "") { GitHubBtn.IsEnabled = false; try { var k = await Task.Run(Accounts.Known); if (k.Count > 1) { ShowPick(k); return; } } catch (Exception x) { GitHubInfo.Text = x.Message; return; } finally { GitHubBtn.IsEnabled = true; } }
        await GitHub(true);
    }
    private void ShowPick(List<string> known) { PickList.ItemsSource = known; PickBox.Visibility = Visibility.Visible; }
    private async void GitHubSwitch_Click(object s, RoutedEventArgs e) { _forTeam = false; try { ShowPick((await Task.Run(Accounts.Known)).Where(x => x != Accounts.Login()).ToList()); } catch (Exception x) { Say(x.Message); } }
    private async void Pick_Click(object s, RoutedEventArgs e) => await UseAccount((string)((FrameworkElement)s).DataContext);
    private async void PickNew_Click(object s, RoutedEventArgs e)
    {
        PickBox.IsEnabled = false; GitHubInfo.Text = "Waiting for GitHub sign-in."; try { var u = await Task.Run(Accounts.SignInNew); await UseAccount(u); } catch (Exception x) { Log.Write(x); GitHubInfo.Text = x.Message; } finally { PickBox.IsEnabled = true; }
    }
    private async Task UseAccount(string user)
    {
        PickBox.IsEnabled = false; GitHubInfo.Text = "Connecting " + user; try { await Task.Run(() => new Accounts(_b).Use(user)); PickBox.Visibility = Visibility.Collapsed; if (_forTeam) { NavTeam.IsChecked = true; Say($"Using {user}. Now go on where you were."); } else await GitHub(true); } catch (Exception x) { Log.Write(x); GitHubInfo.Text = x.Message; } finally { PickBox.IsEnabled = true; }
    }
    private void GitHubOff_Click(object s, RoutedEventArgs e) => Try(() => { new Accounts(_b).Forget("GitHub"); LoadAccounts(); Say("GitHub data removed from Pebbles. Nothing changed on GitHub."); });
    private void LinkedInOff_Click(object s, RoutedEventArgs e) => Try(() => { new Accounts(_b).Forget("LinkedIn"); LoadAccounts(); Say("LinkedIn data removed from Pebbles. Nothing changed on LinkedIn."); });
    private void NewRepoForm_Click(object s, RoutedEventArgs e) { NewRepoBox.Visibility = NewRepoBox.IsVisible ? Visibility.Collapsed : Visibility.Visible; if (NewRepoBox.Visibility == Visibility.Visible) RepoNew.Focus(); }
    private async void RepoCreate_Click(object s, RoutedEventArgs e)
    {
        var (n, a, f, p) = (RepoNew.Text, RepoAbout.Text, RepoFriend.Text, RepoPrivate.IsChecked == true); RepoCreate.IsEnabled = false;
        try { var r = await Task.Run(() => new Accounts(_b).Create(n, a, p, f)); RepoNew.Clear(); RepoAbout.Clear(); RepoFriend.Clear(); RepoPrivate.IsChecked = true; NewRepoBox.Visibility = Visibility.Collapsed; LoadAccounts(); Say($"{r.Repo.Name} is ready and {(r.Repo.Private ? "private" : "public")}. {r.Note}"); }
        catch (Exception x) { Log.Write(x); Say(x.Message); } finally { RepoCreate.IsEnabled = true; }
    }
    private static RepoRow RepoOf(object s) => (RepoRow)((FrameworkElement)s).DataContext;
    private void RepoOpen_Click(object s, RoutedEventArgs e) => Try(() => { var u = RepoOf(s).R.Url; if (u.StartsWith("https://github.com/")) Process.Start(new ProcessStartInfo(u) { UseShellExecute = true }); });
    private async void RepoAct_Click(object s, RoutedEventArgs e)
    {
        var r = RepoOf(s); if (r.R.Private) { NavTeam.IsChecked = true; if (Teams.All(_b.Settings()).FirstOrDefault(t => Teams.Same(t.Repo, r.R.Url)) is { } team) { Teams.Open(_b, team.Repo); LoadTeam(); } else OpenForm(r.R.Name, r.R.Url); return; }
        if (!r.Sure) { r.Sure = true; Say("People lose access, and its stars and watchers are removed. Press again to make it private."); return; }
        try { await Task.Run(() => new Accounts(_b).MakePrivate(r.R.Full)); LoadAccounts(); Say($"{r.R.Name} is private now"); } catch (Exception x) { Log.Write(x); Say(x.Message); }
    }
    private void LinkedInGet_Click(object s, RoutedEventArgs e) => Process.Start(new ProcessStartInfo("https://www.linkedin.com/mypreferences/d/download-my-data") { UseShellExecute = true });
    private async void LinkedIn_Click(object s, RoutedEventArgs e)
    {
        var f = new OpenFileDialog { Filter = "LinkedIn file|*.zip" }; if (f.ShowDialog(this) != true) return;
        try { var d = await Task.Run(() => new Accounts(_b).ReadLinkedIn(f.FileName)); LoadAccounts(); Say($"{d.Posts} posts read"); } catch (Exception x) { Log.Write(x); Say(x.Message); }
    }
    private void Review_Click(object s, RoutedEventArgs e) => Try(() => Copy(new Accounts(_b).Review(), "Copied. Paste it into Claude, ChatGPT or any AI."));

    // ---- settings ----
    public record WebRow(string Name, string Count, string Steps, string Url) { public string Label => $"Get my data from {Name}"; }
    private void LoadWeb()
    {
        var n = _b.List().GroupBy(c => c.Source).ToDictionary(g => g.Key, g => g.Count()); string C(string s) => n.TryGetValue(s, out var x) ? $" {x:N0} {(x == 1 ? "chat" : "chats")} here" : "";
        WebList.ItemsSource = new List<WebRow>
        {
            new("ChatGPT", C("ChatGPT"), "Next to Export data press Export and confirm. The link comes by email or text, sometimes after days, and works for 24 hours.", "https://chatgpt.com/#settings/DataControls"),
            new("Claude", C("Claude.ai"), "Press Export data. The link comes by email and works for 24 hours.", "https://claude.ai/settings/data-privacy-controls"),
            new("Gemini", C("Gemini"), "Tick My Activity. Under All activity data keep only Gemini Apps. Then create the export as .zip. Your pictures and videos come along; Pebbles reads only the chats, and you need only the .zip that has them.", "https://takeout.google.com/settings/takeout/custom/my_activity")
        };
    }
    private void WebGet_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var r = (WebRow)((FrameworkElement)s).DataContext; var x = _b.Settings(); x.WebSince = DateTime.Now; _b.SaveSettings(x);
        Process.Start(new ProcessStartInfo(r.Url) { UseShellExecute = true }); Say($"Download the {r.Name} file when it is ready. Pebbles then adds it by itself.");
    });
    private void LoadExports() { var l = new Importer(_b).ExportFiles(); ExportList.ItemsSource = l; ExportBox.Visibility = l.Count > 0 ? Visibility.Visible : Visibility.Collapsed; }
    private void Web_DragOver(object s, DragEventArgs e) { e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; }
    private async void Web_Drop(object s, DragEventArgs e) { e.Handled = true; if (e.Data.GetData(DataFormats.FileDrop) is string[] l) foreach (var f in l) await ReadExport(f); }
    private async void WebFind_Click(object s, RoutedEventArgs e)
    {
        WebFind.IsEnabled = false; Status.Text = "Looking in Downloads";
        try { var l = await Task.Run(() => new Importer(_b).FromDownloads(true)); foreach (var w in l) WebAdded(w); LoadExports(); if (l.Count == 0) Say(ExportBox.IsVisible ? "Nothing new in Downloads" : "No ChatGPT, Claude or Gemini file in Downloads"); Status.Text = $"{_b.Totals().Chats:N0} chats"; }
        catch (Exception x) { Log.Write(x); Status.Text = "Could not read Downloads"; Say(x.Message); } finally { WebFind.IsEnabled = true; }
    }
    private async void ExportSlim_Click(object s, RoutedEventArgs e)
    {
        var b = (Button)s; var f = (Importer.ExportFile)b.DataContext; b.IsEnabled = false; Status.Text = "Saving only the chats";
        try { var to = await Task.Run(() => new Importer(_b).Slim(f.Path)); LoadExports(); Say($"Saved {System.IO.Path.GetFileName(to)}. Now you can delete the large file."); } catch (Exception x) { Log.Write(x); Say(x.Message); }
        finally { b.IsEnabled = true; Status.Text = $"{_b.Totals().Chats:N0} chats"; }
    }
    private void ExportBin_Click(object s, RoutedEventArgs e)
    {
        var f = (Importer.ExportFile)((FrameworkElement)s).DataContext; if (MessageBox.Show(this, $"Move {f.Name} to the Recycle Bin?\n\nIts chats stay in Pebbles. Pictures and other files in it are not in Pebbles.", "Pebbles", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) != MessageBoxResult.OK) return;
        try { new Importer(_b).Bin(f.Path); LoadExports(); if (!System.IO.File.Exists(f.Path)) Say("Moved to the Recycle Bin"); } catch (OperationCanceledException) { } catch (Exception x) { Log.Write(x); Say(x.Message); }
    }
    private async void WebOpen_Click(object s, RoutedEventArgs e)
    {
        var f = new OpenFileDialog { Filter = "ChatGPT, Claude or Gemini file|*.zip;*.json;*.html" }; if (f.ShowDialog(this) == true) await ReadExport(f.FileName);
    }
    private async Task ReadExport(string path)
    {
        WebOpen.IsEnabled = false; Status.Text = "Reading the file";
        try { WebAdded(await Task.Run(() => new Importer(_b).ReadWeb(path))); Status.Text = $"{_b.Totals().Chats:N0} chats"; } catch (Exception x) { Log.Write(x); Status.Text = "The file was not added"; Say(x.Message); }
        finally { WebOpen.IsEnabled = true; }
    }
    private void WebAdded(Importer.Web w) { LoadWeb(); LoadExports(); if (Browse.IsVisible && Search.Text == "") _ = Find(true); if (NavProjects.IsChecked == true) LoadProjects(); Say(w.NewMessages == 0 ? $"{w.Source}: nothing new in this file" : $"{w.Chats:N0} {w.Source} chats added. Under Settings, Website chats, you can delete the file."); }
    private void LoadAppsList()
    {
        var acc = Access.Load();
        var rows = Connect.Apps().Where(a => a.Installed || a.Connected || !Connect.Apps().Any(x => x.Installed)).Select(a => new AppRow(a, acc.ContainsKey(a.Name))).ToList();
        foreach (var k in acc.Keys.OrderBy(x => x))
            if (!rows.Any(r => r.Name.Equals(k, StringComparison.OrdinalIgnoreCase)))
                rows.Add(new AppRow(new Connect.App(k, "", ""), true));
        AppsList.ItemsSource = rows;
    }
    private void Connect_Click(object s, RoutedEventArgs e) => Try(() => { var a = ((AppRow)((FrameworkElement)s).DataContext).App; Services.Connect.Add(a); LoadAppsList(); Say($"{a.Name} is connected. Restart it to use Pebbles."); });
    private void DisconnectApp_Click(object s, RoutedEventArgs e) => Try(() => { var r = (AppRow)((FrameworkElement)s).DataContext; Access.Remove(r.Name); LoadAppsList(); Say($"{r.Name} disconnected."); });
    private void CopyConfig_Click(object s, RoutedEventArgs e) => Copy(Services.Connect.Manual(), "Setup text copied. Paste it into the app's MCP settings.");
    private void AdvancedTools_Click(object s, RoutedEventArgs e) => Try(() => { var x = _b.Settings(); x.AdvancedMcpTools = AdvancedToolsBox.IsChecked == true; _b.SaveSettings(x); Say(x.AdvancedMcpTools ? "Advanced MCP tools enabled. Restart connected AI apps." : "Advanced MCP tools hidden."); });
    private void SaveMe_Click(object s, RoutedEventArgs e) => Try(() => { _b.SaveMe(Me.Text); Say("Saved"); });
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private static bool StartsWithWindows() { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("Pebbles") != null; }
    private void AutoStart_Click(object s, RoutedEventArgs e) => Try(() => { using var k = Registry.CurrentUser.CreateSubKey(RunKey); if (AutoStart.IsChecked == true) k.SetValue("Pebbles", $"\"{Services.Connect.Exe}\" --background"); else k.DeleteValue("Pebbles", false); });
    private void IdleCleanup_Click(object s, RoutedEventArgs e) => Try(() => { var x = _b.Settings(); x.IdleCleanup = IdleCleanupBox.IsChecked == true; _b.SaveSettings(x); Say(x.IdleCleanup ? "Quiet idle clean-up is on." : "Quiet idle clean-up is off."); });
    private void RestoreBackup_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        if (MessageBox.Show(this, "Restore your database from the newest automatic backup? Your current database will be backed up first.", "Restore a backup", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _b.BackupDb();
        var name = _b.RestoreLatestBackup();
        Say($"Restored from {name}.");
        LoadProjects(); _ = Find(true);
    });
    private void AddFile_Click(object s, RoutedEventArgs e) => Try(() => { var d = new OpenFileDialog { Filter = "Text files|*.md;*.txt" }; if (d.ShowDialog(this) != true) return; if (new FileInfo(d.FileName).Length > 5_000_000) { Say("This file is too large. The limit is 5 MB."); return; } var to = AppPaths.File("notes"); Directory.CreateDirectory(to); File.Copy(d.FileName, Path.Combine(to, Path.GetFileNameWithoutExtension(d.FileName) + ".md"), true); _ = Scan(true); });
    private void Folder_Click(object s, RoutedEventArgs e) => Process.Start(new ProcessStartInfo(AppPaths.Data) { UseShellExecute = true });
}
