global using Avalonia;
global using Avalonia.Automation;
global using Avalonia.Controls;
global using Avalonia.Controls.Documents;
global using Avalonia.Controls.Primitives;
global using Avalonia.Input;
global using Avalonia.Interactivity;
global using Avalonia.Layout;
global using Avalonia.Media;
global using Avalonia.Media.Imaging;
global using Avalonia.Styling;
global using Avalonia.Threading;
global using Avalonia.VisualTree;
global using Pebbles.Cross;
global using Ellipse = Avalonia.Controls.Shapes.Ellipse;
global using Rectangle = Avalonia.Controls.Shapes.Rectangle;
global using TextBox = Pebbles.Cross.TextBox;
global using ComboBoxItem = Avalonia.Controls.ComboBoxItem;
global using Path = System.IO.Path;
global using OpenFileDialog = Pebbles.Cross.OpenFileDialog;
global using SaveFileDialog = Pebbles.Cross.SaveFileDialog;
global using OpenFolderDialog = Pebbles.Cross.OpenFolderDialog;
using System.Collections;
using System.ComponentModel;
using Avalonia.Controls.Templates;
using Avalonia.Data.Converters;
using Avalonia.Platform.Storage;

namespace Pebbles.Cross;

// The parts of the Windows window toolkit that Avalonia names or does differently. With these, one source makes the window for Windows, macOS and Linux.

public static class Look
{
    public static readonly FontFamily Font = new("fonts:Inter#Inter, $Default");
    public static Pen Pen(IBrush b, double w) => new(b, w, lineCap: PenLineCap.Round);
    public static IBrush Glow(Color a, Color b, double r = .5) => new RadialGradientBrush { GradientStops = { new(a, 0), new(b, 1) }, RadiusX = new(r, RelativeUnit.Relative), RadiusY = new(r, RelativeUnit.Relative) };
}
public static class ColorConverter { public static object ConvertFromString(string s) => Color.Parse(s); }
public static class FontWeights { public static FontWeight Normal => FontWeight.Normal; public static FontWeight Medium => FontWeight.Medium; public static FontWeight SemiBold => FontWeight.SemiBold; public static FontWeight Bold => FontWeight.Bold; }
public static class FontStyles { public static FontStyle Normal => FontStyle.Normal; public static FontStyle Italic => FontStyle.Italic; }
public static class FontStretches { public static FontStretch Normal => FontStretch.Normal; }
public static class Cursors { public static readonly Cursor Hand = new(StandardCursorType.Hand), Arrow = new(StandardCursorType.Arrow), Wait = new(StandardCursorType.Wait); }
public static class Keyboard { public static KeyModifiers Modifiers { get; internal set; } }
public static class ModifierKeys { public const KeyModifiers None = KeyModifiers.None, Shift = KeyModifiers.Shift, Alt = KeyModifiers.Alt; public static readonly KeyModifiers Control = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control; }
public static class SystemParameters { public static bool ClientAreaAnimation => !AppPathsTest; private static bool AppPathsTest => Services.AppPaths.IsTest; }
public record DoubleAnimation(double? From, double To, TimeSpan Time) { public DoubleAnimation(double to, TimeSpan t) : this(null, to, t) { } public object? EasingFunction { get; set; } }

