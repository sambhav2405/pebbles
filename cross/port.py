"""Makes the Mac and Linux window from the Windows one, so both always look and work the same.

    python cross/port.py            writes cross/gen
    python cross/port.py --check    fails if cross/gen is older than the Windows window

The Windows files are the only place to change a page. cross/Wpf.cs holds the few parts Avalonia does not have.
"""
import pathlib, re, sys
HERE = pathlib.Path(__file__).resolve().parent; ROOT = HERE.parent; GEN = HERE / "gen"
XAML = ["MainWindow", "CodeMapPage", "SetupWindow", "WelcomeWindow"]
CODE = sorted(p.name for p in ROOT.glob("MainWindow*.cs") if p.name != "MainWindow.Windows.cs") + ["CodeMapPage.xaml.cs", "SetupWindow.xaml.cs", "WelcomeWindow.xaml.cs"]
NOTE = "Made by cross/port.py from {}. Change that file, not this one."

def split_items(t, tag, attr):  # <X ...attr="..."...>  ->  yields matches of an opening tag that has the attribute
    return re.finditer(r'<%s\b[^<>]*?\s%s="[^"]*"[^<>]*?/?>' % (tag, re.escape(attr)), t)

def xaml(name):
    t = (ROOT / f"{name}.xaml").read_text(encoding="utf-8-sig"); hooks = []
    t = t.replace("http://schemas.microsoft.com/winfx/2006/xaml/presentation", "https://github.com/avaloniaui")
    t = re.sub(r'(xmlns:x="[^"]+")', r'\1 xmlns:p="clr-namespace:Pebbles.Cross" x:CompileBindings="False"', t, count=1)
    t = t.replace('Icon="Assets/pebbles.ico"', 'Icon="/pebbles.ico"').replace('ResizeMode="NoResize"', 'CanResize="False"')
    t = re.sub(r'<!--.*?-->', '', t, flags=re.S)
    # events that Avalonia sends a different way
    def ev(m):
        tag = m.group(0); x = re.search(r'x:Name="(\w+)"', tag)
        for a, ident in (("PreviewKeyDown", "InputElement.KeyDownEvent"), ("DragOver", "DragDrop.DragOverEvent"), ("Drop", "DragDrop.DropEvent"), ("LostKeyboardFocus", "InputElement.LostFocusEvent")):
            for h in re.findall(r'\s%s="(\w+)"' % a, tag):
                if x is None: tag = re.sub(r'^<([\w:]+)', r'<\1 x:Name="Hook%d"' % len(hooks), tag); x = re.search(r'x:Name="(\w+)"', tag)
                hooks.append((x.group(1), ident, h, a == "PreviewKeyDown"))
            tag = re.sub(r'\s%s="\w+"' % a, '', tag)
        return tag
    t = re.sub(r'<[\w:.]+\s[^<>]*?(?:PreviewKeyDown|DragOver|Drop|LostKeyboardFocus)="[^<>]*?>', ev, t)
    t = t.replace('AllowDrop="True"', 'DragDrop.AllowDrop="True"')
    # looks
    t = t.replace('Visibility="Collapsed"', 'IsVisible="False"').replace('Visibility="Visible"', 'IsVisible="True"').replace('Visibility="Hidden"', 'IsVisible="False"')
    t = re.sub(r'<Button\.Visibility><Binding Path="(\w+)">.*?</Button\.Visibility>', r'<Button.IsVisible><Binding Path="\1"/></Button.IsVisible>', t)
    t = re.sub(r'(?<![\w.])Visibility="(\{[^"]*\})"', r'IsVisible="\1"', t)
    t = re.sub(r'(?<![\w.])Style="', 'Theme="', t); t = t.replace('ItemContainerStyle="', 'ItemContainerTheme="')
    t = re.sub(r'(?<![\w.])ToolTip="', 'ToolTip.Tip="', t)
    t = re.sub(r'\s(?:IsSynchronizedWithCurrentItem|VirtualizingPanel\.\w+)="[^"]*"', '', t)
    t = re.sub(r'(?<![\w.:])(Vertical|Horizontal)ScrollBarVisibility="', r'ScrollViewer.\1ScrollBarVisibility="', t); t = re.sub(r'(<ScrollViewer\b[^<>]*?)ScrollViewer\.', r'\1', t); t = re.sub(r'(<ScrollViewer\b[^<>]*?)ScrollViewer\.', r'\1', t)
    t = re.sub(r'DisplayMemberPath="(\w+)"', r'DisplayMemberBinding="{Binding \1}"', t)
    t = re.sub(r'(<TreeView\b[^<>]*?)SelectedItemChanged=', r'\1SelectionChanged=', t)
    # lists with headings
    def group(m): return m.group(0).replace('<ListBox ', '<p:GroupList ', 1)
    t = re.sub(r'<ListBox (?:(?!<ListBox ).)*?<ListBox\.GroupStyle>.*?</ListBox>', lambda m: re.sub(r'<ListBox\.GroupStyle>.*?</ListBox\.GroupStyle>', '', m.group(0)).replace('<ListBox ', '<p:GroupList ', 1).replace('</ListBox>', '</p:GroupList>').replace('ListBox.ItemTemplate', 'ItemsControl.ItemTemplate'), t, flags=re.S)
    # one look per role in a chat
    def trig(m):
        b = m.group(0); b = re.sub(r'<DataTemplate\.Triggers>.*?</DataTemplate\.Triggers>', '', b, flags=re.S)
        b = b.replace('Background="Transparent"', 'Background="{Binding Role, Converter={x:Static p:RoleLook.Back}}"', 1); return b.replace('x:Name="b" ', '').replace('x:Name="w" Text="AI"', 'Text="{Binding Role, Converter={x:Static p:RoleLook.Name}}"')
    t = re.sub(r'<DataTemplate>(?:(?!<DataTemplate>).)*?<DataTemplate\.Triggers>.*?</DataTemplate>', trig, t, flags=re.S)
    # controls of our own
    t = re.sub(r'<ComboBox ([^<>]*?)IsEditable="True"([^<>]*?)/>', r'<p:EditBox \1\2/>', t)
    t = re.sub(r'<PasswordBox ', '<p:PasswordBox ', t)
    t = re.sub(r'<(/?)TextBox(?=[\s/>])', r'<\1p:TextBox', t)
    t = re.sub(r'<p:TextBox(?=[^<>]*?\sText="\{Binding)([^<>]*?/>)', r'<TextBox\1', t); t = re.sub(r'(<ListBox\b[^<>]*?)\sHorizontalContentAlignment="\w+"', r'\1', t)
    t = re.sub(r'FontFamily="Cascadia Mono[^"]*"', 'FontFamily="Menlo, DejaVu Sans Mono, Liberation Mono, Cascadia Mono, monospace"', t)
    t = t.replace(' x:Name="ProjectCol"', '').replace(' x:Name="ReaderCol"', '').replace('<Grid><Grid.RowDefinitions><RowDefinition/><RowDefinition x:Name="PickLow"', '<Grid x:Name="PickRows"><Grid.RowDefinitions><RowDefinition/><RowDefinition')
    for a, b in WORDS: t = t.replace(a, b)
    h = "".join(f"        {n}.AddHandler({e}, {f}, {'RoutingStrategies.Tunnel' if tun else 'RoutingStrategies.Bubble'});\n" for n, e, f, tun in hooks)
    return f"<!-- {NOTE.format(name + '.xaml')} -->\n" + t, h

