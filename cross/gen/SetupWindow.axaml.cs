// Made by cross/port.py from SetupWindow.xaml.cs. Change that file, not this one.
using Pebbles.Services;
namespace Pebbles;

public record SetupStep(string Id, string Title, string Text, string Action) { public string Spoken => $"{Title}: {Action}"; }

/// <summary>Shown once after the first start, and again from Settings. Goes to the right settings page; it changes nothing by itself.</summary>
public partial class SetupWindow : AppWindow
{
    public string? Go { get; private set; }
    public SetupWindow(Brain b)
    {
        InitializeComponent(); Hooks(); var on = Connect.Apps().Where(a => a.Connected).Select(a => a.Name).ToList(); bool web = Browser.LastSaved != null, ai = b.Settings().LocalAi != "", find = Meaning.Ready;
        Steps.ItemsSource = new[]
        {
            new SetupStep("apps", "Connect your AI apps", on.Count > 0 ? $"Connected: {string.Join(", ", on)}." : "Claude Code, Codex, Antigravity, Cursor and others can then find your earlier work.", on.Count > 0 ? "Change" : "Connect"),
            new SetupStep("browser", "Add the browser extension", web ? "Working. New website chats are saved." : "Saves new chats from ChatGPT, Claude, Gemini and other AI websites on this computer.", web ? "Open" : "Add"),
            new SetupStep("local", "Better search and answers", ai && find ? "Ready." : "Optional free models. They run on this computer, so your chats stay here.", ai && find ? "Open" : "Choose"),
            new SetupStep("phone", "Connect your Android phone", "Bring AI chats from your phone over a USB cable.", "Open"),
        };
    }
    private void Step_Click(object s, RoutedEventArgs e) { Go = ((SetupStep)((Control)s).DataContext).Id; Close(); }
    private void Done_Click(object s, RoutedEventArgs e) => Close();
}

public partial class SetupWindow
{
    public SetupWindow() : this(new Services.Brain()) { }
    private void Hooks()
    {
    }
}