public static class Ui
{
    public static void BeginInvoke(Action a) => Dispatcher.UIThread.Post(a);
    public static void BeginInvoke(Action a, DispatcherPriority p) => Dispatcher.UIThread.Post(a, p);
    public static T Invoke<T>(Func<T> f) => Dispatcher.UIThread.Invoke(f);
    public static void Invoke(Action a) => Dispatcher.UIThread.Invoke(a);
    public static bool CheckAccess() => Dispatcher.UIThread.CheckAccess();
    public static async Task Yield() => await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
    public static void Quit() => (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.Shutdown();
    public static Window? Main => (Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;
    /// <summary>Waits for a window or a file choice while the rest of the window keeps drawing.</summary>
    public static T Wait<T>(Task<T> t) { if (!t.IsCompleted) { var f = new DispatcherFrame(); t.ContinueWith(_ => f.Continue = false, TaskScheduler.FromCurrentSynchronizationContext()); Dispatcher.UIThread.PushFrame(f); } return t.GetAwaiter().GetResult(); }
    public static void BeginAnimation(this Control c, AvaloniaProperty p, DoubleAnimation a)
    {
        c.Transitions = null; if (a.From is { } x) c.SetValue(p, x); if (SystemParameters.ClientAreaAnimation) c.Transitions = new() { new Avalonia.Animation.DoubleTransition { Property = p, Duration = a.Time } }; c.SetValue(p, a.To);
    }
    public static object Res(string k) => Application.Current!.FindResource(k)!;
    public static Rect WithX(this Rect r, double x) => new(x, r.Y, r.Width, r.Height); public static Rect WithY(this Rect r, double y) => new(r.X, y, r.Width, r.Height);
    public static void ScrollToTop(this ScrollViewer s) => s.Offset = new(s.Offset.X, 0); public static void ScrollToBottom(this ScrollViewer s) => s.ScrollToEnd();
    public static void ScrollToVerticalOffset(this ScrollViewer s, double y) => s.Offset = new(s.Offset.X, y);
}

public static class VisualTreeHelper { public static int GetChildrenCount(Visual v) => v.GetVisualChildren().Count(); public static Visual GetChild(Visual v, int i) => v.GetVisualChildren().ElementAt(i); }
public static class CompositionTarget
{
    private static EventHandler? _all; private static DispatcherTimer? _t;
    public static event EventHandler? Rendering { add { _all += value; if (_t == null) { _t = new() { Interval = TimeSpan.FromMilliseconds(16) }; _t.Tick += (s, e) => _all?.Invoke(s, e); } _t.Start(); } remove { _all -= value; if (_all == null) _t?.Stop(); } }
}
public class AppPage : UserControl { public event EventHandler<KeyEventArgs>? PreviewKeyDown; public AppPage() => AddHandler(KeyDownEvent, (s, e) => PreviewKeyDown?.Invoke(s, e), RoutingStrategies.Tunnel); }

/// <summary>A window that can also wait for its answer, as on Windows.</summary>
public class AppWindow : Window
{
    protected override Type StyleKeyOverride => typeof(Window);
    public event EventHandler? StateChanged; public event EventHandler<KeyEventArgs>? PreviewKeyDown; private bool? _answer; private bool _asked;
    public new Window? Owner { get; set; }
    public bool? DialogResult { get => _answer; set { _answer = value; if (_asked) Close(); } }
    public double ActualWidth => Bounds.Width; public double ActualHeight => Bounds.Height;
    public AppWindow()
    {
        AddHandler(KeyDownEvent, (s, e) => { Keyboard.Modifiers = e.KeyModifiers; PreviewKeyDown?.Invoke(s, e); }, RoutingStrategies.Tunnel); AddHandler(KeyUpEvent, (_, e) => Keyboard.Modifiers = e.KeyModifiers, RoutingStrategies.Tunnel); AddHandler(PointerPressedEvent, (_, e) => Keyboard.Modifiers = e.KeyModifiers, RoutingStrategies.Tunnel);
    }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == WindowStateProperty) StateChanged?.Invoke(this, EventArgs.Empty); }
    public bool? ShowDialog() { var t = new TaskCompletionSource<bool>(); Closed += (_, _) => t.TrySetResult(true); _asked = true; if ((Owner ?? Ui.Main) is { IsVisible: true } o && o != this) _ = ShowDialog(o); else Show(); Ui.Wait(t.Task); return _answer; }
}

