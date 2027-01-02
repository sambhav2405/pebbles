// Made by cross/port.py from CodeMapPage.xaml.cs. Change that file, not this one.
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Pebbles.Controls;
using Pebbles.Services;

namespace Pebbles;

/// <summary>The functions of one project and how they are connected.</summary>
public partial class CodeMapPage : AppPage
{
    public sealed record FnItem(int Id, string Name, string Where, string Note, string Color, string Group);
    public sealed record Place(string Name, string Root) { public override string ToString() => Name; }
    private string _root = ""; private CodeGraph? _g; private int _now = -1, _load; private readonly Stack<int> _back = new(); private bool _busy; private List<Place> _places = new();
    /// <summary>The user wants to go back to the project.</summary>
    public event Action? Leave;

    public CodeMapPage()
    {
        InitializeComponent(); Hooks(); Map.Picked += i => { if (i >= 0) Open(i, false); else Close1(); }; Flow.Picked += i => Open(i, true);
        Map.Hover += i => { if (_now < 0 && _g != null) { ResultsNote.Text = i < 0 ? Hint : $"{_g.Fns[i].Full}: called by {_g.In[i].Count}, calls {_g.Out[i].Count}"; } };
        SizeChanged += (_, e) => PeekBox.IsVisible = e.NewSize.Height < 640 ? false : true; // the connections matter more than the code
        PreviewKeyDown += (_, e) => { if (e.Key == Key.F && Keyboard.Modifiers == ModifierKeys.Control) { Find.Focus(); Find.SelectAll(); e.Handled = true; } else if (e.Key == Key.Escape && !Projects.IsDropDownOpen) { if (_now >= 0) Close1(); else if (Find.Text != "") Find.Text = ""; else Leave?.Invoke(); e.Handled = true; } };
    }
    private const string Hint = "Point at a dot to see its connections, click to keep it. Scroll to zoom, drag to move.";

