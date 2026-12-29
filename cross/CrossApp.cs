using System.Diagnostics;
using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Pebbles.Models;
using Pebbles.Services;

namespace Pebbles.Cross;

/// <summary>The window for macOS and Linux. It uses the same memory, search and permissions as the Windows app, with fewer pages.</summary>
public class CrossApp : Application
{
    public static int Start(string[] args) => AppBuilder.Configure<CrossApp>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args);
    public override void Initialize() { Name = "Pebbles"; RequestedThemeVariant = ThemeVariant.Light; var t = new Avalonia.Themes.Fluent.FluentTheme(); t.Palettes[ThemeVariant.Light] = new Avalonia.Themes.Fluent.ColorPaletteResources { Accent = Color.Parse("#16776F") }; Styles.Add(t); foreach (var (k, c) in new[] { ("SystemControlHighlightListAccentLowBrush", "#D4EBE3"), ("SystemControlHighlightListAccentMediumBrush", "#D4EBE3"), ("SystemControlHighlightListAccentHighBrush", "#C6E3D9"), ("SystemControlHighlightListLowBrush", "#EDF7F3"), ("SystemControlHighlightListMediumBrush", "#E3F1EC"), ("ButtonBackgroundPointerOver", "#D9ECE5"), ("ButtonBackgroundPressed", "#CBE4DB") }) Resources[k] = Brush.Parse(c); }
    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime d)
        {
            var w = new CrossWindow(); d.MainWindow = w;
            if (AppPaths.IsTest && Environment.GetEnvironmentVariable("PEBBLES_SHOTS") is { Length: > 0 } dir) { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Position = new(-6000, 0); w.ShowActivated = false; w.ShowInTaskbar = false; _ = w.Pictures(dir, () => d.Shutdown()); }
        }
        base.OnFrameworkInitializationCompleted();
    }
}

public class CrossWindow : Window
{
    private const string Repo = "https://github.com/sambhav2405/pebbles";
    private static readonly IBrush Ink = Brush.Parse("#0F2623"), Soft = Brush.Parse("#506B67"), Teal = Brush.Parse("#0B4A42"), Teal2 = Brush.Parse("#0F766E"), Side = Brush.Parse("#E6F1ED"), Line = Brush.Parse("#DCE8E4");
    private readonly Brain _b = new(); private readonly ContentControl _page = new(); private readonly TextBlock _say = Text("", 13, Soft);
    private readonly TextBox _find = new() { Watermark = "Search every AI chat, in any language", FontSize = 16, Padding = new(14, 11), CornerRadius = new(10) };
    private readonly ListBox _chats = new() { Background = Brushes.Transparent };
    private readonly StackPanel _read = new() { Spacing = 10, Margin = new(20, 16) }; private readonly TextBlock _count = Text("", 13, Soft);
    private Control? _browse; private readonly WrapPanel _only = new() { IsVisible = false, Margin = new(0, 12, 0, 0) }; private readonly StackPanel _talk = new() { Spacing = 12 }; private readonly Dictionary<string, Action> _go = new(); private Control? _askPage; private int _turn; private string _project = "";