public enum MessageBoxButton { OK, OKCancel, YesNo, YesNoCancel }
public enum MessageBoxResult { None, OK, Cancel, Yes, No }
public enum MessageBoxImage { None, Information, Warning, Question, Error }
public static class MessageBox
{
    public static MessageBoxResult Show(string text, string title) => Show(null, text, title);
    public static MessageBoxResult Show(Window? owner, string text, string title, MessageBoxButton b = MessageBoxButton.OK, MessageBoxImage i = MessageBoxImage.None, MessageBoxResult first = MessageBoxResult.None)
    {
        var no = b == MessageBoxButton.YesNo ? MessageBoxResult.No : b == MessageBoxButton.OK ? MessageBoxResult.OK : MessageBoxResult.Cancel; var r = no;
        var w = new AppWindow { Title = title, Width = 460, SizeToContent = SizeToContent.Height, CanResize = false, ShowInTaskbar = false, WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner, Background = (IBrush)Application.Current!.FindResource("Bg")! }; if (owner != null) w.Owner = owner;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 20, 0, 0) };
        void Add(string t, MessageBoxResult v, bool main) { var x = new Button { Content = t, MinWidth = 88, Theme = (ControlTheme)Application.Current!.FindResource(main ? "Main" : "Btn")!, IsDefault = first == MessageBoxResult.None ? main : v == first, IsCancel = v == no }; x.Click += (_, _) => { r = v; w.Close(); }; row.Children.Add(x); }
        if (b is MessageBoxButton.OK or MessageBoxButton.OKCancel) { if (b == MessageBoxButton.OKCancel) Add("Cancel", MessageBoxResult.Cancel, false); Add("OK", MessageBoxResult.OK, true); }
        else { if (b == MessageBoxButton.YesNoCancel) Add("Cancel", MessageBoxResult.Cancel, false); Add("No", MessageBoxResult.No, false); Add("Yes", MessageBoxResult.Yes, true); }
        w.Content = new StackPanel { Margin = new(26, 22), Children = { new TextBlock { Text = title, Theme = (ControlTheme)Application.Current!.FindResource("H2")!, Margin = new(0, 0, 0, 8), TextWrapping = TextWrapping.Wrap }, new ScrollViewer { MaxHeight = 420, Content = new TextBlock { Text = text, FontSize = 14, TextWrapping = TextWrapping.Wrap } }, row } };
        w.ShowDialog(); return r;
    }
}

public abstract class FileDialog
{
    public string Filter { get; set; } = ""; public string Title { get; set; } = ""; public string FileName { get; set; } = ""; public string DefaultExt { get; set; } = ""; public string FolderName { get; protected set; } = ""; public string[] FileNames { get; protected set; } = Array.Empty<string>(); public bool Multiselect { get; set; }
    protected List<FilePickerFileType> Types => Filter.Split('|', StringSplitOptions.RemoveEmptyEntries).Chunk(2).Where(x => x.Length == 2).Select(x => new FilePickerFileType(x[0]) { Patterns = x[1].Split(';').Select(p => p == "*.*" ? "*" : p).ToList() }).ToList();
    public bool? ShowDialog(Window? w = null) => Ui.Wait(Pick((w ?? Ui.Main)!.StorageProvider)); protected abstract Task<bool> Pick(IStorageProvider s);
}
public sealed class OpenFileDialog : FileDialog { protected override async Task<bool> Pick(IStorageProvider s) { var l = await s.OpenFilePickerAsync(new() { Title = Title, AllowMultiple = Multiselect, FileTypeFilter = Types }); FileNames = l.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray(); if (FileNames.Length == 0) return false; FileName = FileNames[0]; return true; } }
public sealed class SaveFileDialog : FileDialog { protected override async Task<bool> Pick(IStorageProvider s) { var f = await s.SaveFilePickerAsync(new() { Title = Title, SuggestedFileName = FileName, FileTypeChoices = Types, DefaultExtension = Path.GetExtension(FileName).TrimStart('.'), ShowOverwritePrompt = true }); if (f?.TryGetLocalPath() is not { } p) return false; FileName = p; return true; } }
public sealed class OpenFolderDialog : FileDialog { protected override async Task<bool> Pick(IStorageProvider s) { var l = await s.OpenFolderPickerAsync(new() { Title = Title }); if (l.Select(f => f.TryGetLocalPath()).OfType<string>().FirstOrDefault() is not { } p) return false; FolderName = p; return true; } }

