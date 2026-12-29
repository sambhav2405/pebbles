using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Pebbles.Services;

namespace Pebbles.Cross;

/// <summary>Starts the window on macOS and Linux. The window itself is made from the Windows one by cross/port.py.</summary>
public partial class CrossApp : Application
{
    public static int Start(string[] args) => AppBuilder.Configure<CrossApp>().UsePlatformDetect().WithInterFont().StartWithClassicDesktopLifetime(args, ShutdownMode.OnExplicitShutdown);
    public override void Initialize() {
        AvaloniaXamlLoader.Load(this); // the other choices of a group are switched off before the page hears about the new one, as on Windows
#pragma warning disable CS0618 // Checked comes before IsCheckedChanged, and the pages use it
        Avalonia.Controls.Primitives.ToggleButton.CheckedEvent.AddClassHandler<Avalonia.Controls.RadioButton>((r, _) => { if (r.IsChecked == true && r.GroupName != null && Avalonia.Controls.TopLevel.GetTopLevel(r) is { } w) foreach (var o in Avalonia.LogicalTree.LogicalExtensions.GetLogicalDescendants(w).OfType<Avalonia.Controls.RadioButton>().Where(o => o != r && o.GroupName == r.GroupName && o.IsChecked == true).ToList()) o.IsChecked = false; });
    }
    public override void OnFrameworkInitializationCompleted()
    {
        base.OnFrameworkInitializationCompleted(); if (ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime d) return;
        Dispatcher.UIThread.UnhandledException += (_, x) => { Log.Write(x.Exception); x.Handled = true;
#if SHOTS
            File.AppendAllText(Path.Combine(Environment.GetEnvironmentVariable("PEBBLES_SHOTS")!, "errors.txt"), x.Exception + "\n\n");
#endif
        }; TaskScheduler.UnobservedTaskException += (_, x) => { Log.Write(x.Exception); x.SetObserved(); };
        Dispatcher.UIThread.Post(() => Open(d));
    }
    private static void Open(IClassicDesktopStyleApplicationLifetime d)
    {
        var pictures = AppPaths.IsTest ? Environment.GetEnvironmentVariable("PEBBLES_SHOTS") ?? "" : ""; Brain b;
        try { b = new Brain(); b.Settings(); b.Rules(); } catch (Exception x) { Log.Write(x); MessageBox.Show(x.Message, "Pebbles could not start"); d.Shutdown(1); return; }
        if (pictures == "" && !File.Exists(b.MePath) && new WelcomeWindow(b).ShowDialog() != true) { d.Shutdown(); return; }
        var w = new MainWindow(b); d.MainWindow = w; w.Closed += (_, _) => d.Shutdown(); bool back = d.Args?.Contains("--background") == true; if (back) w.WindowState = WindowState.Minimized;
        if (pictures != "") { w.WindowStartupLocation = WindowStartupLocation.Manual; w.Position = new(-9000, 0); w.ShowActivated = false; w.ShowInTaskbar = false; }
        w.Show();
#if SHOTS
        if (pictures != "") { Shots.Take(w); return; }
#endif
        if (pictures != "") _ = w.Pictures(pictures, () => d.Shutdown()); else if (!back && !b.Settings().SetupSeen) Dispatcher.UIThread.Post(w.ShowSetupSteps, DispatcherPriority.ApplicationIdle);
    }
}
