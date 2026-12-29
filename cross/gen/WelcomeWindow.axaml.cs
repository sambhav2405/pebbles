// Made by cross/port.py from WelcomeWindow.xaml.cs. Change that file, not this one.
using Pebbles.Services;
namespace Pebbles;
public partial class WelcomeWindow : AppWindow
{
    private readonly Brain _b;
    public WelcomeWindow(Brain b) { _b = b; InitializeComponent(); Hooks(); Loaded += (_, _) => NameBox.Focus(); }
    private void Start_Click(object s, RoutedEventArgs e)
    {
        var n = NameBox.Text.Trim(); var r = Role.Text.Trim();
        _b.SaveMe($"# About me\n\n{(n == "" ? "" : $"- Name: {n}\n")}{(r == "" ? "" : $"- Work: {r}\n")}- Reply to me in: {((ComboBoxItem)Lang.SelectedItem).Content}\n\n## What I like\n\n## What I do not like\n");
        if (n != "") { var x = _b.Settings(); x.TeamName = n; _b.SaveSettings(x); }
        DialogResult = true;
    }
}

public partial class WelcomeWindow
{
    public WelcomeWindow() : this(new Services.Brain()) { }
    private void Hooks()
    {
    }
}
