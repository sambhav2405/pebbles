using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Pebbles.Models;
using Pebbles.Services;

namespace Pebbles;

/// <summary>A project's code on GitHub, and the live server for teams.</summary>
public partial class MainWindow
{
    private CodePush.Look? _look; private List<string> _waste = new(); private bool _coding; private readonly Dictionary<string, string> _codeNote = new(StringComparer.OrdinalIgnoreCase);
    private void Code_Click(object s, RoutedEventArgs e) { if (CodeBox.IsVisible) { CodeBox.Visibility = Visibility.Collapsed; return; } CodeBox.Visibility = Visibility.Visible; CodeLog.Visibility = Visibility.Collapsed; CodeNote.Clear(); _ = LookCode(true); }
    /// <summary>Shows how the folder and GitHub stand to each other.</summary>
    private async Task LookCode(bool ask)
    {
        var dir = _projectDir; if (dir == "" || !CodeBox.IsVisible) return; CodeState.Text = "Looking"; CodeBtns.IsEnabled = CodeHeld.IsEnabled = false;
        try
        {
            var (l, waste, set, open, site, br) = await Task.Run(() => { var c = new CodePush(_b, dir); var x = c.See(ask); bool pub = false; if (x.Remote != "") try { TeamSync.MustBePrivate(x.Remote); } catch (TeamSync.Problem p) { pub = p.Message.StartsWith("This repository is public"); } return (x, c.Waste(), c.Set(), pub, c.Site, x.Repo ? c.Branches() : new()); }); if (dir != _projectDir) return; _look = l; _waste = waste;
            var t = !l.Repo || l.Remote == "" ? "This folder is not on GitHub yet. Pebbles makes a private repository for it." : l.Stuck != "" ? l.Stuck : string.Join(". ", new[] { open ? "This repository is public: everyone can read this code" : "", l.Changed.Count == 0 && l.Ahead == 0 ? "Everything is on GitHub" : l.Changed.Count > 0 ? $"{N(l.Changed.Count, "file")} changed since the last save" : $"{N(l.Ahead, "version")} to send", l.Behind > 0 ? "A teammate sent new code" : "" }.Where(x => x != "")) + ".";
            CodeState.Text = _codeNote.TryGetValue(dir, out var n) ? n + "\n" + t : t; bool on = l.Repo && l.Remote != ""; CodeGet.Visibility = CodeHist.Visibility = CodeWeb.Visibility = CodeBranchBox.Visibility = CodeAuto.Visibility = on ? Visibility.Visible : Visibility.Collapsed; CodeSave.Content = on ? "Save to GitHub" : "Put it on GitHub";
            _loading = true; CodeAuto.IsChecked = set.Auto; CodeBranch.ItemsSource = br; CodeBranch.Text = l.Branch; _loading = false; CodeAuto.IsEnabled = !open || set.Auto; CodeAutoText.Text = open ? "Saving by itself is only for private repositories." : "Saves about three minutes after the last change, and gets what your team sent." + (site != "" ? $" This project looks connected to {site}: each save can put the website online again and use up its free limit." : "");
            CodeHeld.Visibility = l.Kept.Count > 0 || waste.Count > 0 ? Visibility.Visible : Visibility.Collapsed; CodeHeldText.Text = string.Join("\n", l.Kept.Take(6).Select(k => k.Line).Concat(waste.Take(4).Select(w => $"{w} is on GitHub, but can be made again and makes the project large"))) + (l.Kept.Count > 6 ? $"\nand {l.Kept.Count - 6} more" : ""); CodeFine.Visibility = l.Kept.Any(k => k.Kind is "key" or "big") ? Visibility.Visible : Visibility.Collapsed; CodeDrop.Visibility = waste.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception x) { Log.Write(x); CodeState.Text = x.Message; }
        finally { CodeBtns.IsEnabled = CodeHeld.IsEnabled = true; }
    }
    /// <summary>One thing at a time, with its result under the project's name.</summary>
    private async Task Coding(string now, Func<CodePush, string> f)
    {
        if (_coding || _projectDir == "") return; var dir = _projectDir; _coding = true; CodeBtns.IsEnabled = CodeHeld.IsEnabled = false; CodeState.Text = now; var said = "";
        try { said = await Task.Run(() => f(new CodePush(_b, dir) { Ask = true })); _codeNote.Remove(dir); } catch (Exception x) { Log.Write(x); _codeNote[dir] = x.Message; } finally { _coding = false; }
        await LookCode(false); _codeNote.Remove(dir); if (said != "") Say(said);
    }
    private async void CodeSave_Click(object s, RoutedEventArgs e)
    {
        var note = CodeNote.Text; var name = _project; bool begin = _look is not { Repo: true, Remote: not "" }; if (begin) try { if (!await HasGitHub(CodeState)) return; } catch (Exception x) { Log.Write(x); CodeState.Text = x.Message; return; }
        await Coding(begin ? "Making a private repository" : "Saving", c => { if (begin) c.Begin(name); return c.Save(note); }); CodeNote.Clear();
    }
    private async void CodeGet_Click(object s, RoutedEventArgs e) => await Coding("Getting the latest", c => c.Get() ? "The latest code is here now." : "You have the latest code already.");
    private async void CodeHist_Click(object s, RoutedEventArgs e)
    {
        if (CodeLog.IsVisible) { CodeLog.Visibility = Visibility.Collapsed; return; } var dir = _projectDir; try { var l = await Task.Run(() => new CodePush(_b, dir).Log(30)); CodeLog.Text = l.Count == 0 ? "Nothing was saved yet." : string.Join("\n", l); CodeLog.Visibility = Visibility.Visible; } catch (Exception x) { Log.Write(x); Say(x.Message); }
    }
    private void CodeWeb_Click(object s, RoutedEventArgs e) => Try(() => { if (_look?.Remote is { } u && u.StartsWith("https://")) Process.Start(new ProcessStartInfo(System.Text.RegularExpressions.Regex.Replace(u, @"\.git$", "")) { UseShellExecute = true }); });
    private async void CodeGo_Click(object s, RoutedEventArgs e) { var b = CodeBranch.Text; if (b.Trim() == "" || b == _look?.Branch) return; await Coding("Changing the branch", c => { c.Go(b); return $"You are on {b.Trim()} now."; }); }
    private void CodeAuto_Click(object s, RoutedEventArgs e) => Try(() => { bool on = CodeAuto.IsChecked == true; new CodePush(_b, _projectDir).Change(c => c.Auto = on); if (on) _ = AutoCode(); });
    private async void CodeFine_Click(object s, RoutedEventArgs e)
    {
        var l = _look?.Kept.Where(k => k.Kind is "key" or "big").ToList() ?? new(); if (l.Count == 0) return;
        if (MessageBox.Show(this, $"Send {(l.Count == 1 ? l[0].File : N(l.Count, "file"))} to GitHub? Everyone with access to the repository can read it, also in older versions.", "Pebbles", MessageBoxButton.OKCancel, MessageBoxImage.Warning, MessageBoxResult.Cancel) != MessageBoxResult.OK) return; await Coding("Saving", c => { c.Fine(l); return c.Save(); });
    }
    private async void CodeDrop_Click(object s, RoutedEventArgs e) { var l = _waste; await Coding("Taking them out", c => { c.Drop(l); return c.Save(); }); }

