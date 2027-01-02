using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Pebbles.Models;
using Pebbles.Services;

namespace Pebbles;

/// <summary>The Team page: a list of shared projects on the left, one of them on the right.</summary>
public partial class MainWindow
{
    public record TeamRow(Team T, string Name, string Line);
    public record OfferRow(Accounts.Offer O) { public string Name => TeamTitleOf(O.Full.Split('/').Last()); public string Line => $"{O.From} invited you"; }
    public record FromRow(string Project, string Text) { public override string ToString() => Text; }
    public record ChipRow(string Source, string Text, Brush Back);
    public record TalkRow(string Head, string Text, Brush Back, HorizontalAlignment Side);
    private static string TeamTitleOf(string repo) => repo.StartsWith("pebbles-", StringComparison.OrdinalIgnoreCase) && repo.Length > 8 ? repo[8..] : repo;
    private static string TeamTitleOf(Team t) => t.As != "" ? t.As : t.Project != "" ? t.Project : TeamTitleOf(t.Repo.TrimEnd('/').Split('/', '\\').Last());
    private readonly Dictionary<string, string> _teamNote = new(); private readonly Dictionary<string, DateTime> _teamWait = new(); private readonly Dictionary<string, List<string>> _waiting = new(); private readonly HashSet<string> _needCode = new(), _told = new();
    private List<Chat> _got = new(); private string _chip = ""; private string _formRepo = ""; private Action? _tip; private string TeamUrl => _b.Settings().TeamRepo;
    private LanSync? _lan;
    private static string N(int n, string one) => $"{n:N0} {one}{(n == 1 ? "" : "s")}";