public static class Paste
{
    private static Avalonia.Input.Platform.IClipboard? C => Ui.Main?.Clipboard;
    public static void SetText(string t) { if (C is { } c) _ = c.SetTextAsync(t); } public static void SetDataObject(object t, bool keep = false) => SetText(t.ToString() ?? ""); public static void Clear() { if (C is { } c) _ = c.ClearAsync(); }
#pragma warning disable CS0618
    public static string GetText() => C is { } c ? Ui.Wait(c.GetTextAsync()) ?? "" : "";
#pragma warning restore CS0618
    public static bool ContainsText() => GetText() != "";
}
public static class Drops
{
#pragma warning disable CS0618
    public static bool HasFiles(this DragEventArgs e) => e.Data.Contains(DataFormats.Files); public static string[]? Files(this DragEventArgs e) => e.Data.GetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToArray();
#pragma warning restore CS0618
}

/// <summary>Never gives null, as on Windows.</summary>
public class TextBox : Avalonia.Controls.TextBox { protected override Type StyleKeyOverride => typeof(Avalonia.Controls.TextBox); public new string Text { get => base.Text ?? ""; set => base.Text = value; } public void ScrollToEnd() => CaretIndex = Text.Length; public void ScrollToHome() => CaretIndex = 0; public void AppendText(string t) => Text += t; }
public class PasswordBox : TextBox { public PasswordBox() { PasswordChar = '•'; } public string Password { get => Text; set => Text = value; } }
/// <summary>A choice list in which a new name can be written too.</summary>
public class EditBox : AutoCompleteBox
{
    public new static readonly StyledProperty<string?> TextProperty = AutoCompleteBox.TextProperty;
    public EditBox() { FilterMode = AutoCompleteFilterMode.None; MinimumPrefixLength = 0; }
    public new string Text { get => base.Text ?? ""; set => base.Text = value; }
    public List<object> Items => ItemsSource?.Cast<object>().ToList() ?? new(); public int SelectedIndex { get => Items.FindIndex(x => x.ToString() == Text); set => Text = value >= 0 && value < Items.Count ? Items[value].ToString() ?? "" : ""; }
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e) { base.OnApplyTemplate(e); if (e.NameScope.Find<Button>("PART_Down") is { } b) b.Click += (_, _) => { Focus(); PopulateComplete(); IsDropDownOpen = ItemsSource?.Cast<object>().Any() == true; }; }
}

public record GroupHead(string Name);
public record PropertyGroupDescription(string Property);
/// <summary>A list with a heading for each group.</summary>
public class ListCollectionView : IEnumerable
{
    private readonly IList _l; public ListCollectionView(IList l) => _l = l; public List<PropertyGroupDescription> GroupDescriptions { get; } = new();
    public IEnumerator GetEnumerator()
    {
        if (GroupDescriptions.Count == 0) { foreach (var x in _l) yield return x; yield break; }
        foreach (var g in _l.Cast<object>().GroupBy(x => x.GetType().GetProperty(GroupDescriptions[0].Property)?.GetValue(x)?.ToString() ?? "")) { yield return new GroupHead(g.Key); foreach (var x in g) yield return x; }
    }
}
public class GroupList : ListBox
{
    protected override Type StyleKeyOverride => typeof(ListBox); private IDataTemplate? _row;
    public new IEnumerable? ItemsSource { get => base.ItemsSource; set { if (_row == null && ItemTemplate is { } t) { _row = t; ItemTemplate = new FuncDataTemplate<object>((x, _) => x is GroupHead h ? new TextBlock { Text = h.Name, Theme = (ControlTheme)Application.Current!.FindResource("H2")!, Margin = new(12, 12, 0, 6) } : _row.Build(x)); } base.ItemsSource = value is ListCollectionView v ? v.Cast<object>().ToList() : value; } }
    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e) { base.OnPropertyChanged(e); if (e.Property == SelectedItemProperty && e.NewValue is GroupHead) SelectedIndex++; } // a heading is not a choice
    protected override void PrepareContainerForItemOverride(Control c, object? item, int index) { base.PrepareContainerForItemOverride(c, item, index); c.Theme = (ControlTheme)Application.Current!.FindResource(item is GroupHead ? "HeadRow" : "Row")!; }
}
public static class RoleLook
{
    public static readonly IValueConverter Back = new FuncValueConverter<string?, IBrush>(r => r == "user" ? Brush.Parse("#EAF6F1") : Brushes.Transparent), Name = new FuncValueConverter<string?, string>(r => r switch { "user" => "User", "note" => "Note", _ => "AI" });
}