    public CrossWindow()
    {
        Title = "Pebbles"; Width = 1120; Height = 720; MinWidth = 760; MinHeight = 480; Background = Brush.Parse("#F2F6F5");
        using (var i = Assembly.GetExecutingAssembly().GetManifestResourceStream("pebbles.ico")) if (i != null) Icon = new WindowIcon(i);
        var nav = new StackPanel { Spacing = 4, Margin = new(4, 0) }; var low = new StackPanel { Spacing = 4, Margin = new(4, 0, 4, 10) }; var all = new List<Button>();
        void Item(Panel where, string n, string icon, Func<Control> go)
        {
            var bar = new Border { Width = 3, Height = 18, CornerRadius = new(2), Background = Teal2, Margin = new(0, 0, 6, 0), Opacity = 0 };
            var b = new Button { Tag = bar, HorizontalAlignment = HorizontalAlignment.Stretch, Height = 46, Padding = new(12, 0), CornerRadius = new(11), BorderThickness = new(1), Background = Brushes.Transparent, BorderBrush = Brushes.Transparent, HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center,
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { bar, new Avalonia.Controls.Shapes.Path { Data = Geometry.Parse(icon), Stroke = Teal2, StrokeThickness = 1.6, StrokeLineCap = PenLineCap.Round, StrokeJoin = PenLineJoin.Round, Width = 24, Height = 24, RenderTransform = new ScaleTransform(0.86, 0.86) }, new TextBlock { Text = n, FontSize = 15, FontWeight = FontWeight.Medium, Foreground = Ink, Margin = new(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } } } };
            Avalonia.Automation.AutomationProperties.SetName(b, n); all.Add(b); where.Children.Add(b);
            _go[n] = () => { foreach (var o in all) { o.Background = o == b ? Brushes.White : Brushes.Transparent; o.BorderBrush = o == b ? Line : Brushes.Transparent; ((Border)o.Tag!).Opacity = o == b ? 1 : 0; } _page.Content = go(); }; b.Click += (_, _) => _go[n]();
        }
        Item(nav, "Ask", "M4 4 H17 A2 2 0 0 1 19 6 V13 A2 2 0 0 1 17 15 H10 L6 19 V15 H4 A2 2 0 0 1 2 13 V6 A2 2 0 0 1 4 4 Z M6 8 H15 M6 11 H12", AskPage); Item(nav, "Chats", "M10 3 A7 7 0 1 1 9.99 3 Z M15.2 15.2 L21 21", Browse); Item(nav, "Projects", "M3 6 A1.5 1.5 0 0 1 4.5 4.5 H9 L11 7 H19.5 A1.5 1.5 0 0 1 21 8.5 V18 A1.5 1.5 0 0 1 19.5 19.5 H4.5 A1.5 1.5 0 0 1 3 18 Z", Projects);
        Item(low, "User guide", "M6 3 H19 V21 H6 A2 2 0 0 1 4 19 V5 A2 2 0 0 1 6 3 Z M4 18 A2 2 0 0 1 6 16.5 H19 M8 7 H15", Guide); Item(low, "Settings", "M12 8.5 A3.5 3.5 0 1 1 11.99 8.5 Z M12 2.5 V5 M12 19 V21.5 M2.5 12 H5 M19 12 H21.5 M5.3 5.3 L7 7 M17 17 L18.7 18.7 M5.3 18.7 L7 17 M17 7 L18.7 5.3", () => Setup());
        Control Stone(double w, double h, double x, double y, string c) { var e = new Avalonia.Controls.Shapes.Ellipse { Width = w, Height = h, Fill = Brush.Parse(c) }; Canvas.SetLeft(e, x); Canvas.SetTop(e, y); return e; }
        var logo = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Margin = new(18, 26, 0, 22), Children = { new Canvas { Width = 31, Height = 30, Children = { Stone(11, 8, 10, 1, "#5DB89D"), Stone(16, 11, 15, 9, "#1C7F74"), Stone(20, 14, 0, 15, "#0B4A42") } }, Text("Pebbles", 23, Ink, true) } };
        _count.Margin = new(18, 0, 0, 16); var foot = new StackPanel { Children = { low, _count } }; var side = new DockPanel { Background = Side, Width = 216 }; DockPanel.SetDock(logo, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom); side.Children.Add(logo); side.Children.Add(foot); side.Children.Add(nav);
        _say.Margin = new(28, 6, 24, 10); DockPanel.SetDock(side, Dock.Left); DockPanel.SetDock(_say, Dock.Bottom); Content = new DockPanel { Children = { side, _say, _page } };
        _find.TextChanged += (_, _) => Show(300);
        _chats.ItemTemplate = new FuncDataTemplate<Chat>((c, _) => c == null ? null : new StackPanel { Spacing = 2, Margin = new(0, 3), Children = { Text(c.Title, 14, Ink, true, 1), Text(c.Line2, 13, Soft, false, 2), Text($"{c.From}, {c.Project}, {c.Updated:d MMM yyyy}", 12, Soft, false, 1) } });
        _chats.SelectionChanged += (_, _) => { if (_chats.SelectedItem is Chat c) Open(c); };
        _go["Chats"](); Opened += async (_, _) => { if (_b.List(limit: 1).Count == 0) _say.Text = "Looking for AI chats on this computer…"; Show(0); await Scan(); if (_b.List(limit: 1).Count == 0) _say.Text = "No chats found yet. Use Claude Code, Codex, Antigravity or Gemini CLI, or add the browser extension under Settings."; };
        DispatcherTimer.Run(() => { _ = Scan(); return true; }, TimeSpan.FromMinutes(2));
    }
    /// <summary>For the tests and the guide: every page as a picture, with made-up chats.</summary>
    public async Task Pictures(string dir, Action done)
    {
        void Snap(string n) { var c = (Control)Content!; var b = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height)); b.Render(this); b.Save(Path.Combine(dir, n + ".png")); }
        try
        {
            for (int i = 0; i < 100 && _chats.ItemCount == 0; i++) await Task.Delay(200); _chats.SelectedIndex = 0; await Task.Delay(1200); Snap("cross-chats");
            foreach (var n in new[] { "Projects", "User guide", "Settings", "Ask" }) { _go[n](); await Task.Delay(800); Snap("cross-" + n.ToLower().Replace("user ", "")); }
            await Answer("How do customers sign in now?"); await Task.Delay(500); Snap("cross-answer");
        }
        finally { done(); }
    }
    private static TextBlock Text(string t, double size, IBrush c, bool bold = false, int lines = 0) => new() { Text = t, FontSize = size, Foreground = c, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap, MaxLines = lines, TextTrimming = lines > 0 ? TextTrimming.CharacterEllipsis : TextTrimming.None };
    private static Button Btn(string t, Action a, bool main = false) { var b = new Button { Content = t, MinHeight = 38, VerticalContentAlignment = VerticalAlignment.Center, Padding = new(16, 8), CornerRadius = new(9), Background = main ? Teal : Side, Foreground = main ? Brushes.White : Teal, FontWeight = FontWeight.SemiBold }; if (main) { b.Resources["ButtonBackgroundPointerOver"] = Teal2; b.Resources["ButtonForegroundPointerOver"] = Brushes.White; b.Resources["ButtonBackgroundPressed"] = Teal; b.Resources["ButtonForegroundPressed"] = Brushes.White; } b.Click += (_, _) => a(); return b; }
    private static Border Card(Control c) => new() { Child = c, Background = Brushes.White, BorderBrush = Line, BorderThickness = new(1), CornerRadius = new(14) };
    private void Try(Action a) { try { a(); } catch (Exception e) { Log.Write(e); _say.Text = e.Message; } }
    private static void Web(string url) => Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    private async void Copy(string t, string say) { if (Clipboard is { } c) { await c.SetTextAsync(t); _say.Text = say; } }
    private bool _busy, _getting;
    private async Task Scan()
    {
        if (_busy) return; _busy = true;
        try { var r = await Task.Run(() => new Importer(_b).Run()); if (r is { NewMessages: > 0 } || _count.Text == "") { Show(0); _say.Text = ""; } } catch (Exception e) { Log.Write(e); _say.Text = "Some chats could not be read: " + e.Message; } finally { _busy = false; }
    }

    private Control Browse()
    {
        if (_browse != null) return _browse;
        var g = new Grid { Margin = new(28, 24, 24, 0), RowDefinitions = new("Auto,Auto,*"), ColumnDefinitions = new("4*,5*") }; Grid.SetColumnSpan(_find, 2); g.Children.Add(_find); Grid.SetRow(_only, 1); Grid.SetColumnSpan(_only, 2); g.Children.Add(_only);
        void Put(Control c, int col, Thickness m) { c.Margin = m; Grid.SetRow(c, 2); Grid.SetColumn(c, col); g.Children.Add(c); }
        Put(Card(_chats), 0, new(0, 14, 0, 0)); Put(Card(new ScrollViewer { Content = _read }), 1, new(14, 14, 0, 0)); _read.Children.Add(Text("Choose a chat to read it.", 14, Soft)); return _browse = g;
    }
    private void Only(string project) { _project = project; _only.Children.Clear(); _only.IsVisible = project != ""; if (project != "") _only.Children.Add(Btn($"Only {project}. Show all", () => Only(""))); Show(0); }
    private Control Projects()
    {
        var w = new WrapPanel(); foreach (var p in _b.Projects()) { var b = new Button { Width = 252, MinHeight = 84, Margin = new(0, 0, 14, 14), Padding = new(18, 14), CornerRadius = new(14), Background = Brushes.White, BorderBrush = Line, BorderThickness = new(1), HorizontalContentAlignment = HorizontalAlignment.Left, Content = new StackPanel { Spacing = 4, Children = { Text(p.Name, 16, Ink, true, 1), Text($"{p.Info}, last {p.Updated:d MMM yyyy}", 13, Soft) } } }; b.Click += (_, _) => { Only(p.Name); _go["Chats"](); }; w.Children.Add(b); }
        return Page("Projects", w);
    }
    private Control AskPage()
    {
        if (_askPage != null) return _askPage;
        var box = new TextBox { Watermark = "Ask about anything from your AI chats", FontSize = 16, Padding = new(18, 14), CornerRadius = new(11), BorderBrush = Brush.Parse("#9CCBBD") }; void Go() { var q = box.Text?.Trim() ?? ""; if (q == "") return; box.Text = ""; _ = Answer(q); }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) Go(); }; var ask = Btn("Ask", Go, true); ask.Width = 98; ask.Height = 50; ask.HorizontalContentAlignment = HorizontalAlignment.Center; ask.Margin = new(10, 0, 0, 0);
        var row = new DockPanel { MaxWidth = 860 }; DockPanel.SetDock(ask, Dock.Right); row.Children.Add(ask); row.Children.Add(box); var note = Text("You see the parts of your chats that fit. No AI model is used here.", 13, Soft); note.Margin = new(2, 8, 0, 0);
        var under = new StackPanel { MaxWidth = 860, Margin = new(28, 10, 28, 4), Children = { row, note } }; var title = Text("Ask", 27, Ink, true); title.Margin = new(28, 24, 0, 10); DockPanel.SetDock(title, Dock.Top); DockPanel.SetDock(under, Dock.Bottom);
        _talk.MaxWidth = 860; _talk.Margin = new(28, 0); var start = new StackPanel { Spacing = 10, Width = 480, Margin = new(0, 110, 0, 0), Children = { new TextBlock { Text = "Your memory answers", FontSize = 24, FontWeight = FontWeight.SemiBold, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center }, new TextBlock { Text = "Answers come from your own chats. Any language works.", FontSize = 15, Foreground = Soft, HorizontalAlignment = HorizontalAlignment.Center, Margin = new(0, 0, 0, 8) } } };
        foreach (var q in new[] { "What did I work on this week?", "Which decisions did I make for my projects?" }) { var b = Btn(q, () => _ = Answer(q)); b.HorizontalAlignment = HorizontalAlignment.Stretch; b.HorizontalContentAlignment = HorizontalAlignment.Center; start.Children.Add(b); } _talk.Children.Add(start);
        return _askPage = new DockPanel { Children = { title, under, new ScrollViewer { Content = _talk } } };
    }
    private async Task Answer(string q)
    {
        _talk.Children.Clear(); _talk.Children.Add(new Border { Background = Side, CornerRadius = new(12), Padding = new(16, 10), HorizontalAlignment = HorizontalAlignment.Right, Child = Text(q, 15, Ink) });
        try
        {
            var (s, l, _) = await Task.Run(() => new Ask(_b).Find(q, new())); if (s.Count == 0) { _talk.Children.Add(Text("Nothing in your chats fits. Try a name or a rare word.", 15, Soft)); return; }
            foreach (var x in s.Take(5)) _talk.Children.Add(Card(new StackPanel { Margin = new(18, 14), Spacing = 8, Children = { new SelectableTextBlock { Text = x.Text.Length > 700 ? x.Text[..700] + "…" : x.Text, FontSize = 15, Foreground = Ink, TextWrapping = TextWrapping.Wrap }, new WrapPanel { Children = { Btn($"{x.Chat.Title}, {x.Chat.Project}, {x.At:d MMM yyyy}", () => { _go["Chats"](); Open(x.Chat, true); }) } } } }));
        }
        catch (Exception e) { Log.Write(e); _say.Text = e.Message; }
    }
    private Control Guide() => Page("User guide", new[] { ("Find a chat", "Open Chats and type words you remember, in English, Hindi or Hinglish."), ("Let your AI use it", "Settings, AI apps, Connect. Restart that app once, then say: \"The login feature we built earlier, show me every change.\""), ("Go on in another AI", "Open a chat and press Copy for another AI. Paste it there."), ("Save website chats", "Settings, Website chats. Add the browser extension once.") }.Select(x => (Control)Card(new StackPanel { Margin = new(18, 14), Spacing = 4, Children = { Text(x.Item1, 16, Ink, true), Text(x.Item2, 14, Soft) } })).Append(new WrapPanel { Children = { Btn("Open the full guide", () => Web(Repo + "/blob/main/docs/USER_GUIDE.md")) } }).ToArray());
    private Control Tabs(string now, params Control[] c)
    {
        var w = new WrapPanel { Margin = new(0, 0, 0, 8) }; foreach (var (n, go) in new (string, Func<Control>)[] { ("AI apps", () => Setup()), ("Who can read what", Rights), ("Website chats", Sites), ("Local AI", Local), ("This app", About) })
        { var b = new Button { Content = new StackPanel { Spacing = 6, Children = { Text(n, 14, n == now ? Teal : Soft, n == now), new Border { Height = 2, Background = n == now ? Teal2 : Brushes.Transparent } } }, Background = Brushes.Transparent, Padding = new(0, 6), Margin = new(0, 0, 24, 0) }; b.Click += (_, _) => _page.Content = go(); w.Children.Add(b); }
        return Page("Settings", c.Prepend(w).ToArray());
    }
    private async void Show(int wait)
    {
        int t = ++_turn; await Task.Delay(wait); if (t != _turn) return; string q = _find.Text?.Trim() ?? "", p = _project;
        try
        {
            var (l, n) = await Task.Run(() => (q == "" ? p == "" ? _b.List(limit: 200) : _b.List("c.project=$p", 1000, ("$p", p)) : Evidence.Chats(_b, q, 80, p, out _), _b.List().Count)); if (t != _turn) return;
            _chats.ItemsSource = l; _count.Text = $"{n:N0} chats";
        }
        catch (Exception e) { Log.Write(e); _say.Text = e.Message; }
    }
    private async void Open(Chat c, bool any = false)
    {
        var l = await Task.Run(() => _b.Messages(c.Id)); if (!any && !ReferenceEquals(_chats.SelectedItem, c)) return; _read.Children.Clear(); _read.Children.Add(Text(c.Title, 18, Ink, true)); _read.Children.Add(Text($"{c.Project}, {c.From}, {c.Updated:d MMM yyyy}, {l.Count} messages", 13, Soft));
        _read.Children.Add(new WrapPanel { Children = { Btn("Copy for another AI", async () => { try { Copy(await Task.Run(() => new CodeLinks(_b).Handoff(c)), "Copied. Paste it into the other AI."); } catch (Exception e) { Log.Write(e); _say.Text = e.Message; } }, true) } });
        foreach (var m in l.Take(400)) _read.Children.Add(new Border { Background = m.Role == "user" ? Brush.Parse("#EAF6F1") : Brushes.Transparent, CornerRadius = new(10), Padding = new(12, 9), Child = new StackPanel { Spacing = 3, Children = { Text(m.Role == "user" ? "You" : "AI", 12, Teal, true), new SelectableTextBlock { Text = m.Text, FontSize = 14, Foreground = Ink, TextWrapping = TextWrapping.Wrap } } } });
        if (l.Count > 400) _read.Children.Add(Text($"The first 400 of {l.Count} messages are shown.", 13, Soft));
    }
    private static Control Page(string title, params Control[] c) { var s = new StackPanel { Spacing = 10, Margin = new(28, 22), MaxWidth = 840, HorizontalAlignment = HorizontalAlignment.Left }; s.Children.Add(Text(title, 27, Ink, true)); s.Children.AddRange(c); return new ScrollViewer { Content = s }; }
    private Control Setup()
    {
        var l = new List<Control> { Text("Connect your AI apps", 16, Ink, true), Text("Connect an app once and restart it. Then ask it: \"The login feature we built earlier, show me every change.\"", 14, Soft) }; var apps = Connect.Apps().Where(a => a.Installed).ToList();
        if (apps.Count == 0) l.Add(Text("None of the supported AI apps was found here.", 14, Soft));
        foreach (var a in apps) { var d = new DockPanel { Width = 560, HorizontalAlignment = HorizontalAlignment.Left }; var b = Btn(a.Connected ? "Connect again" : "Connect", () => Try(() => { Connect.Add(a); _page.Content = Setup(); _say.Text = $"{a.Name} is connected. Restart it."; })); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); var t = Text(a.Name + (a.Connected ? ", connected" : ""), 14, Ink); t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t); l.Add(d); }
        l.Add(new WrapPanel { Children = { Btn("Copy setup text for another app", () => Copy(Connect.Manual(), "Copied. Paste it into the MCP settings of that app.")) } });
        return Tabs("AI apps", l.ToArray());
    }
    private Control Sites()
    {
        var l = new List<Control>();
        l.Add(Text("Save website chats", 16, Ink, true)); l.Add(Text(Browser.LastSaved is { } at ? $"Working. Last chat saved {at:d MMM, HH:mm}." : "The browser extension saves chats from ChatGPT, Claude, Gemini and others on this computer.", 14, Soft));
        var br = Browser.Installed(); if (br.Count == 0) l.Add(Text("Chrome, Edge, Brave or Chromium was not found.", 14, Soft));
        else l.Add(new WrapPanel { Children = { Btn("Set up the extension", () => Try(() => { Browser.Register(); Copy(Browser.Folder, "The folder is copied."); _page.Content = Page("Browser extension", Text($"1. Open {br[0].Page} in your browser.\n2. Turn on Developer mode.\n3. Press Load unpacked and choose this folder:\n{Browser.Folder}", 14, Ink), Btn("Back", () => _page.Content = Sites())); })) } });
        return Tabs("Website chats", l.ToArray());
    }
    private Control Local()
    {
        var l = new List<Control>(); if (OperatingSystem.IsMacOS() && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64) return Tabs("Local AI", Text("The search model has no build for Intel Macs. Search by words works.", 14, Soft));
        l.Add(Text("Search by meaning", 16, Ink, true)); l.Add(Text(Meaning.Ready ? "Ready." : $"Finds chats even when the words differ. A free model of {Meaning.Megabytes} MB is downloaded once from huggingface.co and runs here.", 14, Soft));
        if (!Meaning.Ready) l.Add(new WrapPanel { Children = { Btn("Get it", async () => { if (_getting) return; _getting = true; try { await Task.Run(() => Meaning.Download(p => Dispatcher.UIThread.Post(() => _say.Text = $"Downloading, {p}%"))); _say.Text = "Search by meaning is ready."; } catch (Exception e) { Log.Write(e); _say.Text = "The download did not work: " + e.Message; } finally { _getting = false; } }) } });
        return Tabs("Local AI", l.ToArray());
    }
    private Control Rights()
    {
        var l = new List<Control> { Text("A new AI app sees only technical chats. Tick more only if you want it to read more.", 14, Soft) }; var a = Access.Load(); foreach (var c in Connect.Apps().Where(c => c.Connected)) a.TryAdd(c.Name, Access.Start.ToList());
        if (a.Count == 0) l.Add(Text("No AI app is connected yet.", 14, Soft));
        foreach (var app in a.Keys.Order()) { var w = new WrapPanel(); foreach (var part in Sections.All.Where(x => x != Sections.Personal)) { var c = new CheckBox { Content = char.ToUpper(part[0]) + part[1..], IsChecked = Access.Of(app).Contains(part), Margin = new(0, 0, 18, 0) }; c.IsCheckedChanged += (_, _) => Try(() => { var s = Access.Of(app); if (c.IsChecked == true) s.Add(part); else s.Remove(part); Access.Set(app, s); }); w.Children.Add(c); } l.Add(Text(app, 15, Ink, true)); l.Add(w); }
        l.Add(Text("Personal chats are never given to an AI app from here.", 13, Soft)); l.Add(Text("On this system the key for locked chats is a file that only your user account may read. A program that runs as you could read it too.", 13, Soft)); return Tabs("Who can read what", l.ToArray());
    }
    private Control About() => Tabs("This app", Text($"Pebbles {Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)}", 15, Ink, true), Text("Free and open source. Copyright 2026 Sambhav Jain. The version for macOS and Linux has Ask, chats, search, projects and the connection to your AI apps. Written answers, the vault, teams, the map and the phone app need Windows for now.", 14, Soft),
        new WrapPanel { Children = { Btn("Privacy policy", () => Web(Repo + "/blob/main/PRIVACY.md")), Btn("Licence", () => Web(Repo + "/blob/main/LICENSE")), Btn("New versions", () => Web(Repo + "/releases/latest")), Btn("Report a problem", () => Web(Repo + "/issues/new")) } });
}
