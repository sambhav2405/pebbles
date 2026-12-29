using System.Windows;
using System.Windows.Threading;
using Pebbles.Services;

namespace Pebbles;

public partial class App : Application
{
    public EventWaitHandle? ShowSignal;
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e); ShutdownMode = ShutdownMode.OnExplicitShutdown; // closing the welcome page must not end the app
        DispatcherUnhandledException += (_, x) => { Log.Write(x.Exception); x.Handled = true; };
        TaskScheduler.UnobservedTaskException += (_, x) => { Log.Write(x.Exception); x.SetObserved(); };
        Brain b;
        try { b = new Brain(); b.Settings(); b.Rules(); }
        catch (Exception x) { Log.Write(x); MessageBox.Show(x.Message, "Pebbles could not start"); Shutdown(1); return; }
        if (!System.IO.File.Exists(b.MePath) && new WelcomeWindow(b).ShowDialog() != true) { Shutdown(); return; }
        var w = new MainWindow(b); MainWindow = w; ShutdownMode = ShutdownMode.OnMainWindowClose;
        if (e.Args.Contains("--background")) w.WindowState = WindowState.Minimized;
#if SHOTS
        w.WindowStartupLocation = WindowStartupLocation.Manual; w.Left = -9000; w.Top = 0; w.ShowActivated = false; w.ShowInTaskbar = false;
#endif
        w.Show();
#if !SHOTS
        if (!e.Args.Contains("--background") && !b.Settings().SetupSeen) Dispatcher.BeginInvoke(new Action(w.ShowSetupSteps), DispatcherPriority.ApplicationIdle);
#endif
        if (ShowSignal is { } s) new Thread(() => { while (true) { s.WaitOne(); Dispatcher.BeginInvoke(() => { if (!w.IsVisible) w.Show(); if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); }); } }) { IsBackground = true }.Start();
#if SHOTS
        Shots.Take(w);
#endif
    }
}