// ---- drawing ----

public class MouseEventArgs { private readonly PointerEventArgs _e; public MouseEventArgs(PointerEventArgs e) => _e = e; public Point GetPosition(Visual v) => _e.GetPosition(v); public bool Handled { get => _e.Handled; set => _e.Handled = value; } }
public class MouseButtonEventArgs : MouseEventArgs { public MouseButtonEventArgs(PointerEventArgs e) : base(e) { } }
public class MouseWheelEventArgs : MouseEventArgs { public double Delta { get; } public MouseWheelEventArgs(PointerWheelEventArgs e) : base(e) => Delta = e.Delta.Y * 120; }

/// <summary>A control that draws itself.</summary>
public abstract class Drawn : Control
{
    private PointerEventArgs? _now; public double ActualWidth => Bounds.Width; public double ActualHeight => Bounds.Height; public Size RenderSize => Bounds.Size; public event EventHandler? IsVisibleChanged;
    protected virtual void OnRender(Ink2D dc) { } protected virtual void OnMouseLeftButtonDown(MouseButtonEventArgs e) { } protected virtual void OnMouseLeftButtonUp(MouseButtonEventArgs e) { } protected virtual void OnMouseMove(MouseEventArgs e) { } protected virtual void OnMouseLeave(MouseEventArgs e) { } protected virtual void OnMouseWheel(MouseWheelEventArgs e) { }
    public override void Render(DrawingContext c) { base.Render(c); using var d = new Ink2D(c, null); OnRender(d); }
    protected void CaptureMouse() => _now?.Pointer.Capture(this); protected void ReleaseMouseCapture() => _now?.Pointer.Capture(null);
    protected override void OnPointerPressed(PointerPressedEventArgs e) { base.OnPointerPressed(e); if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return; _now = e; OnMouseLeftButtonDown(new(e)); }
    protected override void OnPointerReleased(PointerReleasedEventArgs e) { base.OnPointerReleased(e); if (e.InitialPressMouseButton != MouseButton.Left) return; _now = e; OnMouseLeftButtonUp(new(e)); }
    protected override void OnPointerMoved(PointerEventArgs e) { base.OnPointerMoved(e); _now = e; OnMouseMove(new(e)); }
    protected override void OnPointerExited(PointerEventArgs e) { base.OnPointerExited(e); OnMouseLeave(new(e)); }
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e) { base.OnPointerWheelChanged(e); OnMouseWheel(new(e)); }
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); if (VisualRoot is Control) Watch(); }
    private bool _seen; private void Watch() => LayoutUpdated += (_, _) => { if (IsEffectivelyVisible != _seen) { _seen = IsEffectivelyVisible; IsVisibleChanged?.Invoke(this, EventArgs.Empty); } };
    protected void AddVisualChild(DrawingVisual v) { VisualChildren.Add(v); LogicalChildren.Add(v); }
    protected override Size ArrangeOverride(Size s) { foreach (var v in VisualChildren.OfType<Control>()) v.Arrange(new Rect(s)); return s; }
    protected override Size MeasureOverride(Size s) { foreach (var v in VisualChildren.OfType<Control>()) v.Measure(s); return default; }
}
/// <summary>A layer that keeps what was drawn until it is drawn again.</summary>
public sealed class DrawingVisual : Control
{
    private DrawingGroup _g = new(); private MatrixTransform? _m; public DrawingVisual() => IsHitTestVisible = false;
    public MatrixTransform? Transform { get => _m; set { _m = value; if (value != null) value.PropertyChanged += (_, _) => InvalidateVisual(); InvalidateVisual(); } }
    public Ink2D RenderOpen() { var g = new DrawingGroup(); return new(g.Open(), () => { _g = g; InvalidateVisual(); }); }
    public void Draw(DrawingContext c) => _g.Draw(c);
    public override void Render(DrawingContext c) { using (c.PushTransform(_m?.Matrix ?? Matrix.Identity)) _g.Draw(c); }
}
public sealed class Ink2D : IDisposable
{
    private readonly DrawingContext _c; private readonly Action? _done; private readonly Stack<DrawingContext.PushedState> _p = new(); public Ink2D(DrawingContext c, Action? done) { _c = c; _done = done; }
    public void DrawRectangle(IBrush? b, IPen? p, Rect r) => _c.DrawRectangle(b, p, r); public void DrawRoundedRectangle(IBrush? b, IPen? p, Rect r, double x, double y) => _c.DrawRectangle(b, p, r, x, y); public void DrawEllipse(IBrush? b, IPen? p, Point c, double x, double y) => _c.DrawEllipse(b, p, c, x, y);
    public void DrawGeometry(IBrush? b, IPen? p, Shape2D g) => _c.DrawGeometry(b, p, g.G); public void DrawText(FormattedText t, Point p) => _c.DrawText(t, p); public void DrawLine(IPen p, Point a, Point b) => _c.DrawLine(p, a, b);
    public void PushOpacity(double o) => _p.Push(_c.PushOpacity(o)); public void PushClip(RectangleGeometry r) => _p.Push(_c.PushClip(r.Rect)); public void Pop() => _p.Pop().Dispose();
    public void Dispose() { while (_p.Count > 0) Pop(); if (_done != null) { _c.Dispose(); _done(); } }
}
public sealed class Shape2D : IDisposable
{
    public readonly StreamGeometry G = new(); private StreamGeometryContext? _c; private bool _open, _closed; public FillRule FillRule { get; set; } = FillRule.EvenOdd;
    public Shape2D Open() { _c = G.Open(); _c.SetFillRule(FillRule); return this; } private void End() { if (_open) _c!.EndFigure(_closed); _open = false; }
    public void BeginFigure(Point p, bool filled, bool closed) { End(); _c!.BeginFigure(p, filled); _open = true; _closed = closed; } public void LineTo(Point p, bool stroke, bool smooth) => _c!.LineTo(p); public void BezierTo(Point a, Point b, Point p, bool stroke, bool smooth) => _c!.CubicBezierTo(a, b, p); public void QuadraticBezierTo(Point a, Point p, bool stroke, bool smooth) => _c!.QuadraticBezierTo(a, p);
    public void ArcTo(Point p, Size s, double angle, bool large, SweepDirection d, bool stroke, bool smooth) => _c!.ArcTo(p, s, angle, large, d); public void Dispose() { End(); _c?.Dispose(); _c = null; }
}
/// <summary>A picture of a control or a drawing, saved as PNG.</summary>
public sealed class Snapshot
{
    private readonly RenderTargetBitmap _b; public Snapshot(int w, int h, double x, double y, int format) => _b = new(new PixelSize(w, h));
    public void Render(Visual v) { if (v is DrawingVisual d) { using var c = _b.CreateDrawingContext(); d.Draw(c); } else _b.Render(v); } public void Save(Stream s) => _b.Save(s);
}
public sealed class BitmapFrame { internal Snapshot S = null!; public static BitmapFrame Create(Snapshot s) => new() { S = s }; }
public sealed class PngBitmapEncoder { public List<BitmapFrame> Frames { get; } = new(); public void Save(Stream s) => Frames[0].S.Save(s); }