WORDS = [  # what is different on a Mac or Linux computer
    ("Personal chats are encrypted for your Windows account, and key files such as .env are never shown.", "Personal chats are encrypted with a key that only your user account can open, and key files such as .env are never shown."),
    ("Unlock with your Windows PIN, face or fingerprint.", "Open them with your vault password."), ("asks for your Windows PIN", "asks for your vault password"),
    ("Automatic installation is available for the Windows setup edition. Portable users can download the new ZIP from GitHub.", "This copy cannot replace itself. Download the new version from GitHub."),
    ("Start with Windows", "Start when I sign in"), ("the Recycle Bin", "the Trash"), ("this PC", "this computer"), ("This PC", "This computer"), ("their PC", "their computer"), ("your PC", "your computer"), ("friend's PC", "friend's computer"), ("the PC is idle", "the computer is idle"),
]
SUBS = [
    (r'private void LockVault\(\) \{', 'private void LockVault() { VaultPassword.Forget();'),
    (r'^using (System\.Windows[\w.]*|Microsoft\.Win32|Windows\.Security[\w.]*|System\.Runtime\.InteropServices);[^\n]*\n', ''),
    (r'Microsoft\.Win32\.', ''), (r'System\.Windows\.(?:Media\.Imaging|Media\.Animation|Media|Threading|Controls|Data|Input|Shapes|Documents)\.', ''), (r'System\.Windows\.', ''),
    (r'System\.Runtime\.InteropServices\.COMException', 'InvalidOperationException'),
    (r'\.IsVisible\b', '.IsEffectivelyVisible'),
    (r'\bVisibility\.Visible\b', 'true'), (r'\bVisibility\.(?:Collapsed|Hidden)\b', 'false'), (r'\.Visibility\b', '.IsVisible'), (r'\bVisibility = ', 'IsVisible = '), (r'\bVisibility (\w+)', r'bool \1'),
    (r'(partial class \w+Window) : Window\b', r'\1 : AppWindow'),
    (r'\((?:Style)\)', '(ControlTheme)'), (r'\bStyle = ', 'Theme = '), (r'\.Style\b(?= = )', '.Theme'),
    (r'(\w)\.ToolTip = ', r'\1[ToolTip.TipProperty] = '), (r'(?<![\w.])ToolTip = ', '[ToolTip.TipProperty] = '),
    (r'\bFrameworkElement\b', 'Control'), (r'\bUIElement\b', 'Control'), (r'\bDependencyObject\b', 'Visual'),
    (r'(?<![\w.])Dispatcher\.', 'Ui.'), (r'\bDispatcherPriority\.ApplicationIdle', 'DispatcherPriority.ApplicationIdle'),
    (r'Application\.Current\.Shutdown\(\)', 'Ui.Quit()'),
    (r'\(Brush\)', '(IBrush)'), (r'\bBrush (\w+) = ', r'IBrush \1 = '),
    (r'RoutedPropertyChangedEventArgs<double>', 'RangeBaseValueChangedEventArgs'), (r'RoutedPropertyChangedEventArgs<object>', 'SelectionChangedEventArgs'),
    (r'(?<![\w.])FindResource\(', 'Ui.Res('), (r'(?<![\w.])Clipboard\.', 'Paste.'), (r'(?<![\w.(])Brush (\w)', r'IBrush \1'), (r'\bAutomation\.AutomationProperties', 'AutomationProperties'),
    (r'\.VerticalOffset\b', '.Offset.Y'), (r'\.ScrollableHeight\b', '.ScrollBarMaximum.Y'), (r'\bMapView\.Actual(Width|Height)', r'MapView.Bounds.\1'),
    (r'(partial class \w+Page) : UserControl', r'\1 : AppPage'), (r'RoutedEventHandler\?', 'EventHandler<RoutedEventArgs>?'), (r'e\.OriginalSource', 'e.Source'), (r'e\.NewValue as TreeViewItem', 'Files.SelectedItem as TreeViewItem'),
    (r'e\.Effects = e\.Data\.GetDataPresent\(DataFormats\.FileDrop\)', 'e.DragEffects = e.HasFiles()'), (r'e\.Data\.GetData\(DataFormats\.FileDrop\) is string\[\]', 'e.Files() is { } '),
    (r'_ = Ui\.Begin', 'Ui.Begin'), (r'_ = Dispatcher\.Begin', 'Ui.Begin'), (r', br, 1\.0\)', ', br)'), (r'\bPixelFormats\.Pbgra32\b', '0'), (r'new RenderTargetBitmap\(', 'new Snapshot('),
    (r'new FontFamily\("[^"]*"\)', 'Look.Font'),
]
def code(name, hook=""):
    t = (ROOT / name).read_text(encoding="utf-8-sig")
    for a, b in SUBS: t = re.sub(a, b, t, flags=re.M)
    for a, b in WORDS: t = t.replace(a, b)
    if name.count(".xaml.cs"): t = t.replace("InitializeComponent();", "InitializeComponent(); Hooks();", 1); cls = name[:-8]; hook += "        void Hide() { foreach (var c in Browse.Children.Where(c => Grid.GetColumn(c) == 0 && Grid.GetColumnSpan(c) == 1)) c.IsVisible = ProjectCol.Width.Value > 0; }\n        ProjectCol.PropertyChanged += (_, _) => Hide(); Hide(); // a column of width 0 does not hide what is in it here\n" if cls == "MainWindow" else ""; ctor = f"    public {cls}() : this(new Services.Brain()) {{ }}\n" if "Window" in cls else ""; t += f"\npublic partial class {cls}\n{{\n{ctor}    private void Hooks()\n    {{\n{hook}    }}\n}}\n"
    return f"// {NOTE.format(name)}\n" + t