    /// <summary>Shows a project. The list at the top changes between the other ones.</summary>
    public Task Show(string root, string name, IEnumerable<Place> places)
    {
        _places = places.Where(x => !Same(x.Root, root)).Append(new(name, root)).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); return Pick(root);
    }
    private static bool Same(string a, string b) => string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
    private Task Pick(string root) { _busy = true; Projects.ItemsSource = _places; Projects.SelectedItem = _places.First(x => Same(x.Root, root)); _busy = false; return Load(root); }
    private void Project_Changed(object s, SelectionChangedEventArgs e) { if (!_busy && Projects.SelectedItem is Place p) _ = Load(p.Root); }
    private void OpenFolder_Click(object s, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = "Choose a folder with code" }; if (d.ShowDialog() != true) return; var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(d.FolderName));
        if (name == "") { Stats.Text = "Choose the folder of one project, not a whole drive."; return; } if (!_places.Any(x => Same(x.Root, d.FolderName))) _places = _places.Append(new(name, d.FolderName)).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); _ = Pick(d.FolderName);
    }
    private void Leave_Click(object s, RoutedEventArgs e) => Leave?.Invoke();

    /// <summary>Reads the code and draws it.</summary>
    private async Task Load(string root)
    {
        int turn = ++_load; _root = root; _g = null; _now = -1; _back.Clear(); Find.Text = ""; Stats.Text = "Reading the code"; Hits.ItemsSource = null; ResultsHead.Text = ResultsNote.Text = ""; Files.Items.Clear(); Flow.Show(null, -1); Map.Clear(); One.IsVisible = false; Results.IsVisible = true;
        try
        {
            if (!Directory.Exists(root)) { Stats.Text = "This folder is not there any more."; return; }
            var g = await Task.Run(() => CodeGraph.Of(root)); if (turn != _load) return; if (g.Fns.All(x => x.Kind == "file")) { Stats.Text = "No functions were found in this folder. Pebbles reads C#, Java, Kotlin, Python, JavaScript, TypeScript, Go, Rust, Swift, Dart, PHP, C, C++ and PowerShell."; return; }
            await Map.Show(g); if (turn != _load) return; _g = g; Stats.Text = $"{g.Fns.Count(x => x.Kind == "function"):N0} functions in {g.Files.Count:N0} files, {g.Calls:N0} connections. Read on this computer, nothing is sent." + (g.Cut ? " Only the first 3,000 files are shown." : ""); Most(); Tree(); View();
        }
        catch (Exception x) { Log.Write(x); if (turn == _load) Stats.Text = "The code could not be read: " + x.Message; }
    }

    // ---- Map, Flow and Files ----

    private void View_Changed(object s, RoutedEventArgs e) { if (Legend != null) View(); }
    private void View()
    {
        MapBox.IsVisible = TabMap.IsChecked == true ? true : false; Flow.IsVisible = TabFlow.IsChecked == true ? true : false; Files.IsVisible = TabFiles.IsChecked == true ? true : false; Legend.IsVisible = TabFiles.IsChecked == true ? false : true; LegendDots.IsVisible = MapBox.IsVisible;
        if (_g == null) return; if (TabFlow.IsChecked == true && _now < 0 && Hits.Items.Count > 0) Open(((FnItem)Hits.Items[0]).Id, false); // a flow needs one function to start with
    }
    private sealed class Node { public string Name = ""; public SortedDictionary<string, Node> Dirs = new(StringComparer.OrdinalIgnoreCase); public List<string> Files = new(); }
    private void Tree()
    {
        var top = new Node(); foreach (var f in _g!.Files) { var n = top; var parts = f.Split('/'); foreach (var p in parts[..^1]) { if (!n.Dirs.TryGetValue(p, out var d)) n.Dirs[p] = d = new() { Name = p }; n = d; } n.Files.Add(f); }
        var by = _g.Fns.Where(x => x.Kind != "file").GroupBy(x => x.File).ToDictionary(x => x.Key, x => x.OrderBy(y => y.Line).ToList()); Fill(Files.Items, top);
        void Fill(ItemCollection into, Node n)
        {
            foreach (var d in n.Dirs.Values) into.Add(Late(Row("\uE8B7", d.Name, "", "Soft"), i => Fill(i, d)));
            foreach (var f in n.Files.OrderBy(x => x, StringComparer.OrdinalIgnoreCase)) { by.TryGetValue(f, out var l); int c = l?.Count(x => x.Kind == "function") ?? 0; var head = Row("\uE8A5", Path.GetFileName(f), c == 1 ? "1 function" : $"{c} functions", "Soft"); if (l == null) into.Add(new TreeViewItem { Header = head }); else into.Add(Late(head, i => { foreach (var x in l) i.Add(new TreeViewItem { Header = Row(x.IsType ? "\uE943" : "\uE91F", x.IsType ? x.Name : x.Full, $"{_g!.In[x.Id].Count} in, {_g.Out[x.Id].Count} out", x.IsType ? "Teal" : "Teal2"), Tag = x.Id }); })); }
        }
        TreeViewItem Late(object head, Action<ItemCollection> fill) { var t = new TreeViewItem { Header = head }; t.Items.Add(""); EventHandler<RoutedEventArgs>? h = null; h = (_, e) => { if (e.Source != t) return; t.Expanded -= h; t.Items.Clear(); fill(t.Items); }; t.Expanded += h; return t; }
        object Row(string icon, string name, string note, string color) { var r = new DockPanel { Margin = new(2, 4, 8, 4) }; var a = new TextBlock { Text = icon, FontFamily = (FontFamily)Ui.Res("Ico"), FontSize = icon == "\uE91F" ? 8 : 13, Width = 15, TextAlignment = TextAlignment.Center, Foreground = (IBrush)Ui.Res(color), VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0) }; r.Children.Add(a); r.Children.Add(new TextBlock { Text = name, FontSize = 13.5, Foreground = (IBrush)Ui.Res("Ink") }); if (note != "") r.Children.Add(new TextBlock { Text = note, FontSize = 12, Foreground = (IBrush)Ui.Res("Soft"), Margin = new(12, 1, 0, 0) }); AutomationProperties.SetName(r, name); return r; }
    }
    private void Files_Selected(object s, SelectionChangedEventArgs e) { if ((Files.SelectedItem as TreeViewItem)?.Tag is int id) Open(id, true); }

    private FnItem Item(int id, string color, bool sure, string group) { var f = _g!.Fns[id]; return new(id, f.Full, (f.File.Length > 40 ? "…" + f.File[^39..] : f.File) + ":" + f.Line, sure ? "" : "likely", color, group); }
    private const string Ink = "#0F2623";
    private void Most() { if (_g == null) return; ResultsHead.Text = "Most used"; ResultsNote.Text = Hint; Hits.ItemsSource = _g.Fns.Where(x => x.Kind == "function" && _g.In[x.Id].Count > 0).OrderByDescending(x => _g.In[x.Id].Count).Take(60).Select(x => Item(x.Id, Ink, true, "") with { Note = _g.In[x.Id].Count + (_g.In[x.Id].Count == 1 ? " caller" : " callers") }).ToList(); }
    private string _feature = "";
    private async void Feature_Click(object s, RoutedEventArgs e)
    {
        if (_g is not { } g || Find.Text.Trim() is not { Length: > 0 } q) return; int turn = _load; FeatureBtn.IsEnabled = false;
        try
        {
            int at = _now; var l = await Task.Run(() => g.Feature(q)); if (turn != _load || Find.Text.Trim() != q || _now != at) return; _feature = q; One.IsVisible = false; Results.IsVisible = true; ResultsHead.Text = l.Count == 0 ? "Nothing found" : $"Feature: {q}"; ResultsNote.Text = l.Count == 0 ? "Try words that the code uses, in English, such as the name of a screen or a button." : $"{l.Count} parts in {l.Select(x => x.F.File).Distinct().Count()} files. It can miss parts that use other words.";
            Hits.ItemsSource = l.Select(x => Item(x.F.Id, x.Core ? Ink : "#506B67", true, "") with { Note = x.Core ? "" : "connected" }).ToList(); Map.Mark(l.Select(x => x.F.Id)); FeatureCopy.IsVisible = l.Count > 0 ? true : false; if (l.Count > 0) TabMap.IsChecked = true;
        }
        catch (Exception x) { Log.Write(x); ResultsNote.Text = x.Message; }
        finally { FeatureBtn.IsEnabled = true; }
    }
    private async void FeatureCopy_Click(object s, RoutedEventArgs e) { if (_g is not { } g || _feature == "") return; var q = _feature; try { var t = await Task.Run(() => Scrubber.ForShare(g.FeatureText(q))); Paste.SetDataObject(t, true); FeatureCopied.Text = "Copied. Paste it into any AI and say what to change."; } catch (InvalidOperationException) { FeatureCopied.Text = "Another program is using the clipboard. Try again."; } catch (Exception x) { Log.Write(x); FeatureCopied.Text = x.Message; } FeatureCopied.IsVisible = true; }
    private void Find_Changed(object s, TextChangedEventArgs e) { _feature = ""; Map.Mark(null); FeatureBox.IsVisible = Find.Text.Trim() == "" ? false : true; FeatureCopy.IsVisible = FeatureCopied.IsVisible = false; FindHint.IsVisible = Find.Text == "" ? true : false; if (_g == null) return; Results.IsVisible = true; One.IsVisible = false; if (Find.Text.Trim() == "") { if (_now >= 0) Close1(); Most(); return; } var l = _g.Search(Find.Text); ResultsHead.Text = l.Count == 0 ? "Nothing found" : "Found"; ResultsNote.Text = l.Count == 0 ? "Try a part of the name, or Show whole feature." : l.Count == 40 ? "The first 40. Type more of the name." : ""; Hits.ItemsSource = l.Select(x => Item(x.Id, Ink, true, "") with { Note = _g.In[x.Id].Count + (_g.In[x.Id].Count == 1 ? " caller" : " callers") }).ToList(); }
    private void Find_Key(object? s, KeyEventArgs e) { if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control) { Feature_Click(s!, e); e.Handled = true; } else if (e.Key == Key.Enter && Hits.Items.Count > 0) { Open(((FnItem)Hits.Items[0]).Id, true); e.Handled = true; } else if (e.Key == Key.Down && Hits.Items.Count > 0) { (Hits.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus(); e.Handled = true; } }
    private void Row_Selected(object s, SelectionChangedEventArgs e) { if (_busy || ((ListBox)s).SelectedItem is not FnItem x) return; Ui.BeginInvoke(() => Open(x.Id, true)); }

    public void Open(int id, bool go, bool back = false)
    {
        if (_g == null) return; if (_now >= 0 && _now != id && !back) _back.Push(_now); _now = id; var f = _g.Fns[id]; Map.Pick(id, go); Flow.Show(_g, id); _busy = true;
        FnName.Text = f.Full; FnWhere.Text = $"{f.File}, line {f.Line}"; FnImpact.Text = _g.Impact(id); Copied.IsVisible = false; BackBtn.IsVisible = _back.Count > 0 ? true : false; Peek.Text = Code(f); Peek.ScrollToHome();
        string a = $"Called by {_g.In[id].Count}", b = $"Calls {_g.Out[id].Count}"; var l = _g.In[id].Select(x => Item(x.From, CodeMapView.InColor, x.Sure, a)).Concat(_g.Out[id].Select(x => Item(x.To, CodeMapView.OutColor, x.Sure, b))).ToList(); var v = new ListCollectionView(l); v.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FnItem.Group))); Links.ItemsSource = v; Links.SelectedIndex = -1;
        Hits.SelectedIndex = -1; Results.IsVisible = false; One.IsVisible = true; _busy = false;
    }
    private string Code(CodeGraph.Fn f)
    {
        try
        {
            var p = Path.Combine(_root, f.File); if (CodeMap.Secret(p)) return ""; var l = File.ReadLines(p).Skip(f.Line - 1).Take(f.Kind == "file" ? 12 : 60).ToList(); int lines = f.Kind == "function" ? Lines(p, f) : 14; l = l.Take(Math.Clamp(lines, 1, 60)).Select(x => x.Length > 400 ? x[..400] + "…" : x).ToList(); int pad = l.Where(x => x.Trim() != "").Select(x => x.Length - x.TrimStart().Length).DefaultIfEmpty(0).Min(); return string.Join("\n", l.Select(x => x.Length >= pad ? x[pad..] : x));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return "The file is not there any more."; }
    }
    private static int Lines(string p, CodeGraph.Fn f) { var t = File.ReadAllText(p); return t[Math.Min(f.From, t.Length)..Math.Min(f.To, t.Length)].Count(c => c == '\n') + 1; }
    private void Close_Click(object s, RoutedEventArgs e) => Close1();
    private void Close1() { _now = -1; Flow.Show(null, -1); if (TabFlow.IsChecked == true) TabMap.IsChecked = true; _back.Clear(); Map.Pick(-1, false); One.IsVisible = false; Results.IsVisible = true; if (Find.Text.Trim() == "") Most(); }
    private void Back_Click(object s, RoutedEventArgs e) { if (_back.TryPop(out var i)) Open(i, true, true); }
    private void In_Click(object s, RoutedEventArgs e) => Map.Zoom(1.3); private void Out_Click(object s, RoutedEventArgs e) => Map.Zoom(1 / 1.3); private void All_Click(object s, RoutedEventArgs e) { Close1(); Map.Fit(); }
    private void Copy_Click(object s, RoutedEventArgs e) { if (_g == null || _now < 0) return; try { Paste.SetDataObject(Scrubber.ForShare(_g.Trace(_now)), true); Copied.Text = "Copied. Paste it into any AI."; } catch (InvalidOperationException) { Copied.Text = "Another program is using the clipboard. Try again."; } Copied.IsVisible = true; }
    // only shows the file: opening it could run a script
    private void Folder_Click(object s, RoutedEventArgs e) { if (_g == null || _now < 0) return; var p = Path.GetFullPath(Path.Combine(_root, _g.Fns[_now].File)); if (File.Exists(p)) MainWindow.ShowFile(p); }
}

public partial class CodeMapPage
{
    private void Hooks()
    {
        Find.AddHandler(InputElement.KeyDownEvent, Find_Key, RoutingStrategies.Tunnel);
    }
}
