using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using Pebbles.Models;
using Pebbles.Services;

namespace Pebbles;

/// <summary>Picking up a chat, summaries, commits, the About writer and search by meaning.</summary>
public partial class MainWindow
{
    // ---- the open chat ----
    private async void ShowExtras(Chat c)
    {
        var (cmd, url) = CodeLinks.Resume(c); ResumeBtn.Visibility = cmd != "" && Ai.Find(cmd.Split(' ')[0]) != null || url != "" ? Visibility.Visible : Visibility.Collapsed;
        ResumeBtn.Content = c.Source == "Codex" ? "Continue in Codex" : cmd != "" ? "Continue in Claude Code" : "Open on the website";
        ShowSummary(_b.Summary(c.Id)); ShowBrief(c); CommitBox.Visibility = Visibility.Collapsed; if (c.Source is not ("Claude" or "Codex" or "Antigravity")) return;
        try
        {
            var l = await Task.Run(() => new CodeLinks(_b).Of(c)); if (_open != c || l.Count == 0) return;
            CommitTitle.Text = l.Count == 1 ? "1 commit made during this chat" : $"{l.Count} commits made during this chat"; CommitText.Text = string.Join("\n", l.AsEnumerable().Reverse().Select(x => x.Line)); CommitBox.Visibility = Visibility.Visible;
        }
        catch (Exception e) { Log.Write(e); }
    }
    private async void ShowBrief(Chat c)
    {
        try { var s = await Task.Run(() => _b.Summary(c.Id) == null ? Brief.Of(_b.Messages(c.Id)) : null); if (s != null && _open == c && SumBox.Visibility != Visibility.Visible) { SumText.Text = s; SumBox.Visibility = Visibility.Visible; } } catch (Exception e) { Log.Write(e); }
    }
    private void ShowSummary(string? s) { SumText.Text = s ?? ""; SumBox.Visibility = s == null ? Visibility.Collapsed : Visibility.Visible; SumBtn.Content = s == null ? "Summarize" : "Summarize again"; }

