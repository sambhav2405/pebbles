using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Pebbles.Services;

namespace Pebbles;

public partial class MainWindow
{
    private record MilestoneRow(string Line, JourneyMilestone M);
    private JourneyReport? _journey;
    private bool _journeySync;

    private void PopulateJourneyPicker(string selected)
    {
        _journeySync = true;
        try
        {
            var names = new List<string> { "All projects" };
            names.AddRange(_b.Projects().Where(p => p.Name != Brain.Unsorted && !Topics.Is(p.Name)).Select(p => p.Name));
            JourneyProjectPick.ItemsSource = names;
            JourneyProjectPick.SelectedItem = names.Contains(selected) ? selected : "All projects";
        }
        finally { _journeySync = false; }
    }

    private void JourneyProjectPick_Changed(object s, SelectionChangedEventArgs e)
    {
        if (_journeySync || JourneyProjectPick.SelectedItem is not string name) return;
        if (name == "All projects") AllJourney_Click(s, e);
        else { _project = name; ProjectJourney_Click(s, e); }
    }

    private void JourneyBack_Click(object s, RoutedEventArgs e)
    {
        JourneyView.Visibility = Visibility.Collapsed;
        Browse.Visibility = Visibility.Visible;
    }

    private async void ProjectJourney_Click(object s, RoutedEventArgs e)
    {
        if (_project == "") return;
        Browse.Visibility = Visibility.Collapsed;
        JourneyView.Visibility = Visibility.Visible;
        PopulateJourneyPicker(_project);
        JourneyTitle.Text = _project;
        JourneySub.Text = "Loading journey...";
        JourneySavePngBtn.Visibility = Visibility.Visible;
        JRightTitle.Text = "Milestones";

        var cached = JourneyService.GetCached(_b, _project);
        if (cached != null) RenderJourney(cached, animate: true);

        var proj = _project;
        var fresh = await Task.Run(() => JourneyService.Compute(_b, proj));
        if (JourneyView.IsVisible && JourneyTitle.Text == proj && (cached == null || fresh.Signature != cached.Signature))
            RenderJourney(fresh, animate: cached == null);
    }

    private async void AllJourney_Click(object s, RoutedEventArgs e)
    {
        Browse.Visibility = Visibility.Collapsed;
        JourneyView.Visibility = Visibility.Visible;
        PopulateJourneyPicker("All projects");
        JourneyTitle.Text = "All projects";
        JourneySub.Text = "Loading cached totals...";
        JourneySavePngBtn.Visibility = Visibility.Collapsed;
        JRightTitle.Text = "Projects by hours";

        var projects = _b.Projects().Where(p => p.Name != Brain.Unsorted && !Topics.Is(p.Name)).Select(p => p.Name).ToList();
        var cachedList = await Task.Run(() => projects.Select(n => JourneyService.GetCached(_b, n)).Where(r => r != null).Cast<JourneyReport>().OrderByDescending(r => r.HoursWorked).ToList());
        if (JourneyView.IsVisible && JourneyTitle.Text == "All projects" && cachedList.Count > 0)
            RenderJourney(BuildAllJourney(cachedList, projects.Count), animate: true);

        var freshList = await Task.Run(() =>
        {
            var bag = new System.Collections.Concurrent.ConcurrentBag<JourneyReport>();
            Parallel.ForEach(projects, new ParallelOptions { MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 2, 1, 4) }, n =>
            {
                bag.Add(JourneyService.Compute(_b, n));
            });
            return bag.OrderByDescending(r => r.HoursWorked).ToList();
        });

