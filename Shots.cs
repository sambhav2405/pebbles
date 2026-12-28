#if SHOTS
// Only in test builds (-p:DefineConstants=SHOTS): opens every page and saves a picture. Vault rows use made-up keys.
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Pebbles;
public static class Shots
{
    public static async void Take(MainWindow w)
    {
        var dir = Environment.GetEnvironmentVariable("PEBBLES_SHOTS")!; var log = new List<string>();
        void Snap(string n) { var r = (FrameworkElement)w.Content; var b = new RenderTargetBitmap((int)r.ActualWidth, (int)r.ActualHeight, 96, 96, PixelFormats.Pbgra32); var v = new DrawingVisual(); using (var d = v.RenderOpen()) { d.DrawRectangle(w.Background, null, new Rect(0, 0, r.ActualWidth, r.ActualHeight)); d.DrawRectangle(new VisualBrush(r) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, r.ActualWidth, r.ActualHeight) }, null, new Rect(0, 0, r.ActualWidth, r.ActualHeight)); } b.Render(v); var e = new PngBitmapEncoder(); e.Frames.Add(BitmapFrame.Create(b)); using var f = File.Create(Path.Combine(dir, n + ".png")); e.Save(f); }
        T F<T>(string n) where T : class => (T)w.FindName(n);
        await Task.Delay(3500); Snap("1-home");
        var sw = System.Diagnostics.Stopwatch.StartNew(); F<TextBox>("Search").Text = Environment.GetEnvironmentVariable("PEBBLES_QUERY") ?? "फेस डिटेक्शन"; await Task.Delay(1500); F<ListBox>("ChatList").SelectedIndex = 0; await Task.Delay(1200); Snap("2-search");
        F<TextBox>("Search").Text = ""; F<RadioButton>("NavProjects").IsChecked = true; await Task.Delay(1200); Snap("3-projects");
        if (Environment.GetEnvironmentVariable("PEBBLES_SHOT_CODE") is { Length: > 0 } code) { typeof(MainWindow).GetField("_projectDir", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(w, code); F<Button>("CodeBtn").Visibility = Visibility.Visible; F<Button>("CodeBtn").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await Task.Delay(5000); Snap("3b-code"); F<Button>("CodeHist").RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent)); await Task.Delay(1500); F<TextBox>("CodeLog").BringIntoView(); await Task.Delay(400); Snap("3c-history"); }
        F<RadioButton>("NavMap").IsChecked = true; await Task.Delay(1500); Snap("4-map");
        F<RadioButton>("NavVault").IsChecked = true; await Task.Delay(500); Snap("5-vault");
        F<UIElement>("VaultLocked").Visibility = Visibility.Collapsed; F<UIElement>("VaultOpen").Visibility = Visibility.Visible;
        F<ListBox>("VaultList").ItemsSource = new[] { ("Google key", "AIzaFAKEfakeFAKEfake"), ("Password", "hunter2hunter2"), ("GitHub token", "ghp_FAKEFAKEFAKEFAKE") }.Select((k, i) => new KeyRow { S = new() { Label = k.Item1, Value = k.Item2, Source = "Claude" }, Show = i == 1 }).ToList(); await Task.Delay(400); Snap("6-vault-open");
        void Click(string n) => F<Button>(n).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        F<RadioButton>("NavTeam").IsChecked = true; await Task.Delay(900); F<ListBox>("GotList").SelectedIndex = 0; await Task.Delay(800); Snap("7-received"); F<RadioButton>("ReadFiles").IsChecked = true; await Task.Delay(600); Snap("7i-files"); F<RadioButton>("ReadThink").IsChecked = true; await Task.Delay(600); Snap("7j-think");
        F<RadioButton>("TabTalk").IsChecked = true; await Task.Delay(500); Snap("7a-talk"); F<RadioButton>("TabShare").IsChecked = true; await Task.Delay(300); F<ListBox>("ShareList").SelectedIndex = 0; await Task.Delay(700); Snap("7b-share");
        Click("TeamSetBtn"); await Task.Delay(400); Snap("7c-settings"); F<FrameworkElement>("GoneOpen").BringIntoView(); await Task.Delay(300); Snap("7d-settings-end"); Click("TeamNewBtn"); F<TextBox>("NpName").Text = "gardn plannr"; F<TextBox>("NpFriend").Text = "ravi-kumar"; await Task.Delay(500); Snap("7e-new");
        Click("TeamPasteBtn"); await Task.Delay(400); Snap("7f-paste"); F<ListBox>("TeamsList").SelectedIndex = -1; F<ListBox>("TeamsList").SelectedIndex = 1; await Task.Delay(700); Snap("7g-other"); F<ListBox>("TeamsList").SelectedIndex = 2; await Task.Delay(500); typeof(MainWindow).GetMethod("TeamSend_Click", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(w, new object[] { w, new RoutedEventArgs() }); await Task.Delay(300); await Task.Delay(300); Snap("7l-picklist"); F<ListBox>("PickList2").SelectedIndex = 0; foreach (var x in ((System.Collections.Generic.List<ShareRow>)F<ListBox>("PickList2").ItemsSource).Take(2)) { x.On = true; } F<ListBox>("PickList2").Items.Refresh(); F<Button>("PickSend").Content = "Send 2 chats"; F<Button>("PickSend").IsEnabled = true; await Task.Delay(600); Snap("7h-pick"); w.GetType().GetMethod("Gone_Click", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(w, new object[] { w, new RoutedEventArgs() }); await Task.Delay(400); Snap("7k-remove"); F<ListBox>("TeamsList").SelectedIndex = -1; F<ListBox>("TeamsList").SelectedIndex = 2;
        F<RadioButton>("NavPrivacy").IsChecked = true; await Task.Delay(900); Snap("7x-privacy");
        F<RadioButton>("NavAccounts").IsChecked = true; await Task.Delay(900); Snap("7y-accounts"); F<FrameworkElement>("CloudBtn").BringIntoView(); await Task.Delay(300); Snap("7y2-cloud"); F<UIElement>("NewRepoBox").Visibility = Visibility.Visible; await Task.Delay(300); Snap("7z-new-repo");
        async Task Tab(string n, string to) { F<RadioButton>(n).IsChecked = true; await Task.Delay(700); Snap(to); }
        await Tab("NavSettings", "8-tab"); await Tab("TabApps", "8a-apps"); await Tab("TabBrowser", "8b-browser"); F<FrameworkElement>("ExportBox").BringIntoView(); await Task.Delay(500); Snap("8b2-exports"); await Tab("TabLocal", "8c-local"); await Tab("TabThis", "8d-this");
        await Tab("NavAsk", "0-ask-empty"); Click("HaveBtn"); await Task.Delay(700); Snap("0-ask-have"); Click("HaveBtn");
        var c = new Pebbles.Models.Chat { Id = "x", Title = "Watering reminders for the garden planner", Source = "Claude", Project = "Garden planner", Updated = DateTime.Now }; var row = new AskRow { Q = "When does the garden planner go live?" };
        row.Set(a: "The garden planner goes live on 14 March 2027 [1]. You first planned February, then moved it because the watering reminders were not ready [2].", state: "", from: "Taken from", sources: new() { new(1, c, DateTime.Now), new(2, c, DateTime.Now.AddDays(-20)) });
        ((System.Collections.ObjectModel.ObservableCollection<AskRow>)F<ItemsControl>("AskList").ItemsSource).Add(row); F<UIElement>("AskEmpty").Visibility = Visibility.Collapsed; F<UIElement>("AskNew").Visibility = Visibility.Visible; await Task.Delay(500); Snap("0-ask");
        await Tab("NavAbout", "1a-about"); await Tab("AbTabOwn", "1b-own"); await Tab("AbTabWrite", "1c-write");
        await Tab("NavGuide", "8e-guide");
        F<TextBlock>("NewText").Text = "Pebbles 2.17.0 is here. Pebbles closes for a moment and opens again. Your chats and settings stay."; F<UIElement>("NewBox").Visibility = Visibility.Visible; await Tab("NavHome", "1d-notice"); F<UIElement>("NewBox").Visibility = Visibility.Collapsed;
        w.Width = 900; w.Height = 580; F<RadioButton>("NavProjects").IsChecked = true; await Task.Delay(900); F<ListBox>("ChatList").SelectedIndex = 0; await Task.Delay(900); Snap("9-small");
        F<RadioButton>("NavPrivacy").IsChecked = true; await Task.Delay(700); Snap("9b-small-privacy"); F<RadioButton>("NavTeam").IsChecked = true; await Task.Delay(700); Snap("9c-small-team"); Application.Current.Shutdown();
    }
}
#endif
