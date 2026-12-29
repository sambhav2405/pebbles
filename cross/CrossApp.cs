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
    public override void Initialize() { Name = "Pebbles"; RequestedThemeVariant = ThemeVariant.Light; var t = new Avalonia.Themes.Fluent.FluentTheme(); t.Palettes[ThemeVariant.Light] = new Avalonia.Themes.Fluent.ColorPaletteResources { Accent = Color.Parse("#16776F") }; Styles.Add(t); }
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
    private static readonly IBrush Ink = Brush.Parse("#152B28"), Soft = Brush.Parse("#4E6763"), Teal = Brush.Parse("#0F4C45"), Side = Brush.Parse("#E6F1ED"), Line = Brush.Parse("#DCE8E4");
    private readonly Brain _b = new(); private readonly ContentControl _page = new(); private readonly TextBlock _say = Text("", 13, Soft);
    private readonly TextBox _find = new() { Watermark = "Search every AI chat, in any language", FontSize = 16, Padding = new(14, 11), CornerRadius = new(10) };
    private readonly ListBox _chats = new() { Background = Brushes.Transparent }, _projects = new() { Background = Brushes.Transparent, Width = 210 };
    private readonly StackPanel _read = new() { Spacing = 10, Margin = new(20, 16) }; private readonly TextBlock _count = Text("", 13, Soft);
    private Control? _browse; private int _turn; private string _project = "";

    public CrossWindow()
    {
        Title = "Pebbles"; Width = 1120; Height = 720; MinWidth = 760; MinHeight = 480; Background = Brush.Parse("#F2F6F5");
        using (var i = Assembly.GetExecutingAssembly().GetManifestResourceStream("pebbles.ico")) if (i != null) Icon = new WindowIcon(i);
        var nav = new StackPanel { Spacing = 4, Margin = new(12, 20) }; nav.Children.Add(new TextBlock { Text = "Pebbles", FontSize = 21, FontWeight = FontWeight.SemiBold, Foreground = Ink, Margin = new(12, 0, 0, 14) });
        foreach (var (n, go) in new (string, Func<Control>)[] { ("Chats", Browse), ("Setup", Setup), ("Who can read what", Rights), ("About", About) })
        { var b = new Button { Content = n, HorizontalAlignment = HorizontalAlignment.Stretch, MinHeight = 38, Padding = new(12, 8), CornerRadius = new(10), Foreground = Ink, FontWeight = FontWeight.SemiBold, Background = n == "Chats" ? Brushes.White : Brushes.Transparent }; b.Click += (_, _) => { foreach (var o in nav.Children.OfType<Button>()) o.Background = o == b ? Brushes.White : Brushes.Transparent; _page.Content = go(); }; nav.Children.Add(b); }
        var side = new DockPanel { Background = Side, Width = 200 }; var foot = new StackPanel { Margin = new(20, 0, 12, 16), Children = { _count } }; DockPanel.SetDock(foot, Dock.Bottom); side.Children.Add(foot); side.Children.Add(nav);
        _say.Margin = new(24, 6, 24, 10); DockPanel.SetDock(side, Dock.Left); DockPanel.SetDock(_say, Dock.Bottom); Content = new DockPanel { Children = { side, _say, _page } };
        _find.TextChanged += (_, _) => Show(300); _projects.SelectionChanged += (_, _) => { _project = (_projects.SelectedItem as ProjectInfo)?.Name ?? ""; if (_project == All) _project = ""; Show(0); };
        _projects.ItemTemplate = new FuncDataTemplate<ProjectInfo>((p, _) => p == null ? null : new StackPanel { Children = { Text(p.Name, 14, Ink, true), Text(p.Info, 12, Soft) } });
        _chats.ItemTemplate = new FuncDataTemplate<Chat>((c, _) => c == null ? null : new StackPanel { Spacing = 2, Margin = new(0, 3), Children = { Text(c.Title, 14, Ink, true, 1), Text(c.Line2, 13, Soft, false, 2), Text($"{c.From}, {c.Project}, {c.Updated:d MMM yyyy}", 12, Soft, false, 1) } });
        _chats.SelectionChanged += (_, _) => { if (_chats.SelectedItem is Chat c) Open(c); };
        _page.Content = Browse(); Opened += async (_, _) => { if (_b.List(limit: 1).Count == 0) _say.Text = "Looking for AI chats on this computer…"; Show(0); await Scan(); if (_b.List(limit: 1).Count == 0) _say.Text = "No chats found yet. Use Claude Code, Codex, Antigravity or Gemini CLI, or add the browser extension under Setup."; };
        DispatcherTimer.Run(() => { _ = Scan(); return true; }, TimeSpan.FromMinutes(2));
    }
    /// <summary>For the tests and the guide: every page as a picture, with made-up chats.</summary>
    public async Task Pictures(string dir, Action done)
    {
        void Snap(string n) { var c = (Control)Content!; var b = new Avalonia.Media.Imaging.RenderTargetBitmap(new PixelSize((int)Bounds.Width, (int)Bounds.Height)); b.Render(this); b.Save(Path.Combine(dir, n + ".png")); }
        try { for (int i = 0; i < 100 && _chats.ItemCount == 0; i++) await Task.Delay(200); _chats.SelectedIndex = 0; await Task.Delay(1200); Snap("cross-chats"); foreach (var (n, p) in new[] { ("setup", Setup()), ("rights", Rights()), ("about", About()) }) { _page.Content = p; await Task.Delay(500); Snap("cross-" + n); } } finally { done(); }
    }
    private const string All = "All projects";
    private static TextBlock Text(string t, double size, IBrush c, bool bold = false, int lines = 0) => new() { Text = t, FontSize = size, Foreground = c, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, TextWrapping = TextWrapping.Wrap, MaxLines = lines, TextTrimming = lines > 0 ? TextTrimming.CharacterEllipsis : TextTrimming.None };
    private static Button Btn(string t, Action a, bool main = false) { var b = new Button { Content = t, MinHeight = 38, Padding = new(16, 8), CornerRadius = new(9), Background = main ? Teal : Side, Foreground = main ? Brushes.White : Teal, FontWeight = FontWeight.SemiBold }; b.Click += (_, _) => a(); return b; }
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
        var g = new Grid { Margin = new(24, 20, 24, 0), RowDefinitions = new("Auto,*"), ColumnDefinitions = new("220,4*,5*") }; Grid.SetColumnSpan(_find, 3); g.Children.Add(_find);
        void Put(Control c, int col, Thickness m) { c.Margin = m; Grid.SetRow(c, 1); Grid.SetColumn(c, col); g.Children.Add(c); }
        Put(_projects, 0, new(-6, 14, 10, 0)); Put(Card(_chats), 1, new(0, 14, 0, 0)); Put(Card(new ScrollViewer { Content = _read }), 2, new(14, 14, 0, 0)); _read.Children.Add(Text("Choose a chat to read it.", 14, Soft)); return _browse = g;
    }
    private async void Show(int wait)
    {
        int t = ++_turn; await Task.Delay(wait); if (t != _turn) return; string q = _find.Text?.Trim() ?? "", p = _project;
        try
        {
            var (l, pr, n) = await Task.Run(() => (q == "" ? p == "" ? _b.List(limit: 200) : _b.List("c.project=$p", 1000, ("$p", p)) : Evidence.Chats(_b, q, 80, p, out _), _b.Projects(), _b.List().Count)); if (t != _turn) return;
            _chats.ItemsSource = l; _count.Text = $"{n:N0} chats"; if (_projects.ItemCount != pr.Count + 1) _projects.ItemsSource = pr.Prepend(new ProjectInfo(All, n, DateTime.Now)).ToList();
        }
        catch (Exception e) { Log.Write(e); _say.Text = e.Message; }
    }
    private async void Open(Chat c)
    {
        var l = await Task.Run(() => _b.Messages(c.Id)); if (!ReferenceEquals(_chats.SelectedItem, c)) return; _read.Children.Clear(); _read.Children.Add(Text(c.Title, 18, Ink, true)); _read.Children.Add(Text($"{c.Project}, {c.From}, {c.Updated:d MMM yyyy}, {l.Count} messages", 13, Soft));
        _read.Children.Add(new WrapPanel { Children = { Btn("Copy for another AI", async () => { try { Copy(await Task.Run(() => new CodeLinks(_b).Handoff(c)), "Copied. Paste it into the other AI."); } catch (Exception e) { Log.Write(e); _say.Text = e.Message; } }, true) } });
        foreach (var m in l.Take(400)) _read.Children.Add(new Border { Background = m.Role == "user" ? Brush.Parse("#EAF6F1") : Brushes.Transparent, CornerRadius = new(10), Padding = new(12, 9), Child = new StackPanel { Spacing = 3, Children = { Text(m.Role == "user" ? "You" : "AI", 12, Teal, true), new SelectableTextBlock { Text = m.Text, FontSize = 14, Foreground = Ink, TextWrapping = TextWrapping.Wrap } } } });
        if (l.Count > 400) _read.Children.Add(Text($"The first 400 of {l.Count} messages are shown.", 13, Soft));
    }
    private static Control Page(string title, params Control[] c) { var s = new StackPanel { Spacing = 10, Margin = new(28, 22), MaxWidth = 700, HorizontalAlignment = HorizontalAlignment.Left }; s.Children.Add(Text(title, 24, Ink, true)); s.Children.AddRange(c); return new ScrollViewer { Content = s }; }
    private Control Setup()
    {
        var l = new List<Control> { Text("Connect your AI apps", 16, Ink, true), Text("Connect an app once and restart it. Then ask it: \"The login feature we built earlier, show me every change.\"", 14, Soft) }; var apps = Connect.Apps().Where(a => a.Installed).ToList();
        if (apps.Count == 0) l.Add(Text("None of the supported AI apps was found here.", 14, Soft));
        foreach (var a in apps) { var d = new DockPanel { Width = 560, HorizontalAlignment = HorizontalAlignment.Left }; var b = Btn(a.Connected ? "Connect again" : "Connect", () => Try(() => { Connect.Add(a); _page.Content = Setup(); _say.Text = $"{a.Name} is connected. Restart it."; })); DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); var t = Text(a.Name + (a.Connected ? ", connected" : ""), 14, Ink); t.VerticalAlignment = VerticalAlignment.Center; d.Children.Add(t); l.Add(d); }
        l.Add(new WrapPanel { Children = { Btn("Copy setup text for another app", () => Copy(Connect.Manual(), "Copied. Paste it into the MCP settings of that app.")) } });
        l.Add(new Border { Height = 12 }); l.Add(Text("Save website chats", 16, Ink, true)); l.Add(Text(Browser.LastSaved is { } at ? $"Working. Last chat saved {at:d MMM, HH:mm}." : "The browser extension saves chats from ChatGPT, Claude, Gemini and others on this computer.", 14, Soft));
        var br = Browser.Installed(); if (br.Count == 0) l.Add(Text("Chrome, Edge, Brave or Chromium was not found.", 14, Soft));
        else l.Add(new WrapPanel { Children = { Btn("Set up the extension", () => Try(() => { Browser.Register(); Copy(Browser.Folder, "The folder is copied."); _page.Content = Page("Browser extension", Text($"1. Open {br[0].Page} in your browser.\n2. Turn on Developer mode.\n3. Press Load unpacked and choose this folder:\n{Browser.Folder}", 14, Ink), Btn("Back", () => _page.Content = Setup())); })) } });
        if (OperatingSystem.IsMacOS() && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64) return Page("Setup", l.ToArray()); // the search model has no build for Intel Macs
        l.Add(new Border { Height = 12 }); l.Add(Text("Search by meaning", 16, Ink, true)); l.Add(Text(Meaning.Ready ? "Ready." : $"Finds chats even when the words differ. A free model of {Meaning.Megabytes} MB is downloaded once from huggingface.co and runs here.", 14, Soft));
        if (!Meaning.Ready) l.Add(new WrapPanel { Children = { Btn("Get it", async () => { if (_getting) return; _getting = true; try { await Task.Run(() => Meaning.Download(p => Dispatcher.UIThread.Post(() => _say.Text = $"Downloading, {p}%"))); _say.Text = "Search by meaning is ready."; } catch (Exception e) { Log.Write(e); _say.Text = "The download did not work: " + e.Message; } finally { _getting = false; } }) } });
        return Page("Setup", l.ToArray());
    }
    private Control Rights()
    {
        var l = new List<Control> { Text("A new AI app sees only technical chats. Tick more only if you want it to read more.", 14, Soft) }; var a = Access.Load(); foreach (var c in Connect.Apps().Where(c => c.Connected)) a.TryAdd(c.Name, Access.Start.ToList());
        if (a.Count == 0) l.Add(Text("No AI app is connected yet.", 14, Soft));
        foreach (var app in a.Keys.Order()) { var w = new WrapPanel(); foreach (var part in Sections.All.Where(x => x != Sections.Personal)) { var c = new CheckBox { Content = char.ToUpper(part[0]) + part[1..], IsChecked = Access.Of(app).Contains(part), Margin = new(0, 0, 18, 0) }; c.IsCheckedChanged += (_, _) => Try(() => { var s = Access.Of(app); if (c.IsChecked == true) s.Add(part); else s.Remove(part); Access.Set(app, s); }); w.Children.Add(c); } l.Add(Text(app, 15, Ink, true)); l.Add(w); }
        l.Add(Text("Personal chats are never given to an AI app from here.", 13, Soft)); l.Add(Text("On this system the key for locked chats is a file that only your user account may read. A program that runs as you could read it too.", 13, Soft)); return Page("Who can read what", l.ToArray());
    }
    private Control About() => Page("About", Text($"Pebbles {Assembly.GetExecutingAssembly().GetName().Version?.ToString(3)}", 15, Ink, true), Text("Free and open source. Copyright 2026 Sambhav Jain. The version for macOS and Linux has chats, search, projects and the connection to your AI apps. Ask, the vault, teams, the map and the phone app need Windows for now.", 14, Soft),
        new WrapPanel { Children = { Btn("Privacy policy", () => Web(Repo + "/blob/main/PRIVACY.md")), Btn("Licence", () => Web(Repo + "/blob/main/LICENSE")), Btn("New versions", () => Web(Repo + "/releases/latest")), Btn("Report a problem", () => Web(Repo + "/issues/new")) } });
}
