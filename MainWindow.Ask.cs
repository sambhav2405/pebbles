using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pebbles.Models;
using Pebbles.Services;

namespace Pebbles;

public record SourceRow(int N, Chat Chat, DateTime At, string Why = "", int Sure = 0) { public string Line => $"{(N > 0 ? N + "  " : "")}{Chat.Title} · {Chat.Project} · {Chat.From} · {At:d MMM yyyy}{(Why != "" ? $" · {Why}" : "")}{(Sure > 0 ? $" ({Sure}%)" : "")}"; }
public class AskRow : INotifyPropertyChanged
{
    public string Q { get; init; } = ""; public string A { get; private set; } = ""; public string State { get; private set; } = "Looking in your chats"; public string From { get; private set; } = ""; public List<SourceRow> Sources { get; private set; } = new(); public bool IsWrite { get; private set; }
    public Visibility ASeen => A == "" ? Visibility.Collapsed : Visibility.Visible; public Visibility StateSeen => State == "" ? Visibility.Collapsed : Visibility.Visible; public Visibility FromSeen => From == "" ? Visibility.Collapsed : Visibility.Visible; public Visibility WriteSeen => IsWrite && A != "" ? Visibility.Visible : Visibility.Collapsed;
    public event PropertyChangedEventHandler? PropertyChanged;
    public void Set(string? a = null, string? state = null, string? from = null, List<SourceRow>? sources = null, bool? isWrite = null) { A = a ?? A; State = state ?? State; From = from ?? From; Sources = sources ?? Sources; IsWrite = isWrite ?? IsWrite; PropertyChanged?.Invoke(this, new(null)); }
}
public record StoryRow(string Head, string Sub, string Text, string Day) { public Visibility HeadSeen => Head == "" ? Visibility.Collapsed : Visibility.Visible; public Visibility SubSeen => Sub == "" ? Visibility.Collapsed : Visibility.Visible; }