def view(name):
    t = (ROOT / "Controls" / name).read_text(encoding="utf-8-sig")
    t = re.sub(r'^using System\.Windows[\w.]*;[^\n]*\n', '', t, flags=re.M)
    t = re.sub(r'\s*double dpi = VisualTreeHelper[^;]*;', ' ', t); t = re.sub(r', dpi\)', ')', t)
    t = re.sub(r': FrameworkElement', ': Drawn', t); t = re.sub(r'\bBrush\b(?!es)', 'IBrush', t)
    t = re.sub(r'DrawingContext\b', 'Ink2D', t); t = re.sub(r'\bStreamGeometry(Context)?\b', 'Shape2D', t); t = re.sub(r'\bGeometry Circles', 'Shape2D Circles', t)
    t = re.sub(r'new RadialGradientBrush\(', 'Look.Glow(', t); t = re.sub(r'\) \{ RadiusX = ([.\d]+), RadiusY = [.\d]+ \}', r', \1)', t)
    t = re.sub(r'\bnew Pen\(', 'Look.Pen(', t); t = re.sub(r'\) \{ StartLineCap = PenLineCap\.Round, EndLineCap = PenLineCap\.Round \}', ')', t)
    t = re.sub(r'private static T F<T>\(T f\) where T : Freezable \{[^}]*\}', 'private static T F<T>(T f) => f;', t); t = re.sub(r'\s?\b\w+\.Freeze\(\);', '', t)
    t = re.sub(r'new FontFamily\("[^"]*"\)|new\("Segoe UI Variable[^"]*"\)', 'Look.Font', t)
    t = re.sub(r'(?<![\w.])ToolTip = ', 'this[ToolTip.TipProperty] = ', t); t = re.sub(r'\.Visibility\b', '.IsVisible', t)
    t = re.sub(r'\((\w+(?:\[\w+\])?) - (_?\w+)\)\.Length', r'((Vector)(\1 - \2)).Length', t); t = t.replace('var v = b - a;', 'Vector v = b - a;').replace('var end = b - mid; end.Normalize();', 'Vector end = b - mid; end = end.Normalize();').replace('var d = m - _from;', 'Vector d = m - _from;')
    t = re.sub(r'\b(r|box)\.([XY]) = ([^;]+);', r'\1 = \1.With\2(\3);', t); t = t.replace('.IntersectsWith(', '.Intersects(').replace('FillRule.Nonzero', 'FillRule.NonZero')
    t = re.sub(r'^[^\n]*(?:VisualChildrenCount|GetVisualChild)[^\n]*\n', '', t, flags=re.M)
    for a, b in WORDS: t = t.replace(a, b)
    return f"// {NOTE.format('Controls/' + name)}\n" + t

