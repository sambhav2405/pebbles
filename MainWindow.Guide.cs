using System.Diagnostics;
using System.Windows;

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
    private void GuideGitHub_Click(object s, RoutedEventArgs e) => GuideOpenUrl("https://github.com/sambhav2405/pebbles/blob/main/docs/USER_GUIDE.md");
    private void GuideReleases_Click(object s, RoutedEventArgs e) => GuideOpenUrl("https://github.com/sambhav2405/pebbles/releases/latest");
}