    private void Resume_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        if (_open is not { } c) return; var (cmd, url) = CodeLinks.Resume(c); if (url != "") { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); return; }
        if (!Directory.Exists(c.Cwd)) { Say("The folder of this chat is gone. Use Copy for another AI."); return; }
        var tool = cmd.Split(' ')[0]; var exe = Ai.Find(tool)!; Process.Start(new ProcessStartInfo("cmd.exe", $"/k \"\"{exe}\"{cmd[tool.Length..]}\"") { WorkingDirectory = c.Cwd, UseShellExecute = true });
    });
    private async void Handoff_Click(object s, RoutedEventArgs e) { if (_open is not { } c) return; try { var t = await Task.Run(() => new CodeLinks(_b).Handoff(c)); Copy(t, "Copied. Paste it into the other AI."); } catch (Exception x) { Log.Write(x); Say(x.Message); } }
    private async void Summarize_Click(object s, RoutedEventArgs e)
    {
        if (_open is not { } c) return; SumBtn.IsEnabled = false; SumBtn.Content = "Writing…";
        try { var t = await Task.Run(() => new Ai(_b).Summarize(c)); if (_open == c) ShowSummary(t); else Say("The summary is ready"); }
        catch (Ai.Problem x) { if (_open == c) ShowSummary(_b.Summary(c.Id)); if (await Ai.Name() == null) Copy(new Ai(_b).SummaryRequest(c), "No AI was found on this PC. The request is copied, paste it into any AI."); else Say(x.Message); }
        catch (Exception x) { Log.Write(x); if (_open == c) ShowSummary(_b.Summary(c.Id)); Say("The summary was not written."); }
        finally { SumBtn.IsEnabled = true; }
    }

    // ---- About ----
    private CancellationTokenSource? _writing;
    private async void LoadAi()
    {
        if (AbWords.Items.Count == 0)
        {
            AbWords.ItemsSource = new[] { "50 words, short and sweet", "150 words, medium", "500 words, long", "1500 words, very long", "3000 words, 6-8 pages", "8000 words, 15-20 pages" }; AbWords.SelectedIndex = 1;
            AbStyle.ItemsSource = Ai.Styles; AbStyle.SelectedIndex = 0; AbFor.ItemsSource = Ai.Uses; AbFor.SelectedIndex = 0; AbLang.ItemsSource = Ai.Languages; AbLang.SelectedIndex = 0;
        }
        ShowMeaning(); var n = await Task.Run(Ai.OwnName); if (_writing == null) { AbInfo.Text = n == null ? "Choose a local AI below first. Or copy the request and paste it into any AI." : $"Written by {n}. Nothing leaves this PC."; AbWrite.IsEnabled = n != null; }
    }
    private Ai.About? Asked()
    {
        var m = Regex.Match(AbWords.Text.Replace(",", ""), @"\d+"); if (!m.Success || !int.TryParse(m.Value, out var n) || n is < 10 or > 25000) { Say("Type how many words you want, from 10 to 25000."); AbWords.Focus(); return null; }
        return new(n, AbStyle.Text.Trim() == "" ? Ai.Styles[0] : AbStyle.Text.Trim(), (string)AbFor.SelectedItem, (string)AbLang.SelectedItem, AbExtra.Text);
    }
    private async void AbWrite_Click(object s, RoutedEventArgs e)
    {
        if (_writing != null) { _writing.Cancel(); return; } if (Asked() is not { } a) return; var stop = _writing = new(); AbWrite.Content = "Stop"; AbInfo.Text = "Reading what is known about you."; AbText.IsReadOnly = true; long shown = 0;
        try { var t = await Task.Run(() => new Ai(_b).WriteAbout(a, (i, n) => Dispatcher.BeginInvoke(() => { if (_writing == stop) AbInfo.Text = $"Writing part {i} of {n}. You can keep working."; }), stop.Token, now => { if (Environment.TickCount64 - Interlocked.Read(ref shown) < 200) return; Interlocked.Exchange(ref shown, Environment.TickCount64); Dispatcher.BeginInvoke(() => { if (_writing != stop) return; if (AbInfo.Text.StartsWith("Reading")) AbInfo.Text = "Writing. You can read along."; AbText.Text = now; AbBox.Visibility = Visibility.Visible; AbText.ScrollToEnd(); }); })); AbText.Text = t; AbBox.Visibility = Visibility.Visible; AbBox.BringIntoView(); }
        catch (Ai.Problem x) { Say(x.Message); } catch (OperationCanceledException) { Say("Stopped."); } catch (Exception x) { Log.Write(x); Say("The text was not written. Details are in pebbles.log."); }
        finally { _writing = null; AbText.IsReadOnly = false; AbWrite.Content = "Write it"; LoadAi(); }
    }
    private void AbCopyAsk_Click(object s, RoutedEventArgs e) { if (Asked() is { } a) Copy(new Ai(_b).AboutRequest(a), "Copied. Paste it into any AI."); }
    private void AbText_Changed(object s, TextChangedEventArgs e) => AbCount.Text = $"{Ai.Count(AbText.Text):N0} words, {AbText.Text.Length:N0} characters";
    private void AbCopy_Click(object s, RoutedEventArgs e) => Copy(AbText.Text, "Copied");
    private void AbUse_Click(object s, RoutedEventArgs e) => Try(() => { if (AbText.Text.Trim() == "") return; _b.SaveMe(AbText.Text); Me.Text = AbText.Text; Say("Saved as About you. The old text is next to it in the data folder."); });
    private void OpenResumeForm_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        var p = ArtifactEngine.GetUserProfile(_b);
        RfName.Text = p.FullName; RfHead.Text = p.Headline; RfEmail.Text = p.Email; RfPhone.Text = p.Phone;
        RfGitHub.Text = p.GithubUrl; RfLinkedIn.Text = p.LinkedinUrl; RfEdu.Text = p.CollegeDegree;
        ResumeFormBox.Visibility = ResumeFormBox.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    });
    private void CancelResumeForm_Click(object s, RoutedEventArgs e) => ResumeFormBox.Visibility = Visibility.Collapsed;
    private void MakeResumePdf_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        ArtifactEngine.UpdateUserProfile(_b, new Dictionary<string, string>
        {
            ["full_name"] = RfName.Text, ["headline"] = RfHead.Text, ["email"] = RfEmail.Text,
            ["phone"] = RfPhone.Text, ["github_url"] = RfGitHub.Text, ["linkedin_url"] = RfLinkedIn.Text,
            ["college_degree"] = RfEdu.Text
        });
        var dlg = new Microsoft.Win32.SaveFileDialog { FileName = "Resume_1Page.pdf", Filter = "PDF file|*.pdf" };
        if (dlg.ShowDialog() != true) return;
        var art = ArtifactEngine.GenerateArtifact(_b, "resume_1page", outputPdfPath: dlg.FileName);
        ResumeFormBox.Visibility = Visibility.Collapsed;
        AbText.Text = art.Markdown; AbBox.Visibility = Visibility.Visible;
        Say($"Saved {art.PdfPages}-page resume PDF to {Path.GetFileName(dlg.FileName)}");
    });

    private record AuditRow(long Id, string Line, bool CanUndo);
    private void AuditToggle_Click(object s, RoutedEventArgs e)
    {
        AuditBox.Visibility = AuditBox.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
        if (AuditBox.Visibility == Visibility.Visible) LoadAudit();
    }
    private void LoadAudit() => Try(() =>
    {
        var list = KnowledgeGraph.GetAuditLog(_b, 15).Select(a => new AuditRow(a.Id, $"[{a.Ts}] {a.Actor}: {a.Op} on {a.TargetTable}:{a.TargetId}{(a.RolledBack ? " (undone)" : "")}", !a.RolledBack && a.Op != "rollback")).ToList();
        AuditList.ItemsSource = list;
    });
    private void AuditUndo_Click(object s, RoutedEventArgs e) => Try(() => { Say(KnowledgeGraph.Rollback(_b, (long)((Button)s).Tag, "user")); LoadAudit(); });

    // ---- search by meaning ----
    private bool _learning; private CancellationTokenSource? _getting; private string _learned = "";
    private void ShowMeaning()
    {
        if (_getting != null) return; MeanBtn.Content = Meaning.Ready ? "Remove it" : $"Get it, {Meaning.Megabytes} MB";
        MeanInfo.Text = Meaning.Ready ? _learned == "" ? "On. Finds chats about the same thing even when the words differ." : _learned : "Finds chats about the same thing even when the words differ. A small free model is downloaded once and runs on this PC. Your chats stay here.";
    }
    private async void Mean_Click(object s, RoutedEventArgs e)
    {
        if (_getting != null) { _getting.Cancel(); return; }
        if (Meaning.Ready) { if (_learning) { Say("Pebbles is still learning your chats. Try again when it is done."); return; } Try(() => { MeaningHost.Close(); Meaning.Remove(_b); _learned = ""; }); ShowMeaning(); return; }
        _getting = new(); MeanBtn.Content = "Stop";
        try { await Task.Run(() => Meaning.Download(p => Dispatcher.BeginInvoke(() => { if (_getting != null) MeanInfo.Text = $"Downloading, {p}%"; }), _getting.Token)); }
        catch (OperationCanceledException) { Say("The download stopped. Press the button to try again."); } catch (Exception x) { Log.Write(x); Say(x is InvalidDataException ? x.Message : "The download did not finish. Check the internet connection."); }
        finally { _getting = null; ShowMeaning(); Learn(); }
    }
    /// <summary>Learns new chats quietly, on threads that give way to everything else on the PC.</summary>
    private void Learn()
    {
        if (_learning || !Meaning.Ready || _shutting) return; _learning = true;
        var t = new Thread(() =>
        {
            int all = 0; var said = ""; try
            {
                if (Meaning.Left(_b) == 0) return; using var m = new Meaning(1);
                m.Learn(_b, left => { all = Math.Max(all, left); if (all > 100) Dispatcher.BeginInvoke(() => { _learned = $"Learning your chats, {100 - left * 100L / all}%. You can keep working."; ShowMeaning(); }); return !_shutting; }, Meaning.Workers);
            }
            catch (Exception e) { Log.Write(e); said = "This could not start on this PC. Search by words still works."; }
            finally { _learning = false; if (!_shutting) Dispatcher.BeginInvoke(() => { _learned = said; ShowMeaning(); }); }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal }; t.Start();
    }
}