out = {}; hooks = {}
for n in XAML: out[n + ".axaml"], hooks[n] = xaml(n)
for n in CODE: out[n.replace(".xaml.cs", ".axaml.cs")] = code(n, hooks.get(n[:-8], "") if n.endswith(".xaml.cs") else "")
for p in sorted((ROOT / "Controls").glob("*.cs")): out[p.name] = view(p.name)
if "--shots" in sys.argv:
    s = code("Shots.cs"); s = re.sub(r'void Snap\(string n\) \{.*', 'void Snap(string n) { var b = new Snapshot((int)w.Bounds.Width, (int)w.Bounds.Height, 96, 96, 0); b.Render(w); using var f = File.Create(Path.Combine(dir, n + ".png")); b.Save(f); }', s)
    s = re.sub(r'(\w+)\.FindName\(', r'\1.FindControl<Control>(', s).replace("(T)w.Find", "(T)(object)w.Find").replace(", Left = -9000, Top = 0,", ", Position = new(-9000, 0),").replace("Primitives.ButtonBase.ClickEvent", "Button.ClickEvent"); s = re.sub(r'Ui\.Yield\([^)]*\)', 'Ui.Yield()', s); s = re.sub(r'[\w.<>()"]+\.Items\.Refresh\(\);', '', s)
    s = s.replace("(T)p.Find", "(T)(object)p.Find"); out["Shots.cs"] = s  # only for comparing pictures with the Windows window, never kept
if "--check" in sys.argv:
    bad = [n for n, t in out.items() if not (GEN / n).exists() or (GEN / n).read_text(encoding="utf-8").replace("\r", "") != t.replace("\r", "")] + [p.name for p in GEN.iterdir() if p.name not in out]
    print("cross/gen is up to date" if not bad else "Run python cross/port.py. Old: " + ", ".join(bad)); sys.exit(1 if bad else 0)
GEN.mkdir(exist_ok=True)
for p in GEN.iterdir():
    if p.name not in out: p.unlink()
for n, t in out.items():
    if not (GEN / n).exists() or (GEN / n).read_text(encoding="utf-8") != t: (GEN / n).write_text(t, encoding="utf-8", newline="\n")
print(len(out), "files")