    private bool _autoCode;
    /// <summary>Folders the user turned on. A problem is shown once and tried again later.</summary>
    private async Task AutoCode()
    {
        if (_autoCode || _shutting || _coding) return; _autoCode = true;
        try
        {
            foreach (var f in _b.Settings().Code.Where(c => c.Auto && Directory.Exists(c.Dir)))
                try { if (await Task.Run(() => new CodePush(_b, f.Dir).Turn()) is { } said) { _codeNote.Remove(f.Dir); Say($"{Path.GetFileName(f.Dir)}: {said}"); if (_projectDir == f.Dir) _ = LookCode(false); } }
                catch (Exception x) { if (!_codeNote.TryGetValue(f.Dir, out var was) || was != x.Message) { Log.Write(x); Say($"{Path.GetFileName(f.Dir)}: {x.Message}"); } _codeNote[f.Dir] = x.Message; }
        }
        finally { _autoCode = false; }
    }

    // ---- the live server ----
    private CancellationTokenSource? _cloud;
    private void LoadCloud()
    {
        if (AppPaths.Packaged) { CloudTitle.Visibility = CloudInfo.Visibility = CloudBtn.Visibility = CloudOff.Visibility = Visibility.Collapsed; return; }
        bool on = Relay.IsAddress(_b.Settings().LiveServer); CloudInfo.Text = _cloud != null ? CloudInfo.Text : on ? "Your live server is on. Messages and new chats reach your teams at once. GitHub keeps the full copy." : "Messages and new chats reach your team at once, also when your PC is off later. Free, and only you need an account. Everything is locked before it leaves, so Cloudflare cannot read it.";
        CloudBtn.Content = _cloud != null ? "Cancel" : on ? "Set it up again" : "Connect Cloudflare"; CloudOff.Visibility = on && _cloud == null ? Visibility.Visible : Visibility.Collapsed;
    }
    private async void Cloud_Click(object s, RoutedEventArgs e) { if (_cloud != null) { _cloud.Cancel(); return; } await ConnectCloud(); }
    private async Task ConnectCloud()
    {
        if (_cloud != null) return; using var stop = _cloud = new(); void Tell(string t) => Dispatcher.BeginInvoke(() => { CloudInfo.Text = t; if (TeamOpen.IsVisible) { TipText.Text = t; TipBtn.Content = "Cancel"; _tip = () => _cloud?.Cancel(); TipLater.Visibility = Visibility.Collapsed; } }); LoadCloud(); Tell("One moment"); string end;
        try { var name = await Task.Run(() => new Cloud(_b, Tell).Connect(stop.Token)); end = $"Your live server is ready in {name}."; }
        catch (OperationCanceledException) { end = "Stopped. Nothing was set up."; } catch (Cloud.Problem x) { Log.Write(x); end = x.Message; if (x.Page != "") Try(() => Process.Start(new ProcessStartInfo(x.Page) { UseShellExecute = true })); } catch (Exception x) { Log.Write(x); end = "This did not work. Check the internet connection and try again."; }
        _cloud = null; await System.Windows.Threading.Dispatcher.Yield(); LoadCloud(); CloudInfo.Text = end; Say(end); if (Relay.IsAddress(_b.Settings().LiveServer)) foreach (var t in Teams.All(_b.Settings()).Where(t => t.Auto && t.Last != null)) await Sync(t.Repo, true); _way.Refresh(); if (TeamOpen.IsVisible) ShowTeam(false);
    }
    private void CloudOff_Click(object s, RoutedEventArgs e) => Try(() => { Cloud.Off(_b); foreach (var t in Teams.All(_b.Settings()).Where(t => t.Auto && t.Last != null)) _ = Sync(t.Repo, true); LoadCloud(); Say("Off. Your teams use GitHub only. You can delete pebbles-relay in your Cloudflare account."); });
    private void TipLater_Click(object s, RoutedEventArgs e) => Try(() => { var x = _b.Settings(); x.LiveLater = true; _b.SaveSettings(x); ShowTeam(false); });
    private async void TeamGitHub_Click(object s, RoutedEventArgs e) { TeamGitHub.IsEnabled = false; TeamGitHubText.Text = "If your browser opens, sign in to GitHub there."; try { if (await HasGitHub(TeamStatus)) LoadTeam(); } catch (Exception x) { Log.Write(x); TeamGitHubText.Text = x.Message; } finally { TeamGitHub.IsEnabled = true; } }
}
