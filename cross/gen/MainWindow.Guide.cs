// Made by cross/port.py from MainWindow.Guide.cs. Change that file, not this one.
using System.Diagnostics;

namespace Pebbles;

public partial class MainWindow
{
    private void GuideOpenUrl(string url) => Try(() =>
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }));

    private void GuideApps_Click(object s, RoutedEventArgs e) => Tab_Checked(TabApps, e);
    private void GuideBrowser_Click(object s, RoutedEventArgs e) => Tab_Checked(TabBrowser, e);
    private void GuidePrivacy_Click(object s, RoutedEventArgs e) => Tab_Checked(NavPrivacy, e);
    private void GuideAsk_Click(object s, RoutedEventArgs e) => NavAsk.IsChecked = true;
    private void GuideMap_Click(object s, RoutedEventArgs e) => NavMap.IsChecked = true;
    private void GuideVault_Click(object s, RoutedEventArgs e) => NavVault.IsChecked = true;
    private void GuideTeam_Click(object s, RoutedEventArgs e) => NavTeam.IsChecked = true;
    private void GuideChats_Click(object s, RoutedEventArgs e) => NavHome.IsChecked = true;
    private void GuideProjects_Click(object s, RoutedEventArgs e) => NavProjects.IsChecked = true;
    private void GuidePhone_Click(object s, RoutedEventArgs e) { Tab_Checked(TabBrowser, e); Ui.BeginInvoke(new Action(PhoneBox.BringIntoView), DispatcherPriority.Background); }
    private void Link_Click(object s, RoutedEventArgs e) => GuideOpenUrl((string)((Control)s).Tag);
    /// <summary>"More" shows or hides the element in its Tag.</summary>
    private void Toggle_Click(object s, RoutedEventArgs e) { var b = (Button)s; var t = (Control)b.Tag; bool open = t.IsVisible == true; t.IsVisible = open ? false : true; b.Content = open ? "More" : "Less"; }
    private void SetupSteps_Click(object s, RoutedEventArgs e) => ShowSetupSteps();
    /// <summary>Once after the first start and once after the update that brought it.</summary>
    public void ShowSetupSteps()
    {
        var x = _b.Settings(); if (!x.SetupSeen) { x.SetupSeen = true; _b.SaveSettings(x); }
        var w = new SetupWindow(_b) { Owner = this }; w.ShowDialog();
        if (w.Go == "apps") GuideApps_Click(this, new()); else if (w.Go == "browser") GuideBrowser_Click(this, new()); else if (w.Go == "local") Tab_Checked(TabLocal, new()); else if (w.Go == "phone") GuidePhone_Click(this, new());
    }
    private void GuideGitHub_Click(object s, RoutedEventArgs e) => GuideOpenUrl("https://github.com/sambhav2405/pebbles/blob/main/docs/USER_GUIDE.md");
}