    // ---- showing ----
    private void TeamPanel(UIElement show) { foreach (var p in new UIElement[] { TeamEmpty, TeamForm, TeamPaste, TeamPick, TeamGone, TeamOpen, TeamLan }) p.Visibility = p == show ? Visibility.Visible : Visibility.Collapsed; }
    private void LanSync_Click(object s, RoutedEventArgs e)
    {
        TeamPanel(TeamLan);
        if (string.IsNullOrWhiteSpace(LanNameBox.Text)) LanNameBox.Text = Environment.UserName;
        var projs = _b.Projects().Where(p => p.Name != Brain.Unsorted && !Topics.Is(p.Name)).Select(p => p.Name).ToList();
        LanProjectBox.ItemsSource = projs;
        if (LanProjectBox.SelectedItem == null && projs.Count > 0) LanProjectBox.SelectedIndex = 0;
        RefreshLanUi();
    }
    private void RefreshLanUi()
    {
        bool on = _lan?.Running == true;
        LanToggleBtn.Content = on ? "Stop LAN Sync" : "Start LAN Sync";
        LanPullBtn.IsEnabled = on;
        LanCodeBtn.IsEnabled = on;
        LanPeersList.ItemsSource = _lan?.Peers() ?? new List<LanPeer>();
        var conflicts = on ? _lan!.FileConflicts() : new List<string>();
        var warn = conflicts.Count > 0 ? $"  Warning - same file edited: {string.Join(", ", conflicts)}" : "";
        LanStatus.Text = on ? $"Listening on port {_lan!.Port} (AES-256-GCM encrypted). {(LanPeersList.Items.Count == 0 ? "Waiting for teammates (2-7+ members) with the same room code..." : $"{LanPeersList.Items.Count} teammate(s) online.")}{warn}" : "Off. Enter a shared project and room code to discover teammates on the same Wi-Fi or Ethernet.";
    }
    private void LanToggle_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        if (_lan?.Running == true) { _lan.Stop(); RefreshLanUi(); return; }
        var room = LanRoomBox.Text.Trim();
        if (room.Length < 6) { Say("Room code must be at least 6 characters."); return; }
        var proj = LanProjectBox.SelectedItem as string ?? "";
        if (proj == "") { Say("Choose a project to share."); return; }
        _lan ??= new LanSync(_b);
        _lan.Changed -= OnLanChanged;
        _lan.Changed += OnLanChanged;
        _lan.Start(LanNameBox.Text.Trim(), proj, room);
        RefreshLanUi();
    });
    private void OnLanChanged() => Dispatcher.BeginInvoke(() => { if (TeamLan.Visibility == Visibility.Visible) RefreshLanUi(); });
    private async void LanPull_Click(object s, RoutedEventArgs e)
    {
        if (_lan is not { Running: true }) return;
        LanPullBtn.IsEnabled = false;
        try
        {
            int total = 0;
            foreach (var p in _lan.Peers())
            {
                try { total += await _lan.PullPeerAsync(p); }
                catch (Exception x) { Log.Write(x); }
            }
            RefreshLanUi();
            Say(total > 0 ? $"Synced {total} new messages over LAN." : "No new messages from teammates.");
        }
        finally { LanPullBtn.IsEnabled = _lan?.Running == true; }
    }
    private async void LanCode_Click(object s, RoutedEventArgs e)
    {
        if (_lan is not { Running: true }) return;
        LanCodeBtn.IsEnabled = false;
        try
        {
            var results = new List<string>();
            foreach (var p in _lan.Peers())
            {
                try { results.Add(await _lan.PullCodeBundleAsync(p)); }
                catch (Exception x) { Log.Write(x); results.Add($"{p.Name}: {x.Message}"); }
            }
            RefreshLanUi();
            Say(results.Count > 0 ? string.Join(" | ", results) : "No teammates online to pull Git code from.");
        }
        finally { LanCodeBtn.IsEnabled = _lan?.Running == true; }
    }

    private void LoadTeam()
    {
        LoadTeams(); if (_b.Settings().TeamRepo != "") ShowTeam(true); else if (TeamsList.Items.Count > 0) Try(() => { Teams.Open(_b, ((TeamRow)TeamsList.Items[0]).T.Repo); LoadTeams(); ShowTeam(true); }); else { TeamPanel(TeamEmpty); bool gh = Accounts.Login() != ""; TeamGitHub.Visibility = gh ? Visibility.Collapsed : Visibility.Visible; TeamGitHubText.Text = gh ? "" : "First connect GitHub. Your browser opens once."; }
        if (Accounts.Login() != "") { _ = LookOffers(); _ = LookWaiting(); }
    }
    private void LoadTeams()
    {
        var s = _b.Settings(); var l = Teams.All(s).Select(t =>
        {
            var got = Teams.Received(_b, t.Repo); var who = got.Select(c => c.Member).Distinct().Take(3).ToList(); var n = got.Count(c => c.Source != "Messages"); var k = got.Where(c => c.Source != "Messages").Sum(c => c.Count);
            return new TeamRow(t, TeamTitleOf(t), _needCode.Contains(Teams.Key(t.Repo)) ? "Needs the invitation from your friend" : _teamNote.TryGetValue(t.Repo, out var x) ? x : who.Count > 0 ? $"{string.Join(", ", who)}\n{N(n, "chat")}, {N(k, "message")}" : "Nothing received yet");
        }).OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        var was = _loading; _loading = true; TeamsList.ItemsSource = l; TeamsList.SelectedItem = l.FirstOrDefault(r => Teams.Same(r.T.Repo, s.TeamRepo)); _loading = was;
    }
    /// <summary>Fills the right side with the open team. Called again after each sync, so what the user has selected stays.</summary>
    private void ShowTeam(bool fresh)
    {
        var s = _b.Settings(); if (s.TeamRepo == "") { LoadTeam(); return; } if (fresh) { TeamPanel(TeamOpen); TeamMore.Visibility = Visibility.Collapsed; TeamBody.Visibility = Visibility.Visible; TeamSetBtn.Content = "Settings"; _chip = ""; TalkBox.Clear(); SharePreview.Text = ""; }
        TeamTitle.Text = TeamTitleOf(new Team { Repo = s.TeamRepo, Project = s.TeamProject, As = s.TeamAs }); _got = Teams.Received(_b, s.TeamRepo); ShowState();
        // your own side
        var skip = s.TeamSkip; var all = s.TeamSome || s.TeamProject == "" ? new() : _b.List("c.project=$p AND c.member='' AND c.source NOT IN ('GitHub','LinkedIn','Messages')", 5000, ("$p", s.TeamProject));
        foreach (var id in s.TeamAdd) if (!all.Any(c => c.Id == id) && _b.Get(id) is { Source: not "Messages" } c) all.Add(c);
        _loading = true; ShareList.ItemsSource = all.Select(c => new ShareRow { Chat = c, On = !skip.Contains(c.Id) }).ToList(); _loading = false; CountShare();
        var talk = Teams.Talk(_b, s.TeamRepo); TabTalk.Content = talk.Count == 0 ? "Messages" : $"Messages {talk.Count:N0}"; var mine = (Brush)FindResource("Pick"); var theirs = (Brush)FindResource("Side"); bool more = talk.Count != TalkList.Items.Count;
        TalkList.ItemsSource = talk.TakeLast(300).Select(m => new TalkRow($"{(m.Who == "" ? "You" : m.Who)}, {(m.At.Date == DateTime.Today ? $"{m.At:HH:mm}" : $"{m.At:d MMM, HH:mm}")}", m.Text, m.Who == "" ? mine : theirs, m.Who == "" ? HorizontalAlignment.Right : HorizontalAlignment.Left)).ToList(); TalkNone.Visibility = talk.Count == 0 ? Visibility.Visible : Visibility.Collapsed; if (more) TalkScroll.ScrollToEnd();
        if (fresh) { _loading = true; (_got.Any(c => c.Source != "Messages") || talk.Count == 0 ? TabGot : TabTalk).IsChecked = true; _loading = false; }
        ShowTeamTab(); ShowTip(s, all);
    }
    private void ShowState(string? now = null)
    {
        var s = _b.Settings(); var who = _got.Select(c => c.Member).Distinct().ToList();
        if (now == null && !_teamNote.ContainsKey(s.TeamRepo) && _way.Of(s.TeamRepo) is { Ready: true } live)
        {
            var on = who.Where(live.IsHere).ToList(); TeamStatus.Text = (who.Count > 0 ? $"With {string.Join(", ", who)}. " : "") + (on.Count > 0 ? $"Live, {string.Join(", ", on)} {(on.Count == 1 ? "is" : "are")} here now." : live.Here.Length > 0 ? "Live, your friend is here now." : "Live. Your friend gets everything as soon as their PC is on."); return;
        }
        TeamStatus.Text = now ?? (_teamNote.TryGetValue(s.TeamRepo, out var n) ? n : (who.Count > 0 ? $"With {string.Join(", ", who)}. " : "") + (s.TeamLast is { } t ? $"Last sync {(t.Date == DateTime.Today ? $"{t:HH:mm}" : $"{t:d MMM, HH:mm}")}{(s.TeamAuto ? ", then by itself" : "")}." : "You send nothing yet."));
    }
    private List<ShareRow> Rows => (ShareList.ItemsSource as List<ShareRow>) ?? new();
    private void CountShare() => TabShare.Content = Rows.Count == 0 ? "You share" : Rows.All(r => r.On) ? $"You share {Rows.Count:N0}" : $"You share {Rows.Count(r => r.On):N0} of {Rows.Count:N0}";
    private void ShowTeamTab()
    {
        bool talk = TabTalk.IsChecked == true, got = TabGot.IsChecked == true; ChatPane.Visibility = talk ? Visibility.Collapsed : Visibility.Visible; TalkPane.Visibility = talk ? Visibility.Visible : Visibility.Collapsed; AppChips.Visibility = got ? Visibility.Visible : Visibility.Collapsed;
        var chats = _got.Where(c => c.Source != "Messages").ToList(); TabGot.Content = chats.Count == 0 ? "Received" : $"Received {chats.Count:N0}";
        // how many came from which app
        var by = chats.GroupBy(c => c.Source).OrderByDescending(g => g.Count()).ToList(); if (!by.Any(g => g.Key == _chip)) _chip = ""; Brush on = (Brush)FindResource("Pick"), off = (Brush)FindResource("Side");
        AppChips.ItemsSource = chats.Count == 0 ? null : by.Select(g => new ChipRow(g.Key, $"{g.Key}: {N(g.Count(), "chat")}, {N(g.Sum(c => c.Count), "message")}", g.Key == _chip ? on : off)).Prepend(new ChipRow("", $"All: {N(chats.Count, "chat")}, {N(chats.Sum(c => c.Count), "message")}", _chip == "" ? on : off)).ToList();
        var id = (GotList.SelectedItem as Chat)?.Id; var show = chats.Where(c => _chip == "" || c.Source == _chip).ToList(); _loading = true; GotList.ItemsSource = show; GotList.SelectedItem = show.FirstOrDefault(c => c.Id == id); _loading = false;
        int n = got ? show.Count : Rows.Count; GotList.Visibility = got && n > 0 ? Visibility.Visible : Visibility.Collapsed; ShareList.Visibility = !got && n > 0 ? Visibility.Visible : Visibility.Collapsed; TeamNone.Visibility = n == 0 ? Visibility.Visible : Visibility.Collapsed;
        TeamNone.Text = got ? "Nothing received yet. Your friend's chats appear here by themselves." : "You share no chats here yet. Send one chat, or choose a whole project in Settings."; PreviewTitle.Visibility = n > 0 ? Visibility.Visible : Visibility.Hidden; SharePreview.Visibility = n > 0 && !got ? Visibility.Visible : Visibility.Hidden; ReadList.Visibility = ReadNone.Visibility = n > 0 && got ? Visibility.Visible : Visibility.Hidden; ReadTabs.Visibility = got && GotList.SelectedItem != null ? Visibility.Visible : Visibility.Collapsed;
        if (!got) PreviewTitle.Text = "What your friend reads"; else if (GotList.SelectedItem == null) { PreviewTitle.Text = "Choose a chat to read it"; ReadList.ItemsSource = null; ReadNone.Text = ""; _read = ""; } else _ = ReadGot(true);
    }
    /// <summary>One hint at a time: the next thing that is missing, with the button that does it.</summary>
    private void ShowTip(AppSettings s, List<Chat> mine)
    {
        if (_cloud != null) return; string text = "", button = ""; _tip = null; TipLater.Visibility = Visibility.Collapsed; var url = s.TeamRepo; bool chats = mine.Any(c => c.Source != "Notes");
        if (_needCode.Contains(Teams.Key(url))) { text = "These chats are locked. Paste your friend's invitation once to open them."; button = "Paste it"; _tip = () => TeamPaste_Click(this, new()); }
        else if (_signIn) { text = "GitHub wants you to sign in once more. Until then nothing is sent or received."; button = "Sign in"; _tip = () => _ = Sync(url, true, _b.Settings().TeamLast == null, true); }
        else if (Accounts.Login() == "" && !Services.Accounts.Testing) { text = "GitHub is not connected. Your browser opens once for it."; button = "Connect GitHub"; _tip = () => TeamGitHub_Click(this, new()); }
        else if (_waiting.TryGetValue(url, out var w) && w.Count > 0) { text = $"{string.Join(", ", w)} {(w.Count == 1 ? "has" : "have")} not joined yet. Send them the invitation, for example on WhatsApp."; button = "Copy invitation"; _tip = () => InviteCopy_Click(this, new()); }
        else if (!chats && Teams.Like(_b, s.TeamAs != "" ? s.TeamAs : s.TeamProject) is { } like && (s.TeamSome || like.Name != s.TeamProject)) { text = $"Your project {like.Name} has {N(like.Chats, "chat")}. Share all of them here, and later ones too?"; button = "Share them"; _tip = () => ShareAll(like.Name); }
        else if (s.TeamFriends.Count == 0 && _got.Count == 0 && Accounts.Own(url) != "") { text = "Nobody is invited yet."; button = "Invite a friend"; _tip = () => { TeamSet_Click(this, new()); TeamFriend.Focus(); }; }
        else if (s.TeamLive == "" && s.LiveServer == "" && !s.LiveLater && s.TeamAuto && (Accounts.Own(url) != "" || Services.Accounts.Testing) && !AppPaths.Packaged) { text = "Messages can arrive at once, without waiting for GitHub. Connect a free Cloudflare account once. Your friends need none."; button = "Connect Cloudflare"; TipLater.Visibility = Visibility.Visible; _tip = () => _ = ConnectCloud(); }
        else if (!chats) { text = "None of your chats are shared here yet."; button = "Choose a project"; _tip = () => { TeamSet_Click(this, new()); TeamProject.Focus(); TeamProject.IsDropDownOpen = true; }; }
        TipText.Text = text; TipBtn.Content = button; TeamTip.Visibility = _tip != null && TeamMore.Visibility != Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
    }
    private void Tip_Click(object s, RoutedEventArgs e) => _tip?.Invoke();
    private void TeamTab_Checked(object s, RoutedEventArgs e) { if (_loading || TeamNone == null || _b == null) return; SharePreview.Text = ""; _loading = true; GotList.SelectedItem = null; ShareList.SelectedItem = null; _loading = false; ShowTeamTab(); if (TabTalk.IsChecked == true) { _talked = DateTime.Now; TalkScroll.ScrollToEnd(); TalkBox.Focus(); } }
    private void Chip_Click(object s, RoutedEventArgs e) { _chip = ((ChipRow)((FrameworkElement)s).DataContext).Source; SharePreview.Text = ""; ShowTeamTab(); }
    private void Teams_Selected(object s, SelectionChangedEventArgs e) { if (!_loading && TeamsList.SelectedItem is TeamRow r) Try(() => { Teams.Open(_b, r.T.Repo); ShowTeam(true); if (Accounts.Login() != "") _ = LookWaiting(); }); }
    private void TeamBack_Click(object s, RoutedEventArgs e) => LoadTeam();
    private void TeamSet_Click(object s, RoutedEventArgs e)
    {
        bool open = TeamMore.Visibility != Visibility.Visible; TeamMore.Visibility = open ? Visibility.Visible : Visibility.Collapsed; TeamBody.Visibility = open ? Visibility.Collapsed : Visibility.Visible; TeamSetBtn.Content = open ? "Done" : "Settings"; TeamTip.Visibility = open || _tip == null ? Visibility.Collapsed : Visibility.Visible; if (!open) return;
        var x = _b.Settings(); TeamFriend.Clear(); TeamName.Text = x.TeamName; TeamRepo.Text = x.TeamRepo; TeamAuto.IsChecked = x.TeamAuto; _renew = false; CodeNew.Content = "Make a new team code";
        _loading = true; var l = FromRows("Only the chats I pick"); TeamProject.ItemsSource = l; TeamProject.SelectedItem = x.TeamSome ? l[0] : l.FirstOrDefault(r => r.Project == x.TeamProject) ?? l[0]; _loading = false;
    }
    private List<FromRow> FromRows(string none)
    {
        var n = _b.List("c.member='' AND c.source NOT IN ('GitHub','LinkedIn','Notes','Messages')").GroupBy(c => c.Project).ToDictionary(g => g.Key, g => g.Count());
        return _b.Projects().Where(p => !Topics.Is(p.Name) && p.Name != Brain.Unsorted).Select(p => new FromRow(p.Name, n.TryGetValue(p.Name, out var k) ? $"{p.Name}, {N(k, "chat")}" : $"{p.Name}, no chats yet")).Prepend(new FromRow("", none)).ToList();
    }

    // ---- reading ----
    private string _read = ""; private int _readSize;
    private void Got_Selected(object s, SelectionChangedEventArgs e) { if (!_loading) { _loading = true; ReadChat.IsChecked = true; _loading = false; _ = ReadGot(false); } }
    private void Read_Checked(object s, RoutedEventArgs e) { if (!_loading && ReadList != null && _b != null) _ = ReadGot(false); }
    /// <summary>Shows the selected chat, its code changes or the AI's reasoning. While new messages come in, the end stays in view only if the user was there.</summary>
    private async Task ReadGot(bool live)
    {
        if (TabGot.IsChecked != true) return; if (GotList.SelectedItem is not Chat c) { ReadList.ItemsSource = null; ReadNone.Text = ""; ReadTabs.Visibility = Visibility.Collapsed; _read = ""; return; }
        try
        {
            var (m, did) = await Task.Run(() => (_b.Messages(c.Id), _b.Steps(c.Id))); if ((GotList.SelectedItem as Chat)?.Id != c.Id) return; int tab = ReadFiles.IsChecked == true ? 1 : ReadThink.IsChecked == true ? 2 : 0;
            if (live && _read == c.Id + tab && _readSize == m.Count + did.Count) return; bool same = live && _read == c.Id + tab; var sv = Scroller(ReadList); bool end = !same || sv == null || sv.VerticalOffset >= sv.ScrollableHeight - 30; double at = sv?.VerticalOffset ?? 0; _read = c.Id + tab; _readSize = m.Count + did.Count;
            var ch = did.Where(x => x.Kind == "change").ToList(); var th = did.Where(x => x.Kind != "change").ToList(); ReadTabs.Visibility = Visibility.Visible; int files = ch.Select(x => x.File).Distinct().Count(); ReadFiles.Content = files == 0 ? "Files changed" : $"Files changed {files:N0}"; PreviewTitle.Text = c.Title;
            Brush mine = (Brush)FindResource("Pick"), side = (Brush)FindResource("Side"); string When(DateTime t) => t.Date == DateTime.Today ? $"{t:HH:mm}" : $"{t:d MMM, HH:mm}"; string Day(string t) => Brain.Time(t, out var d) ? When(d) : "";
            var rows = tab == 1 ? ch.Select(x => new TalkRow($"{x.File}, {Day(x.Ts)}", x.Text == "" ? "Changed" : x.Text, side, HorizontalAlignment.Left)).ToList()
                : tab == 2 ? th.Select(x => new TalkRow($"{(x.Kind == "run" ? "Ran a command" : "Thought")}, {Day(x.Ts)}", x.Text, x.Kind == "run" ? side : mine, HorizontalAlignment.Left)).ToList()
                : m.TakeLast(1000).Select(x => new TalkRow($"{(x.Role == "user" ? c.Member : x.Role == "note" ? "Note" : c.Source)}, {When(x.Ts)}", x.Text, x.Role == "user" ? mine : side, x.Role == "user" ? HorizontalAlignment.Right : HorizontalAlignment.Left)).ToList();
            ReadList.ItemsSource = rows; ReadNone.Text = rows.Count > 0 ? "" : tab == 1 ? $"No changed files are known for this chat. They come from chats where {c.Source} worked on code, once your friend has Pebbles 2.18 or newer." : tab == 2 ? $"{c.Source} wrote down no reasoning for this chat. Antigravity usually does, other apps only sometimes, and your friend needs Pebbles 2.18 or newer." : "";
            ReadList.UpdateLayout(); if (rows.Count == 0) return; if (end) { ReadList.ScrollIntoView(rows[^1]); _ = Dispatcher.BeginInvoke(() => Scroller(ReadList)?.ScrollToEnd(), DispatcherPriority.Background); } else Scroller(ReadList)?.ScrollToVerticalOffset(at);
        }
        catch (Exception x) { Log.Write(x); Say(x.Message); }
    }
    private static ScrollViewer? Scroller(DependencyObject o) { for (int i = 0; i < VisualTreeHelper.GetChildrenCount(o); i++) { var k = VisualTreeHelper.GetChild(o, i); if (k is ScrollViewer v || (v = Scroller(k)!) != null) return v; } return null; }
    private string Sent(Chat c) { var x = new Share(_b).Make(c); return x.Messages.Count == 0 ? "This chat is personal, so it is not sent." : x.Title + "\n\n" + string.Join("\n\n", x.Messages.Take(300).Select(m => (m.Role == "user" ? "You: " : m.Role == "note" ? "Note: " : "AI: ") + m.Text)) + Also(c.Id); }
    /// <summary>The sender sees that the work travels along, not only the words.</summary>
    private string Also(string id)
    {
        var d = Steps.Packs(_b, id).SelectMany(x => x.Steps.Steps).ToList(); if (d.Count == 0) return "";
        return "\n\nAlso sent: what the AI did\n\n" + string.Join("\n\n", d.TakeLast(100).Select(x => (x.Kind == "change" ? $"Changed {x.File}\n" : x.Kind == "run" ? "Ran a command: " : "Thought: ") + x.Text));
    }
    private async void Share_Selected(object s, SelectionChangedEventArgs e) { if (_loading || ShareList.SelectedItem is not ShareRow r) return; try { var t = await Task.Run(() => Sent(r.Chat)); if (ShareList.SelectedItem == r) { SharePreview.Text = t; SharePreview.ScrollToHome(); } } catch (Exception x) { Log.Write(x); Say(x.Message); } }
    private void Tick_Click(object s, RoutedEventArgs e) => Try(() => { var x = _b.Settings(); var all = Rows.Select(r => r.Chat.Id).ToHashSet(); x.TeamSkip = x.TeamSkip.Where(i => !all.Contains(i)).Concat(Rows.Where(r => !r.On).Select(r => r.Chat.Id)).ToList(); _b.SaveSettings(x); CountShare(); });

    // ---- a new project ----
    private void TeamNew_Click(object s, RoutedEventArgs e) => OpenForm("", "");
    private void OpenForm(string project, string repo) { _formRepo = repo; NpState.Text = ""; NpFriend.Clear(); _npTouched = false; _loading = true; NpFrom.ItemsSource = FromRows("Let me pick single chats"); NpFrom.SelectedIndex = 0; NpName.Text = project; _loading = false; Suggest(); TeamPanel(TeamForm); NpName.Focus(); }
    private bool _npTouched;
    private void NpName_Changed(object s, TextChangedEventArgs e) { if (!_loading && NpFrom != null) Suggest(); }
    private void Suggest() { if (_npTouched) return; var name = NpName.Text.Trim(); var l = (List<FromRow>)NpFrom.ItemsSource; var hit = l.FirstOrDefault(r => r.Project != "" && r.Project.Equals(name, StringComparison.OrdinalIgnoreCase))?.Project ?? Teams.Like(_b, name)?.Name; _loading = true; NpFrom.SelectedItem = l.FirstOrDefault(r => r.Project == (hit ?? "")) ?? l[0]; _loading = false; FormNote(); }
    private void NpFrom_Changed(object s, SelectionChangedEventArgs e) { if (_loading) return; _npTouched = true; FormNote(); }
    private void FormNote() => NpNote.Text = NpFrom.SelectedItem is FromRow { Project: not "" } r ? $"All chats of {r.Project} are shared, and later ones by themselves. Keys, passwords and personal messages are left out." : "Next you tick the chats to send. Nothing else is shared.";
    private async void NpCreate_Click(object s, RoutedEventArgs e)
    {
        var name = NpName.Text.Trim(); var from = (NpFrom.SelectedItem as FromRow)?.Project ?? ""; var friend = NpFriend.Text.Trim(); if (name == "" && from == "") { NpName.Focus(); NpState.Text = "Write a name for the project."; return; }
        NpCreate.IsEnabled = false; NpState.Text = "Making a private place on GitHub. If your browser opens, sign in."; string url;
        try { if (!await HasGitHub(NpState)) return; var repo = _formRepo; var hub = NpHubBox.IsChecked == true; url = await Task.Run(() => Teams.Start(_b, name, from, friend, repo, from == "", hub)); }
        catch (Exception x) { Log.Write(x); NpState.Text = x.Message; LoadTeams(); return; } finally { NpCreate.IsEnabled = true; }
        if (friend != "") _waiting[url] = new() { friend.TrimStart('@') }; LoadTeams(); ShowTeam(true); if (from == "") OpenPick(""); await Sync(url, true, false, true); _ = LookWaiting();
    }
    private void ShareProject_Click(object s, RoutedEventArgs e) { var p = _project; NavTeam.IsChecked = true; if (Teams.All(_b.Settings()).FirstOrDefault(t => t.Project == p) is { } t) Try(() => { Teams.Open(_b, t.Repo); LoadTeam(); }); else OpenForm(p, ""); }

    // ---- joining ----
    private void TeamPaste_Click(object s, RoutedEventArgs e) { JoinState.Text = ""; JoinText.Clear(); try { if (Clipboard.ContainsText() && Clipboard.GetText() is { Length: < 4000 } c && TeamCode.Read(c) != null) JoinText.Text = c; } catch (System.Runtime.InteropServices.COMException) { } TeamPanel(TeamPaste); JoinText.Focus(); }
    private async void TeamJoin_Click(object s, RoutedEventArgs e)
    {
        var text = JoinText.Text; if (text.Trim() == "") { JoinText.Focus(); return; } TeamJoinBtn.IsEnabled = false; JoinState.Text = "Joining. If your browser opens, sign in to GitHub.";
        try { if (!await HasGitHub(JoinState)) return; var url = await Task.Run(() => Teams.JoinWith(_b, text)); JoinText.Clear(); await Joined(url); }
        catch (Exception x) { Log.Write(x); JoinState.Text = x.Message; } finally { TeamJoinBtn.IsEnabled = true; }
    }
    private async void OfferJoin_Click(object s, RoutedEventArgs e)
    {
        var o = ((OfferRow)((FrameworkElement)s).DataContext).O; OfferList.IsEnabled = false; try { await Task.Run(() => new Accounts(_b).Join(o)); OfferList.Visibility = Visibility.Collapsed; await Joined(o.Url); } catch (Exception x) { Log.Write(x); Say(x.Message); } finally { OfferList.IsEnabled = true; }
    }
    private async Task Joined(string url) { _needCode.Remove(Teams.Key(url)); _teamNote.Remove(url); _teamWait.Remove(url); LoadTeams(); ShowTeam(true); await Sync(url, false, true, true); _ = LookOffers(); }
    private DateTime _lastOffers = DateTime.MinValue;
    /// <summary>Invitations show up by themselves. Asks GitHub only when the user is signed in here already.</summary>
    private async Task LookOffers()
    {
        if (Services.Accounts.Testing || Accounts.Login() == "") return; _lastOffers = DateTime.Now;
        try
        {
            var l = (await Task.Run(() => new Accounts(_b).Offers())).Where(o => !Teams.All(_b.Settings()).Any(t => Teams.Same(TeamSync.RemoteUrl(t.Repo), TeamSync.RemoteUrl(o.Url)))).Select(o => new OfferRow(o)).ToList(); OfferList.ItemsSource = l; OfferList.Visibility = l.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (l.FirstOrDefault(r => r.O.Id != 0 && _told.Add(r.O.Full)) is { } n && !TeamView.IsVisible) Say($"{n.O.From} invited you to {n.Name}. Open Team to join.");
        }
        catch (Exception x) { Log.Write(x); }
    }
    private async Task LookWaiting() { var url = TeamUrl; if (url == "" || Accounts.Own(url) == "") return; try { _waiting[url] = await Task.Run(() => new Accounts(_b).Waiting(url)); if (TeamOpen.IsVisible && Teams.Same(TeamUrl, url)) ShowTeam(false); } catch (Exception x) { Log.Write(x); } }

    // ---- sending ----
    private void ShareAll(string project) { var url = TeamUrl; Try(() => { Teams.ShareProject(_b, url, project); LoadTeams(); ShowTeam(false); _ = Sync(url, true); }); }
    private void TeamProject_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_loading || TeamProject.SelectedItem is not FromRow r) return; var url = TeamUrl;
        if (r.Project == "") Try(() => { Teams.Change(_b, url, t => t.Some = true); ShowTeam(false); _ = Sync(url, true); });
        else if (MessageBox.Show(this, $"Share all chats of {r.Project} with this team, and later ones too?", "Pebbles", MessageBoxButton.OKCancel, MessageBoxImage.Question, MessageBoxResult.Cancel) == MessageBoxResult.OK) ShareAll(r.Project); else { TeamMore.Visibility = Visibility.Collapsed; TeamSet_Click(this, new()); }
    }
    private readonly HashSet<string> _picked = new();
    private void TeamSend_Click(object s, RoutedEventArgs e) => OpenPick("");
    private void OpenPick(string project)
    {
        _picked.Clear(); PickTitle.Text = $"Send chats to {TeamTitle.Text}"; PickText.Text = ""; var l = FromRows("All projects"); if (project == "") project = _b.Settings().TeamProject; _loading = true; PickProject.ItemsSource = l; PickProject.SelectedItem = l.FirstOrDefault(r => r.Project == project && !r.Text.EndsWith("no chats yet")) ?? l[0]; PickFind.Clear(); _loading = false; FindPick(); TeamPanel(TeamPick); PickFind.Focus();
    }
    private void PickFind_Changed(object s, TextChangedEventArgs e) { if (!_loading && PickList2 != null) FindPick(); }
    private void PickProject_Changed(object s, SelectionChangedEventArgs e) { if (!_loading) FindPick(); }
    private void FindPick()
    {
        var q = PickFind.Text.Trim(); var p = (PickProject.SelectedItem as FromRow)?.Project ?? ""; const string own = "c.member='' AND c.source NOT IN ('GitHub','LinkedIn','Messages')";
        var l = _b.List(own + " AND ($p='' OR c.project=$p) AND ($q='' OR c.title LIKE $l OR c.project LIKE $l OR c.summary LIKE $l)", 1000, ("$p", p), ("$q", q), ("$l", "%" + q + "%"));
        if (l.Count == 0 && q.Length > 2) try { l = _b.Search(q, 60, p, out _).Where(c => c.Member == "" && c.Source is not ("GitHub" or "LinkedIn" or "Messages")).ToList(); } catch (Exception x) { Log.Write(x); }
        PickList2.ItemsSource = l.Select(c => new ShareRow { Chat = c, On = _picked.Contains(c.Id) }).ToList(); PickHint.Text = l.Count == 0 ? "No chat found. Try another word or project." : $"{(l.Count == 1000 ? "The newest 1,000 chats. Type to find an older one." : N(l.Count, "chat") + ".")} Tick the ones to send."; CountPick();
    }
    private void CountPick() { PickSend.Content = _picked.Count == 0 ? "Send" : $"Send {N(_picked.Count, "chat")}"; PickSend.IsEnabled = _picked.Count > 0; }
    private void PickTick_Click(object s, RoutedEventArgs e) { var r = (ShareRow)((FrameworkElement)s).DataContext; if (r.On) _picked.Add(r.Chat.Id); else _picked.Remove(r.Chat.Id); PickList2.SelectedItem = r; CountPick(); }
    private async void Pick2_Selected(object s, SelectionChangedEventArgs e) { if (PickList2.SelectedItem is not ShareRow r) { PickLow.Height = new GridLength(0); return; } PickLow.Height = new GridLength(1, GridUnitType.Star); try { var t = await Task.Run(() => Sent(r.Chat)); if (PickList2.SelectedItem == r) { PickText.Text = t; PickText.ScrollToHome(); } } catch (Exception x) { Log.Write(x); Say(x.Message); } }
    private void PickSend_Click(object s, RoutedEventArgs e) { if (_picked.Count == 0) return; var url = TeamUrl; Try(() => { foreach (var id in _picked) Teams.Send(_b, url, id); _way.Of(url)?.Push(); ShowTeam(true); TabShare.IsChecked = true; _ = Sync(url, true); }); }
    private void TalkBox_Key(object? s, KeyEventArgs e) { if (e.Key == Key.Enter && (Keyboard.Modifiers & ModifierKeys.Shift) == 0) { e.Handled = true; TalkSend_Click(s!, e); } }
    private void TalkSend_Click(object s, RoutedEventArgs e) { if (TalkBox.Text.Trim() == "") return; var url = TeamUrl; _talked = DateTime.Now; Try(() => { Teams.Write(_b, url, TalkBox.Text); TalkBox.Clear(); ShowTeam(false); TalkScroll.ScrollToEnd(); if (Fast(url)) _way.Of(url)!.Push(); else _ = Sync(url, true); }); }

    // ---- syncing ----
    private bool _again, _signIn; private readonly Dictionary<string, DateTime> _teamSent = new(); private DateTime _talked = DateTime.MinValue;
    private async void Sync_Click(object s, RoutedEventArgs e) { var u = TeamUrl; if (u != "") await Sync(u, true, _b.Settings().TeamLast == null && _b.Settings().TeamSome && _b.Settings().TeamAdd.Count == 0, true); }
    /// <param name="tell">The user asked for it, so problems are shown at once and nothing waits.</param>
    /// <param name="ask">Git may open the GitHub sign-in window. Only for a button the user has just pressed.</param>
    private async Task Sync(string url, bool tell, bool receive = false, bool ask = false)
    {
        if (!SyncBtn.IsEnabled) { _again |= !receive; return; } SyncBtn.IsEnabled = false; bool Here() => TeamOpen.IsVisible && Teams.Same(TeamUrl, url); if (Here()) ShowState("Syncing"); if (tell) _teamBusy = DateTime.Now;
        try
        {
            long bytes = 0; for (int i = 0; ; i++) try { await Task.Run(() => { var y = new TeamSync(_b, url) { Ask = ask }; y.Sync(receive); bytes = y.Bytes; }); break; } catch (TeamSync.Problem x) when (x.Message.StartsWith("A sync is already") && i < 8) { await Task.Delay(1500); }
            _teamNote.Remove(url); _needCode.Remove(Teams.Key(url)); _signIn = false; _teamWait.Remove(url); if (bytes > 0) _teamSent[url] = DateTime.Now.AddSeconds(Math.Clamp(10 + bytes / 10_000, 10, 120)); // big chats are sent less often, so the repository stays small
        }
        catch (TeamSync.NeedCode x) { _needCode.Add(Teams.Key(url)); _teamWait[url] = DateTime.Now.AddMinutes(2); Log.Write(x); }
        catch (TeamSync.NeedSignIn x) { SignIn(url, x); }
        catch (Exception x) { Log.Write(x); _teamNote[url] = x.Message; _teamWait[url] = DateTime.Now.AddMinutes(tell ? 1 : 3); }
        finally { SyncBtn.IsEnabled = true; if (TeamView.IsVisible) { LoadTeams(); if (Here()) ShowTeam(false); } }
        if (_again) { _again = false; await Sync(url, true); }
    }
    // ---- the live way ----
    private readonly LiveTeams _way; private readonly Dictionary<string, DateTime> _teamFull = new();
    /// <summary>The live way carries everything new, and nobody in the team depends on GitHub for it.</summary>
    private bool Fast(string url) => _way.Ready(url) && Teams.View(_b, url) is { TeamOld: false, TeamLast: not null };
    private void LiveGot(string url, string by, int n)
    {
        if (_shutting) return; if (TeamView.IsVisible) { LoadTeams(); if (TeamOpen.IsVisible && Teams.Same(TeamUrl, url)) ShowTeam(false); }
        else if (n > 0 && Teams.All(_b.Settings()).FirstOrDefault(t => Teams.Same(t.Repo, url)) is { } t) Say($"{by} sent something new to {TeamTitleOf(t)}"); if (n > 0 && NavProjects.IsChecked == true) LoadProjects();
    }
    private void SignIn(string url, Exception x) { if (!_signIn) Log.Write(x); _signIn = true; _teamNote[url] = x.Message; _teamWait[url] = DateTime.Now.AddMinutes(10); }
    private bool _auto; private DateTime _lastAuto = DateTime.MinValue, _teamBusy = DateTime.Now;
    /// <summary>Sends as soon as a chat was saved. Looks for the other side every 5 seconds while two people write to each other, every 15 seconds while a team is active or its page is open, once a minute after ten quiet minutes. One look is a single small question to GitHub, and chats are sent only when something changed.</summary>
    /// <param name="now">A chat on this PC has just changed.</param>
    private async Task AutoSync(bool now = false)
    {
        if (_shutting) return; Try(_way.Refresh); if (now) _way.Push(); if (_auto) return; bool talk = !now && TalkPane.IsVisible && IsActive && DateTime.Now - _talked < TimeSpan.FromMinutes(5); var past = DateTime.Now - _lastAuto; bool all = now || past > TimeSpan.FromSeconds(TeamView.IsVisible || DateTime.Now - _teamBusy < TimeSpan.FromMinutes(10) ? 14 : 58);
        if (!talk && !all) return; _auto = true; if (all && !now) _lastAuto = DateTime.Now;
        try
        {
            if (all && !now && DateTime.Now - _lastOffers > TimeSpan.FromMinutes(3)) await LookOffers();
            foreach (var t in Teams.All(_b.Settings()).Where(t => (t.Auto || t.Last == null) && (all || Teams.Same(t.Repo, TeamUrl))))
            {
                // someone who joined only receives, until they send something themselves
                if (_shutting || !SyncBtn.IsEnabled) return; if (_teamWait.TryGetValue(t.Repo, out var w) && DateTime.Now < w) continue; bool only = t.Last == null || _teamSent.TryGetValue(t.Repo, out var z) && DateTime.Now < z; if (now && only) continue; if (Fast(t.Repo) && _teamFull.TryGetValue(t.Repo, out var f) && DateTime.Now - f < TimeSpan.FromMinutes(15)) continue; /* what is new is there already */ _teamFull[t.Repo] = DateTime.Now; // GitHub advises at most six pushes a minute for one repository
                int had = Teams.Received(_b, t.Repo).Sum(c => c.Count); bool due; try { due = await Task.Run(() => new TeamSync(_b, t.Repo).Changed(only, now)); } catch (TeamSync.NeedSignIn x) { SignIn(t.Repo, x); if (TeamView.IsVisible) { LoadTeams(); if (TeamOpen.IsVisible) ShowTeam(false); } continue; } catch (Exception x) { Log.Write(x); _teamWait[t.Repo] = DateTime.Now.AddMinutes(3); continue; } if (!due || _shutting) continue;
                _teamBusy = DateTime.Now; await Sync(t.Repo, false, only); if (talk && Teams.Received(_b, t.Repo).Sum(c => c.Count) > had) _talked = DateTime.Now; if (!TeamView.IsVisible && Teams.Received(_b, t.Repo) is var got && got.Sum(c => c.Count) > had && got.OrderByDescending(c => c.Updated).FirstOrDefault() is { } n) Say($"{n.Member} sent something new to {TeamTitleOf(t)}");
            }
        }
        catch (Exception e) { Log.Write(e); }
        finally { _auto = false; }
    }

    // ---- settings of one team ----
    /// <summary>True once Pebbles knows which GitHub account to use. With several on this PC, the user chooses.</summary>
    private async Task<bool> HasGitHub(TextBlock state)
    {
        if (Accounts.Login() != "") return true; var known = await Task.Run(Accounts.Known);
        if (known.Count > 1) { NavAccounts.IsChecked = true; _forTeam = true; ShowPick(known); return false; }
        await Task.Run(() => new Accounts(_b).Use(known.FirstOrDefault())); return true;
    }
    private bool _forTeam; // the account is being chosen for the Team page, so go back there afterwards
    private async void Invite_Click(object s, RoutedEventArgs e)
    {
        var friend = TeamFriend.Text.Trim().TrimStart('@'); if (friend == "") { TeamFriend.Focus(); return; } var url = TeamUrl; InviteBtn.IsEnabled = false;
        try { if (!await HasGitHub(TeamStatus)) return; var note = await Task.Run(() => Teams.Invite(_b, url, friend)); Say(note); _teamWait.Remove(url); await Sync(url, true); if (TeamMore.IsVisible) TeamSet_Click(this, new()); await LookWaiting(); } catch (Exception x) { Log.Write(x); Say(x.Message); } finally { InviteBtn.IsEnabled = true; }
    }
    private void InviteCopy_Click(object s, RoutedEventArgs e) => Try(() => { Clipboard.SetText(Teams.Letter(_b, TeamUrl)); Say("Copied. Send it to your friend directly, for example on WhatsApp."); });
    private void TeamAuto_Click(object s, RoutedEventArgs e) => Try(() => { Teams.Change(_b, TeamUrl, t => t.Auto = TeamAuto.IsChecked == true); ShowState(); });
    private void TeamName_Click(object s, RoutedEventArgs e) => Try(() => { var n = Share.Name(TeamName.Text); if (n == "") { Say("Write your name first"); return; } var x = _b.Settings(); if (x.TeamName == n) return; x.TeamName = n; _b.SaveSettings(x); Say("Saved"); });
    private void TeamWeb_Click(object s, RoutedEventArgs e) => Try(() => { if (TeamUrl.StartsWith("https://github.com/")) { var baseU = TeamSync.RemoteUrl(TeamUrl); var web = baseU.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? baseU[..^4] : baseU; if (TeamUrl.Contains('#')) web += "/tree/" + TeamSync.BranchOf(TeamUrl); Process.Start(new ProcessStartInfo(web) { UseShellExecute = true }); } });
    private bool _renew;
    private void CodeNew_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        if (!_renew) { _renew = true; CodeNew.Content = "Yes, make a new code"; Say("Everybody then needs a new invitation from you. Press again to go on."); return; }
        _renew = false; CodeNew.Content = "Make a new team code"; new TeamSync(_b).Renew(); _ = Sync(TeamUrl, true); Say("New code made. Copy the invitation again and send it to your friends.");
    });
    private string _gone = "";
    /// <summary>One place for both: taking a project off this PC, and deleting it on GitHub for everyone.</summary>
    private void Gone_Click(object s, RoutedEventArgs e)
    {
        var t = ((FrameworkElement)s).DataContext is TeamRow r ? r.T.Repo : TeamUrl; if (t == "") return; _gone = t; var own = Accounts.Own(t); var name = Teams.All(_b.Settings()).FirstOrDefault(x => Teams.Same(x.Repo, t)) is { } x2 ? TeamTitleOf(x2) : TeamTitle.Text;
        GoneTitle.Text = $"Remove {name}?"; GoneState.Text = ""; GoneAll.Visibility = own != "" ? Visibility.Visible : Visibility.Collapsed; var who = System.Text.RegularExpressions.Regex.Match(t, @"github\.com/([\w.-]+)/").Groups[1].Value;
        GoneText.Text = own != "" ? (t.Contains("#team/", StringComparison.OrdinalIgnoreCase) ? $"Deletes ONLY this team's encrypted branch ({TeamSync.BranchOf(t)}) inside {own}. Other teams in {own} stay untouched." : $"Deletes the private repository {own} on GitHub with everything in it, for all of you. This cannot be undone. Chats already on your PCs stay.") : $"{(who == "" ? "Your friend" : who)} owns the place on GitHub, so only they can delete it for everyone."; TeamPanel(TeamGone);
    }
    private void GoneHere_Click(object s, RoutedEventArgs e) => Try(() => { Teams.Leave(_b, _gone); _teamNote.Remove(_gone); LoadTeam(); Say("Removed from this PC"); });
    private async void GoneAll_Click(object s, RoutedEventArgs e)
    {
        var url = _gone; var full = Accounts.Own(url); if (full == "") return; GoneAll.IsEnabled = false; GoneState.Text = "Deleting";
        try
        {
            bool branchOnly = url.Contains("#team/", StringComparison.OrdinalIgnoreCase);
            bool done = branchOnly
                ? await Task.Run(() => new TeamSync(_b, url).DeleteBranch(url))
                : await Task.Run(() => new Accounts(_b).DeletePlace(full));
            Teams.Leave(_b, url); _teamNote.Remove(url); LoadTeam(); if (done) { Say(branchOnly ? "Deleted branch for everyone" : "Deleted for everyone"); return; }
            Process.Start(new ProcessStartInfo($"https://github.com/{full}/settings#danger-zone") { UseShellExecute = true }); Say("Removed here. GitHub wants you to confirm on its own page, which is open now: at the bottom, press Delete this repository.");
        }
        catch (Exception x) { Log.Write(x); GoneState.Text = x.Message; } finally { GoneAll.IsEnabled = true; }
    }
    private void Export_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var on = Rows.Where(r => r.On).Select(r => r.Chat).ToList(); if (on.Count == 0) { Say("You share no chats here yet"); return; } var p = TeamTitle.Text;
        var d = new SaveFileDialog { Filter = "Pebbles file|*.pebbles", FileName = string.Concat(p.Split(Path.GetInvalidFileNameChars())) + ".pebbles" }; if (d.ShowDialog(this) != true) return; new Share(_b).Export(d.FileName, Services.Share.Name(_b.Settings().TeamName) is { Length: > 0 } n ? n : "A friend", p, on); Say($"Saved {N(on.Count, "chat")}");
    });
    private void OpenPack_Click(object s, RoutedEventArgs e) => Try(() => { var d = new OpenFileDialog { Filter = "Pebbles file|*.pebbles" }; if (d.ShowDialog(this) != true) return; var r = new Share(_b).Import(d.FileName); Say($"{N(r.Chats, "chat")} from {r.From} are now in Projects, {r.Project}"); });
    private void ExportBundle_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var proj = _project != "" && !Topics.Is(_project) ? _project : _b.Projects().FirstOrDefault(p => !Topics.Is(p.Name) && p.Name != Brain.Unsorted)?.Name ?? "";
        if (proj == "") { Say("Choose a project in Projects first."); return; }
        var chats = _b.List("c.project=$p AND c.member=''", 100000, ("$p", proj));
        var preview = $"Export project '{proj}' as an encrypted .pebbles-pack?\n\nInside:\n- {chats.Count} chats (secrets & personal keys scrubbed)\n- Project hierarchy, facts, and execution footprints\n- Personal profile and vault keys are NEVER included.";
        if (MessageBox.Show(this, preview, "Export one project", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        var d = new SaveFileDialog { Filter = "Pebbles pack|*.pebbles-pack", FileName = string.Concat(proj.Split(Path.GetInvalidFileNameChars())) + ".pebbles-pack" };
        if (d.ShowDialog(this) != true) return;
        var pass = Services.Share.Name(_b.Settings().TeamName) is { Length: > 0 } tn ? tn : "pebbles-pack-key";
        var res = BundleSync.ExportProjectBundle(_b, proj, null, "full", d.FileName, pass);
        Say($"Exported {res.ThreadCount} chats, {res.FactCount} facts, {res.FootprintCount} footprints (encrypted).");
    });
    private void ImportBundle_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var d = new OpenFileDialog { Filter = "Pebbles pack|*.pebbles-pack;*.pebbles" };
        if (d.ShowDialog(this) != true) return;
        if (d.FileName.EndsWith(".pebbles", StringComparison.OrdinalIgnoreCase)) { var r = new Share(_b).Import(d.FileName); Say($"{N(r.Chats, "chat")} from {r.From} are now in {r.Project}"); return; }
        var pass = Services.Share.Name(_b.Settings().TeamName) is { Length: > 0 } tn ? tn : "pebbles-pack-key";
        var res = BundleSync.ImportProjectBundle(_b, d.FileName, "merge", pass, "teammate");
        Say($"Imported {res.ThreadsImported} chats, {res.FactsImported} facts from teammate (your own chats unchanged).");
    });
}