        if (JourneyView.IsVisible && JourneyTitle.Text == "All projects")
            RenderJourney(BuildAllJourney(freshList, projects.Count), animate: cachedList.Count == 0);
    }

    private static JourneyReport BuildAllJourney(List<JourneyReport> list, int projectCount)
    {
        var earliest = list.Where(r => r.StartedDate != "").OrderBy(r => DateTime.TryParse(r.StartedDate, out var d) ? d : DateTime.MaxValue).FirstOrDefault();
        var agg = new JourneyReport
        {
            Project = "All projects",
            StartedDate = earliest?.StartedDate ?? "-",
            StartedFrom = $"{projectCount} projects",
            StartedAgo = earliest?.StartedAgo ?? "",
            HoursWorked = Math.Round(list.Sum(r => r.HoursWorked), 1),
            Chats = list.Sum(r => r.Chats),
            Messages = list.Sum(r => r.Messages),
            Commits = list.Sum(r => r.Commits),
            ActiveDays = list.SelectMany(r => r.Days.Select(d => d.Date)).Distinct().Count(),
            LongestStreak = list.Count > 0 ? list.Max(r => r.LongestStreak) : 0,
            LinesNow = list.Sum(r => r.LinesNow),
            LinesAdded = list.Sum(r => r.LinesAdded),
            LinesDeleted = list.Sum(r => r.LinesDeleted),
            LinesInChats = list.Sum(r => r.LinesInChats),
            HasGit = list.Any(r => r.HasGit),
            TopApp = list.SelectMany(r => r.Apps).GroupBy(a => a.App).OrderByDescending(g => g.Sum(x => x.Messages)).Select(g => g.Key).FirstOrDefault() ?? "",
            BusiestHour = list.Where(r => r.Messages > 0).GroupBy(r => r.BusiestHour).OrderByDescending(g => g.Sum(x => x.Messages)).Select(g => g.Key).FirstOrDefault(),
            Languages = list.SelectMany(r => r.Languages).GroupBy(l => l.Language).Select(g => new JourneyLangStat(g.Key, g.Sum(x => x.Lines))).OrderByDescending(l => l.Lines).ToList(),
            Apps = list.SelectMany(r => r.Apps).GroupBy(a => a.App).Select(g => new JourneyAppStat(g.Key, g.Sum(x => x.Chats), g.Sum(x => x.Messages), g.Sum(x => x.CodeLines))).OrderByDescending(a => a.Messages).ToList(),
            Days = list.SelectMany(r => r.Days).GroupBy(d => d.Date).Select(g => new JourneyDay(g.Key, Math.Round(g.Sum(x => x.Hours), 2), g.Sum(x => x.Chats), g.Sum(x => x.Lines))).OrderBy(d => d.Date).ToList(),
        };
        foreach (var r in list)
            foreach (var kv in r.MonthlyHours)
                agg.MonthlyHours[kv.Key] = agg.MonthlyHours.GetValueOrDefault(kv.Key) + kv.Value;
        agg.Milestones = list.Select(r => new JourneyMilestone("proj", $"{r.Project} · about {r.HoursWorked:0.#} h · {r.Chats} chats", r.StartedDate, "", "")).Take(12).ToList();
        return agg;
    }

    private void RenderJourney(JourneyReport r, bool animate)
    {
        _journey = r;
        JourneySub.Text = r.StillCounting ? "Still counting large repository (>50,000 files)." : (r.HasGit ? "From chats, Git history, and source files" : "No git history — from chats and source files");
        JStarted.Text = r.StartedDate == "" ? "-" : r.StartedDate;
        JStartedSub.Text = r.StartedFrom == "" ? "" : $"{r.StartedAgo} ({r.StartedFrom})";
        JHoursSub.Text = r.ActiveDays > 0 ? $"{r.ActiveDays} active days · streak {r.LongestStreak}d" : "";
        JLinesSub.Text = (r.HasGit ? $"Written: +{r.LinesAdded:N0} / -{r.LinesDeleted:N0}\n" : "No git history\n") + $"In chats (talked about): {r.LinesInChats:N0}";
        JChatsSub.Text = $"{r.Messages:N0} messages";
        JSmallStats.Text = $"Commits: {r.Commits:N0}  ·  Top AI: {(r.TopApp == "" ? "-" : r.TopApp)}  ·  Busiest hour: {r.BusiestHour:00}:00";

        if (animate && SystemParameters.ClientAreaAnimation)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var dt = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            dt.Tick += (_, _) =>
            {
                double t = Math.Min(1.0, sw.Elapsed.TotalSeconds / 0.6);
                JHours.Text = $"about {r.HoursWorked * t:0.#} h";
                JLinesNow.Text = $"{(int)(r.LinesNow * t):N0} now";
                JChats.Text = $"{(int)(r.Chats * t):N0}";
                if (t >= 1.0) dt.Stop();
            };
            dt.Start();
        }
        else
        {
            JHours.Text = $"about {r.HoursWorked:0.#} h";
            JLinesNow.Text = $"{r.LinesNow:N0} now";
            JChats.Text = $"{r.Chats:N0}";
        }

        DrawCalendar(r);
        DrawMonths(r);
        DrawStackedBar(JLangCanvas, JLangLegend, r.Languages.Select(l => (l.Language, l.Lines)).ToList());
        DrawStackedBar(JAppCanvas, JAppLegend, r.Apps.Select(a => (a.App, a.Messages)).ToList());
        JMilestones.ItemsSource = r.Milestones.Select(m => new MilestoneRow($"{m.Date} · {m.Label}", m)).ToList();
    }

    private void DrawCalendar(JourneyReport r)
    {
        JCalCanvas.Children.Clear();
        var byDate = r.Days.ToDictionary(d => d.Date, d => d);
        double maxH = Math.Max(0.5, r.Days.Count > 0 ? r.Days.Max(d => d.Hours) : 1.0);
        var end = DateTime.Today;
        int weeks = 26;
        var start = end.AddDays(-(weeks * 7 - 1) - (int)end.DayOfWeek);
        int cell = 13, gap = 3;
        JCalCanvas.Width = weeks * (cell + gap);
        for (int w = 0; w < weeks; w++)
        {
            for (int d = 0; d < 7; d++)
            {
                var dt = start.AddDays(w * 7 + d);
                if (dt > end) continue;
                var dk = dt.ToString("yyyy-MM-dd");
                byDate.TryGetValue(dk, out var info);
                double hrs = info?.Hours ?? 0;
                double ratio = hrs <= 0 ? 0 : Math.Clamp(hrs / maxH, 0.2, 1.0);
                var fill = hrs <= 0
                    ? Color.FromRgb(234, 242, 239)
                    : Color.FromRgb((byte)(190 - 155 * ratio), (byte)(228 - 110 * ratio), (byte)(218 - 120 * ratio));
                var rect = new Rectangle
                {
                    Width = cell, Height = cell, RadiusX = 3, RadiusY = 3,
                    Fill = new SolidColorBrush(fill),
                    ToolTip = info != null ? $"{dk}: {info.Hours:0.0} h, {info.Chats} chats, +{info.Lines} lines" : $"{dk}: 0 h"
                };
                Canvas.SetLeft(rect, w * (cell + gap));
                Canvas.SetTop(rect, d * (cell + gap));
                JCalCanvas.Children.Add(rect);
            }
        }
    }

    private void DrawMonths(JourneyReport r)
    {
        JMonthCanvas.Children.Clear();
        var items = r.MonthlyHours.OrderBy(kv => kv.Key).TakeLast(12).ToList();
        if (items.Count == 0) return;
        double maxH = Math.Max(1.0, items.Max(x => x.Value));
        double w = 36, gap = 8;
        JMonthCanvas.Width = items.Count * (w + gap);
        for (int i = 0; i < items.Count; i++)
        {
            double bh = Math.Max(4, items[i].Value / maxH * 88);
            var rect = new Rectangle { Width = w, Height = bh, RadiusX = 4, RadiusY = 4, Fill = (Brush)FindResource("Teal"), ToolTip = $"{items[i].Key}: {items[i].Value:0.0} h" };
            Canvas.SetLeft(rect, i * (w + gap));
            Canvas.SetTop(rect, 94 - bh);
            JMonthCanvas.Children.Add(rect);
            var lbl = new TextBlock { Text = items[i].Key.Length >= 7 ? items[i].Key[5..7] : items[i].Key, FontSize = 10, Foreground = (Brush)FindResource("Soft") };
            Canvas.SetLeft(lbl, i * (w + gap) + 10);
            Canvas.SetTop(lbl, 98);
            JMonthCanvas.Children.Add(lbl);
        }
    }

    private static readonly Color[] Palette = { Color.FromRgb(18, 108, 94), Color.FromRgb(42, 148, 130), Color.FromRgb(102, 186, 170), Color.FromRgb(158, 212, 200), Color.FromRgb(198, 224, 218) };
    private void DrawStackedBar(Canvas canvas, TextBlock legend, List<(string Name, int Val)> items)
    {
        canvas.Children.Clear();
        int total = items.Sum(x => x.Val);
        if (total <= 0) { legend.Text = "None yet"; return; }
        double width = 440, x = 0;
        canvas.Width = width;
        var top = items.Take(5).ToList();
        for (int i = 0; i < top.Count; i++)
        {
            double segW = Math.Max(3, width * top[i].Val / total);
            var rect = new Rectangle { Width = segW, Height = 14, RadiusX = 3, RadiusY = 3, Fill = new SolidColorBrush(Palette[i % Palette.Length]), ToolTip = $"{top[i].Name}: {top[i].Val:N0}" };
            Canvas.SetLeft(rect, x); Canvas.SetTop(rect, 2);
            canvas.Children.Add(rect);
            x += segW + 2;
        }
        legend.Text = string.Join(" · ", top.Select(t => $"{t.Name} ({100 * t.Val / total}%)"));
    }

    private void JourneyMilestone_Click(object s, RoutedEventArgs e)
    {
        if (((FrameworkElement)s).DataContext is not MilestoneRow row) return;
        if (row.M.ChatId != "" && _b.Get(row.M.ChatId) is { } chat) { JourneyView.Visibility = Visibility.Collapsed; Browse.Visibility = Visibility.Visible; NavHome.IsChecked = true; Read(chat); }
        else if (row.M.CommitSha != "") Copy(row.M.CommitSha, $"Copied commit {row.M.CommitSha[..7]}");
        else if (row.M.Kind == "proj") { _project = row.M.Label.Split(" · ")[0]; ProjectJourney_Click(s, e); }
    }

    private void JourneySavePng_Click(object s, RoutedEventArgs e) => Try(() =>
    {
        if (_journey == null) return;
        var r = _journey;
        var preview = $"Save 1080 x 1350 PNG card for '{r.Project}'?\n\nShows: Project name, Started ({r.StartedDate}), Time worked (about {r.HoursWorked:0.#} h), 3 separate line counts, and calendar.\nNo chat text or file paths are included.";
        if (MessageBox.Show(this, preview, "Save as picture", MessageBoxButton.OKCancel, MessageBoxImage.Information) != MessageBoxResult.OK) return;
        var dlg = new SaveFileDialog { Filter = "PNG image|*.png", FileName = $"{string.Concat(r.Project.Split(System.IO.Path.GetInvalidFileNameChars()))}_Journey.png" };
        if (dlg.ShowDialog(this) != true) return;
        SaveJourneyPng(r, dlg.FileName);
        Say($"Saved 1080 x 1350 picture to {System.IO.Path.GetFileName(dlg.FileName)}");
    });

    public static void SaveJourneyPng(JourneyReport r, string path)
    {
        const int W = 1080, H = 1350;
        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(245, 249, 248)), null, new Rect(0, 0, W, H));
            var ink = new SolidColorBrush(Color.FromRgb(22, 36, 33));
            var teal = new SolidColorBrush(Color.FromRgb(18, 108, 94));
            var soft = new SolidColorBrush(Color.FromRgb(88, 108, 103));
            var tf = new Typeface("Segoe UI");
            void Draw(string txt, double sz, Brush br, double x, double y, bool bold = false)
            {
                var ft = new FormattedText(txt, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, bold ? new Typeface(tf.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal) : tf, sz, br, 1.0);
                dc.DrawText(ft, new Point(x, y));
            }
            Draw(r.Project, 52, ink, 72, 72, true);
            Draw($"Started {r.StartedDate} ({r.StartedAgo}, {r.StartedFrom})", 24, soft, 72, 146);
            Draw($"about {r.HoursWorked:0.#} h", 64, teal, 72, 230, true);
            Draw($"Time worked across {r.ActiveDays} active days (longest run {r.LongestStreak} days)", 22, soft, 72, 312);
            Draw($"Chats: {r.Chats:N0}   ·   Messages: {r.Messages:N0}   ·   Commits: {r.Commits:N0}", 24, ink, 72, 370);
            Draw($"Lines now in project: {r.LinesNow:N0}", 26, ink, 72, 435, true);
            Draw(r.HasGit ? $"Written over time: +{r.LinesAdded:N0} / -{r.LinesDeleted:N0}" : "Written over time: No git history", 24, soft, 72, 476);
            Draw($"Lines in chats (talked about): {r.LinesInChats:N0}", 24, soft, 72, 514);

            // Calendar grid
            var byDate = r.Days.ToDictionary(d => d.Date, d => d.Hours);
            double maxH = Math.Max(0.5, r.Days.Count > 0 ? r.Days.Max(d => d.Hours) : 1.0);
            var end = DateTime.Today; int weeks = 26, cell = 30, gap = 6;
            var start = end.AddDays(-(weeks * 7 - 1) - (int)end.DayOfWeek);
            for (int w = 0; w < weeks; w++)
                for (int d = 0; d < 7; d++)
                {
                    var dt = start.AddDays(w * 7 + d);
                    if (dt > end) continue;
                    double hrs = byDate.GetValueOrDefault(dt.ToString("yyyy-MM-dd"), 0);
                    double ratio = hrs <= 0 ? 0 : Math.Clamp(hrs / maxH, 0.2, 1.0);
                    var col = hrs <= 0 ? Color.FromRgb(225, 236, 232) : Color.FromRgb((byte)(180 - 150 * ratio), (byte)(224 - 110 * ratio), (byte)(212 - 118 * ratio));
                    dc.DrawRoundedRectangle(new SolidColorBrush(col), null, new Rect(72 + w * (cell + gap), 610 + d * (cell + gap), cell, cell), 5, 5);
                }
            Draw("Made with Pebbles", 20, soft, 72, 1260);
        }
        var rtb = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(dv);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path))!);
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