/// <summary>Questions to the own chats, the picture Pebbles has of the person, and the notice of a new version.</summary>
public partial class MainWindow
{
    // ---- questions ----
    private readonly ObservableCollection<AskRow> _asked = new(); private CancellationTokenSource? _asking;
    private long _mindAt = -120_000;
    private string _askSessionId = Guid.NewGuid().ToString("n");
    private bool _micRecording; private string _micWav = "";
    [DllImport("winmm.dll", CharSet = CharSet.Unicode)] private static extern int mciSendString(string cmd, StringBuilder? ret, int retLen, IntPtr cb);
    private void LoadAsk()
    {
        AskList.ItemsSource ??= _asked; var ai = _b.Settings().LocalAi; AskInfo.Text = ai != "" && LocalAi.Ready(ai) ? $"Answered by {LocalAi.Name(ai)} on this PC. It can be wrong, so check the chats it names." : "Without a local AI you see the chats that fit. Choose one in Settings to get written answers."; AskOwn.IsChecked = _b.Settings().AskPersonal; AskBox.Focus(); var mind = new Services.Ask(_b.Settings().AskPersonal ? _b.For(Sections.All) : _b); if (Environment.TickCount64 - _mindAt > 120_000) { _mindAt = Environment.TickCount64; _ = Task.Run(() => mind.Ready(ai)); } ShowHoldings(); ShowSetup(); _ = Task.Run(() => { _b.Warm(); MeaningHost.Warm(_b); }); // the first question must not wait
    }
    private async void AskOwn_Click(object s, RoutedEventArgs e)
    {
        bool on = AskOwn.IsChecked == true; AskOwn.IsChecked = !on; if (on && !await VerifyOwner("Let your own questions use personal chats")) return;
        Try(() => { var x = _b.Settings(); x.AskPersonal = on; _b.SaveSettings(x); AskOwn.IsChecked = on; Say(on ? "Your questions here now use personal chats too. AI apps still cannot see them." : "Personal chats stay out of your questions"); });
    }
    private void AskBox_Changed(object s, TextChangedEventArgs e) => Ahead();
    private void Ahead() { AskHint.Visibility = AskBox.Text == "" ? Visibility.Visible : Visibility.Collapsed; if (AskBox.Text.Length == 1) LocalAi.Ahead(_b.Settings().LocalAi); }
    private void AskBox_Key(object s, KeyEventArgs e) { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.None) { e.Handled = true; if (_asking == null) _ = Asking(AskBox.Text); } }
    private void Ask_Click(object s, RoutedEventArgs e) { if (_asking != null) _asking.Cancel(); else _ = Asking(AskBox.Text); }
    // ---- everything Ask needs, with one press ----
    private CancellationTokenSource? _setup; private string _setupSay = "";
    private static LocalAi.Choice? Fits => LocalAi.Models.FirstOrDefault(m => m.Id == LocalAi.BestHere);
    private void ShowSetup()
    {
        if (_setup != null) return; var set = _b.Settings().LocalAi; bool ai = Fits != null && (set == "" || !LocalAi.Ready(set)), find = !Meaning.Ready; SetupBox.Visibility = ai || find ? Visibility.Visible : Visibility.Collapsed; if (!ai && !find) return;
        double gb = (ai ? LocalAi.Missing(Fits) / 1e9 : 0) + (find ? Meaning.Megabytes / 1000.0 : 0); SetupBtn.Content = gb < 0.01 ? "Turn on written answers" : ai ? $"Set up answers, {gb:0.0} GB" : $"Find by meaning too, {Meaning.Megabytes} MB";
        SetupInfo.Text = _setupSay != "" ? _setupSay : ai ? "For written answers Pebbles gets a free AI that fits this PC, once. After that it works without internet, and your chats never leave this PC." : "A small free model finds chats about the same thing even when the words differ. It runs on this PC.";
    }
    private async void Setup_Click(object s, RoutedEventArgs e)
    {
        if (_setup != null) { _setup.Cancel(); return; } if (_getting != null || _fetching != null) { Say("A download is already running in Settings."); return; }
        var stop = _setup = new(); _setupSay = ""; SetupBtn.Content = "Stop"; SetupInfo.Text = "Starting the download."; void At(string what, int p) => Dispatcher.BeginInvoke(() => { if (_setup == stop) SetupInfo.Text = $"Getting {what}, {p}%. You can keep working."; }); bool ai = false;
        try
        {
            if (!Meaning.Ready) { _getting = stop; await Task.Run(() => Meaning.Download(p => At("the search model", p), stop.Token)); _getting = null; ShowMeaning(); Learn(); }
            var set = _b.Settings().LocalAi; if (Fits is { } c && (set == "" || !LocalAi.Ready(set))) { _fetching = stop; _fetchId = c.Id; await Task.Run(() => LocalAi.Download(c, p => At(c.Name, p), stop.Token)); _fetching = null; ai = true; Choose(c.Id); }
        }
        catch (OperationCanceledException) { _setupSay = "Stopped. Press the button again and it goes on from there."; }
        catch (Exception x) { Log.Write(x); _setupSay = x is LocalAi.Problem or InvalidDataException ? x.Message : "The download did not finish. Check the internet connection and press the button again."; }
        finally { if (_getting == stop) _getting = null; if (_fetching == stop) _fetching = null; _setup = null; stop.Dispose(); if (!_shutting) { ShowSetup(); ShowMeaning(); if (ai) { LoadAsk(); Say("Ready. Ask your first question."); } } }
    }
    private void HaveMore_Click(object s, RoutedEventArgs e) { bool show = HavePane.Visibility != Visibility.Visible; HavePane.Visibility = show ? Visibility.Visible : Visibility.Collapsed; HaveBtn.Content = show ? "Hide data" : "What Pebbles has"; if (show) ShowHoldings(); }
    private async void ShowHoldings()
    {
        try { var l = await Task.Run(() => Holdings.All(_b)); HaveList.ItemsSource = l; HaveBtn.Visibility = l.Count > 0 ? Visibility.Visible : Visibility.Collapsed; if (l.Count > 0) HaveInfo.Text = $"{l.Sum(x => x.Chats):N0} chats from {l.Min(x => x.From):d MMM yyyy} to {(l.Max(x => x.To).Date == DateTime.Today ? "today" : l.Max(x => x.To).ToString("d MMM yyyy"))}"; }
        catch (Exception x) { Log.Write(x); }
    }
    private void AskSample_Click(object s, RoutedEventArgs e) => _ = Asking((string)((Button)s).Content);
    private void AskNew_Click(object s, RoutedEventArgs e) { _asking?.Cancel(); _asked.Clear(); _askSessionId = Guid.NewGuid().ToString("n"); AskEmpty.Visibility = Visibility.Visible; AskNew.Visibility = Visibility.Collapsed; AskHistoryPane.Visibility = Visibility.Collapsed; AskBox.Focus(); }
    private void AskHistory_Click(object s, RoutedEventArgs e)
    {
        bool show = AskHistoryPane.Visibility != Visibility.Visible;
        AskHistoryPane.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (show) RefreshAskHistory();
    }
    private void RefreshAskHistory()
    {
        var items = _b.ListAskSessions();
        AskHistoryList.ItemsSource = items;
        AskHistoryEmpty.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }
    private void AskHistoryOpen_Click(object s, RoutedEventArgs e)
    {
        if (((FrameworkElement)s).Tag is not string id) return;
        _asking?.Cancel();
        var turns = _b.LoadAskSession(id);
        if (turns.Count == 0) return;
        _askSessionId = id;
        _asked.Clear();
        foreach (var t in turns)
        {
            var row = new AskRow { Q = t.Q };
            var srcs = t.Sources.Select((x, i) => new SourceRow(i + 1, new Chat { Id = x.Id, Source = x.From, Title = x.Title, Project = x.Project, Started = x.At, Updated = x.At }, x.At, x.Why, x.Sure)).ToList();
            row.Set(a: t.A, state: "", from: t.From, sources: srcs, isWrite: t.IsWrite);
            _asked.Add(row);
        }
        AskEmpty.Visibility = Visibility.Collapsed;
        AskNew.Visibility = Visibility.Visible;
        AskHistoryPane.Visibility = Visibility.Collapsed;
        AskScroll.UpdateLayout(); AskScroll.ScrollToEnd(); AskBox.Focus();
    }
    private void AskHistoryDelete_Click(object s, RoutedEventArgs e)
    {
        if (((FrameworkElement)s).Tag is not string id) return;
        _b.DeleteAskSession(id);
        if (_askSessionId == id) AskNew_Click(s, e);
        RefreshAskHistory();
    }
    private void SaveCurrentAskSession()
    {
        var saved = _asked.Where(x => x.A != "").Select(x => new Brain.AskSavedTurn(
            x.Q, x.A, x.From, x.IsWrite,
            x.Sources.Select(sr => new Brain.AskSavedSource(sr.Chat.Id, sr.Chat.Title, sr.Chat.Project, sr.Chat.From, sr.At, sr.Why, sr.Sure)).ToList()
        )).ToList();
        if (saved.Count > 0) _b.SaveAskSession(_askSessionId, saved[0].Q, saved);
    }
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
                AskMicBtn.Content = "Stop mic";
                AskInfo.Text = "Listening... press Stop mic when finished.";
            }
            catch (Exception x) { Log.Write(x); Say("Could not start microphone."); }
            return;
        }
        _micRecording = false;
        AskMicBtn.Content = "Transcribing"; AskMicBtn.IsEnabled = false;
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
            AskMicBtn.Content = "Mic"; AskMicBtn.IsEnabled = true; LoadAsk();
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
    private void AskSource_Click(object s, RoutedEventArgs e) { var c = ((SourceRow)((FrameworkElement)s).DataContext).Chat; NavHome.IsChecked = true; Read(c); }
    private void AskCopyWrite_Click(object s, RoutedEventArgs e) { if (((FrameworkElement)s).DataContext is AskRow r && r.A != "") Copy(r.A, "Copied"); }
    private void AskChangeWrite_Click(object s, RoutedEventArgs e) { AskBox.Text = "Make it more detailed: "; AskBox.Focus(); AskBox.CaretIndex = AskBox.Text.Length; }
    private void AskSavePdf_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        if (((FrameworkElement)s).DataContext is not AskRow r || r.A == "") return;
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "Pebbles_Document.pdf", Filter = "PDF file|*.pdf" };
        if (dlg.ShowDialog() != true) return;
        int pages = PdfWriter.FromMarkdown(r.A, dlg.FileName);
        Say($"Saved {pages} {(pages == 1 ? "page" : "pages")} to {Path.GetFileName(dlg.FileName)}");
    });
    private async Task Asking(string q)
    {
        q = q.Trim(); if (q == "" || _asking != null) return; var stop = _asking = new(); AskBox.Clear(); AskEmpty.Visibility = Visibility.Collapsed; AskNew.Visibility = Visibility.Visible; AskBtn.Content = "Stop";
        var before = _asked.Where(x => x.A != "").Select(x => new Services.Ask.Turn(x.Q, x.A)).ToList(); var row = new AskRow { Q = q }; _asked.Add(row); AskScroll.UpdateLayout(); AskScroll.ScrollToEnd();
        try
        {
            var set = _b.Settings(); var ask = new Services.Ask(set.AskPersonal ? _b.For(Sections.All) : _b); bool smart = set.LocalAi != "" && LocalAi.Ready(set.LocalAi);
            // what Pebbles has is counted, not guessed
            if (await Task.Run(() => Holdings.Reply(_b, q)) is { } counted) { row.Set(a: counted, state: "", from: "Counted on this PC, not written by an AI"); return; }
            if (ask.ClassifyWrite(q, before) is { } writeIntent)
            {
                row.Set(state: "Writing from your profile and projects", isWrite: true); long lastW = 0;
                var (written, missingNote) = await Task.Run(() => ask.Write(smart ? set.LocalAi : "", q, writeIntent, before, t => { if (Environment.TickCount64 - lastW < 60) return; lastW = Environment.TickCount64; Dispatcher.BeginInvoke(() => { if (_asking == stop) row.Set(a: t, state: ""); }); }, stop.Token), stop.Token);
                row.Set(a: written, state: "", from: missingNote ?? "Written from your profile and all real projects", isWrite: true);
                return;
            }
            var (src, chats, facts, plan) = await Task.Run(() => ask.Look(smart ? set.LocalAi : "", q, before, stop.Token), stop.Token);
            // the chats are there at once, the written answer follows
            var rows = chats.Take(4).Select((c, idx) => new SourceRow(0, c, c.Updated, c.Snippet.StartsWith("Similar:") ? "similar meaning" : "matched words", Math.Max(55, 95 - idx * 8))).ToList(); row.Set(from: rows.Count > 0 ? "Chats that fit" : "", sources: rows); var ai = _b.Settings().LocalAi;
            if (src.Count == 0 && facts == "" && plan?.General != true) { row.Set(state: "Nothing in your chats fits this. Try other words."); return; }
            if (ai == "" || !LocalAi.Ready(ai)) { row.Set(state: rows.Count > 0 ? "These chats fit your question." : "Nothing in your chats fits this. Try other words."); return; }
            row.Set(state: "Reading what fits"); long last = 0;
            var a = await Task.Run(() => ask.Answer(ai, q, before, src, facts, t => { if (Environment.TickCount64 - last < 60) return; last = Environment.TickCount64; Dispatcher.BeginInvoke(() => { if (_asking != stop) return; bool end = AskScroll.VerticalOffset >= AskScroll.ScrollableHeight - 40; row.Set(a: t, state: ""); if (end) AskScroll.ScrollToEnd(); }); }, stop.Token, () => Dispatcher.BeginInvoke(() => { if (_asking == stop) row.Set(state: "Another program is using the graphics card, so the processor answers. This can take a minute."); }), plan?.Self == true));
            var used = Regex.Matches(a, @"\[(\d{1,2})(?:, ?(\d{1,2}))*\]").SelectMany(m => Regex.Matches(m.Value, @"\d+")).Select(m => int.Parse(m.Value)).Distinct().ToList(); var from = src.Where(x => used.Contains(x.N)).DistinctBy(x => x.Chat.Id).Take(6).Select((x, idx) => new SourceRow(x.N, x.Chat, x.At, "used in answer", Math.Max(65, 97 - idx * 5))).ToList();
            row.Set(a: a, state: a == "" ? "The local AI gave no answer. These chats fit your question." : "", from: from.Count > 0 ? "Taken from" : plan?.General == true ? "Not from your chats. The local AI knows this by itself, so check it." : row.From, sources: from.Count > 0 ? from : plan?.General == true ? new() : row.Sources);
        }
        catch (OperationCanceledException) { row.Set(state: "Stopped."); }
        catch (Exception x) { Log.Write(x); row.Set(state: x is LocalAi.Problem ? x.Message : "The local AI could not answer. Details are in pebbles.log."); }
        finally { SaveCurrentAskSession(); _asking = null; stop.Dispose(); if (!_shutting) { AskBtn.Content = "Ask"; if (AskView.IsVisible) { AskScroll.UpdateLayout(); AskScroll.ScrollToEnd(); AskBox.Focus(); } } }
    }

    // ---- what Pebbles has learned ----
    private bool _storyOpen; private CancellationTokenSource? _story; private string _storySay = "";
    private void LoadAbout() { Me.Text = _b.Me(); LoadAi(); ShowStory(); }
    private void AboutTab_Checked(object s, RoutedEventArgs e) { if (WritePane == null) return; KnowPane.Visibility = s == AbTabKnow ? Visibility.Visible : Visibility.Collapsed; OwnPane.Visibility = s == AbTabOwn ? Visibility.Visible : Visibility.Collapsed; WritePane.Visibility = s == AbTabWrite ? Visibility.Visible : Visibility.Collapsed; }
    private async void ShowStory()
    {
        try
        {
            bool open = _storyOpen; var (lines, left) = await Task.Run(() => { var y = new Story(_b); return (y.Lines(open ? Sections.All : Sections.All.Where(x => x != Sections.Personal).ToList()), y.Left()); }); if (open != _storyOpen) return;
            var rows = new List<StoryRow>(); foreach (var g in lines.GroupBy(x => x.Part).OrderBy(g => g.Key switch { "professional" => 0, "study" => 1, "personal" => 2, _ => 3 }))
            {
                bool head = true; foreach (var p in g.GroupBy(x => x.Project)) { bool sub = p.Key != ""; foreach (var x in p) { rows.Add(new(head ? g.Key switch { "professional" => "Work", "study" => "Study", "personal" => "Personal", _ => "Projects and technical" } : "", sub ? p.Key : "", x.Text, DateTime.TryParse(x.Day, out var d) ? d.ToString("d MMM yyyy") : "")); head = sub = false; } }
            }
            StoryList.ItemsSource = rows; var ai = _b.Settings().LocalAi; bool ready = ai != "" && LocalAi.Ready(ai); StoryBtn.IsEnabled = _story != null || ready && left > 0; StoryUnlock.Content = _storyOpen ? "Hide personal" : "Show personal"; StoryNone.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            StoryNone.Text = !ready ? "Choose a local AI in Settings. It reads your chats on this PC and writes here what matters about you." : left > 0 ? "The local AI has noted facts from your chats. Press Update now to join them into one picture of you." : "Nothing here yet. The local AI fills this page while it reads your chats.";
            if (_story == null) StoryInfo.Text = _storySay != "" ? _storySay : rows.Count == 0 ? "" : left == 0 ? $"{rows.Count:N0} things, joined from all your chats. Newer facts replace older ones." : $"{rows.Count:N0} things. {left:N0} new facts are waiting to be joined.";
        }
        catch (Exception e) { Log.Write(e); Say(e.Message); }
    }
    private async void StoryUnlock_Click(object s, RoutedEventArgs e) { try { if (!_storyOpen && !await VerifyOwner("Show what is personal")) return; _storyOpen = !_storyOpen; ShowStory(); } catch (Exception x) { Log.Write(x); Say(x.Message); } }
    private void Story_Click(object s, RoutedEventArgs e) { if (_story != null) { _story.Cancel(); Try(() => new Story(_b).Halted = true); } else _ = BuildStory(true); }
    private bool _resumed;
    /// <summary>Goes on where it was when Pebbles was closed.</summary>
    private async Task ResumeStory()
    {
        if (_resumed || _shutting) return; _resumed = true;
        try { if (!ProjectScanner.IsOnBattery() && _refining == null && await Task.Run(() => new Story(_b) is var y && !y.Halted && y.Left() >= 30)) await BuildStory(false); } catch (Exception x) { Log.Write(x); }
    }
    private async Task BuildStory(bool asked)
    {
        var ai = _b.Settings().LocalAi; if (_story != null || _shutting || ai == "" || !LocalAi.Ready(ai)) return; var stop = _story = new(); _storySay = ""; Try(() => new Story(_b).Halted = false); StoryBtn.Content = "Stop"; StoryBtn.IsEnabled = true; if (asked) StoryInfo.Text = "Starting the local AI.";
        try
        {
            int shown = -1; for (int again = 0; ; again++) try
            {
                await Task.Run(() => new Story(_b).Build(ai, (percent, i, left) => Dispatcher.BeginInvoke(() =>
                {
                    if (_story != stop) return; StoryInfo.Text = $"Making one profile from all your chats, {percent}% done{(left > TimeSpan.Zero ? $", about {(left.TotalMinutes < 90 ? $"{Math.Max(1, left.TotalMinutes):0} min" : $"{left.TotalHours:0.0} hours")} left" : "")}. Later only new things are added. You can keep working or close Pebbles, it goes on from here.";
                    if (i != shown && i > 0 && AboutView.IsVisible) { shown = i; ShowStory(); }
                }), () => !_shutting, stop.Token)); break;
            }
            catch (Exception x) when (x is System.Net.Http.HttpRequestException or IOException && again < 40) { Log.Write(x); await Task.Delay(10_000, stop.Token); } // the engine ended, for example because a game needed the card
        }
        catch (OperationCanceledException) { _storySay = "Stopped. What is done is saved."; } catch (Exception x) { Log.Write(x); _storySay = x is LocalAi.Problem ? x.Message : "The local AI stopped. What is done is saved."; }
        finally { _story = null; if (!_shutting) { StoryBtn.Content = "Update now"; ShowStory(); } }
    }

    // ---- a new version ----
    private bool _looking, _updating;
    private string _autoAttempted = "";
    private CancellationTokenSource? _autoUpdate;

    private async Task LookForNew()
    {
        if (_looking || _shutting || AppPaths.Packaged) return;
        var settings = _b.Settings();
        if (!settings.TellUpdates && !(settings.AutoInstallUpdates && Updates.CanInstall)) return;
        _looking = true;
        try
        {
            var now = DateTime.Now;
            if (settings.UpdateAt is not { } checkedAt || checkedAt > now || now - checkedAt >= TimeSpan.FromHours(24))
            {
                var version = await Updates.Newer();
                if (_shutting) return;
                settings = _b.Settings();
                settings.UpdateAt = now;
                if (version != null) settings.UpdateNew = version;
                _b.SaveSettings(settings);
            }
            ShowNew();
            if (Updates.CanInstall && settings.AutoInstallUpdates && IsNewVersion(settings.UpdateNew) && _autoAttempted != settings.UpdateNew)
                await InstallUpdate(settings.UpdateNew, automatic: true);
        }
        catch (Exception error) { Log.Write(error); }
        finally { _looking = false; }
    }

    private static bool IsNewVersion(string version) => Version.TryParse(version, out var parsed) &&
        parsed > new Version(Updates.Now.Major, Updates.Now.Minor, Updates.Now.Build);

    private void ShowNew()
    {
        if (_updating) return;
        var s = _b.Settings();
        NewGet.Content = Updates.CanInstall ? "Update" : "Download";
        NewText.Text = $"Pebbles {s.UpdateNew} is available on GitHub.";
        NewBox.Visibility = !AppPaths.Packaged && s.TellUpdates && s.UpdateNew != s.UpdateHidden && IsNewVersion(s.UpdateNew)
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ReleaseNotes_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        var release = _b.Settings().UpdateNew;
        var url = IsNewVersion(release) && Version.TryParse(release, out var version)
            ? $"https://github.com/sambhav2405/pebbles/releases/tag/v{version}" : Updates.Page;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    });

    private async void NewGet_Click(object sender, RoutedEventArgs e)
    {
        if (!Updates.CanInstall) { ReleaseNotes_Click(sender, e); return; }
        await InstallUpdate(_b.Settings().UpdateNew, automatic: false);
    }

    private async Task InstallUpdate(string version, bool automatic)
    {
        if (_updating || _shutting) return;
        _updating = true;
        using var stop = new CancellationTokenSource();
        if (automatic) { _autoAttempted = version; _autoUpdate = stop; }
        NewBox.Visibility = Visibility.Visible;
        NewGet.IsEnabled = NewLater.IsEnabled = false;
        NewText.Text = $"Downloading Pebbles {version}…";
        try
        {
            IProgress<int> progress = new Progress<int>(percent =>
            {
                if (_updating && !stop.IsCancellationRequested) NewText.Text = $"Downloading Pebbles {version}, {percent}%";
            });
            var file = await Task.Run(() => Updates.Get(version, progress.Report, stop.Token));
            if (_shutting || stop.IsCancellationRequested || automatic && !_b.Settings().AutoInstallUpdates) return;
            Updates.Run(file);
            _shutting = true;
            Application.Current.Shutdown();
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        catch (Exception error)
        {
            Log.Write(error);
            NewText.Text = error is UpdateProblem ? error.Message : "Update could not start. Open Release notes to download it.";
        }
        finally
        {
            _updating = false;
            _autoUpdate = null;
            NewGet.IsEnabled = NewLater.IsEnabled = true;
            if (stop.IsCancellationRequested) ShowNew();
        }
    }

    private void AutoUpdate_Click(object sender, RoutedEventArgs e) => Try(() =>
    {
        var settings = _b.Settings();
        settings.AutoInstallUpdates = Updates.CanInstall && AutoUpdate.IsChecked == true;
        _b.SaveSettings(settings);
        if (!settings.AutoInstallUpdates) _autoUpdate?.Cancel();
        else { _autoAttempted = ""; _ = LookForNew(); }
    });

    private async void Look_Click(object s, RoutedEventArgs e)
    {
        LookBtn.IsEnabled = false; LookText.Text = "Looking";
        try
        {
            var v = await Updates.Newer(); var x = _b.Settings(); x.UpdateAt = DateTime.Now; if (v != null) { x.UpdateNew = v; x.UpdateHidden = ""; } _b.SaveSettings(x); ShowNew();
            LookText.Text = v != null ? $"Pebbles {v} is here. Use the update banner or the GitHub release page." : Updates.Reached ? "You have the newest version." : "GitHub could not be reached. Try again later.";
        }
        catch (Exception x) { Log.Write(x); LookText.Text = x.Message; } finally { LookBtn.IsEnabled = true; }
    }
    /// <summary>Opens an empty report. Nothing of the answer is put in, because the page is public.</summary>
    private void Report_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        if (MessageBox.Show(this, "A public page on GitHub opens in your browser. Say what was wrong or offensive in the AI's text, in your own words.\n\nPebbles sends nothing by itself. Leave out private details.", "Report a problem", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        Process.Start(new ProcessStartInfo("https://github.com/sambhav2405/pebbles/issues/new?title=Problem%20with%20an%20AI%20text&body=What%20was%20wrong%3F%20Please%20leave%20out%20private%20details.%0A%0A") { UseShellExecute = true });
    });
    private void NewLater_Click(object s, RoutedEventArgs e) => Try(() => { var x = _b.Settings(); x.UpdateHidden = x.UpdateNew; _b.SaveSettings(x); ShowNew(); });
    private void TellNew_Click(object s, RoutedEventArgs e) => Try(() => { var x = _b.Settings(); x.TellUpdates = TellNew.IsChecked == true; _b.SaveSettings(x); ShowNew(); if (x.TellUpdates) _ = LookForNew(); });
}
