using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Pebbles.Services;
using Fn = Pebbles.Services.CodeGraph.Fn;

namespace Pebbles.Controls;

/// <summary>A project's code as a map: folders hold files, files hold functions as dots. Pointing at a dot draws who calls it and what it calls.</summary>
public sealed class CodeMapView : FrameworkElement
{
    private struct Disc { public double X, Y, R; }
    private CodeGraph? _g; private Point[] _at = Array.Empty<Point>(); private double[] _r = Array.Empty<double>(); private List<(string Name, Disc D, int N)> _files = new(), _dirs = new();
    private readonly Dictionary<(int, int), List<int>> _grid = new(); private const double Cell = 60; private double _size = 1, _zoom = 1; private Vector _pan; private Point _from; private Vector _was; private bool _down, _moved, _fit = true;
    private readonly DrawingVisual _base = new(), _top = new(); private readonly MatrixTransform _m = new(); private int _hot = -1, _pick = -1; private HashSet<int> _marked = new();

    /// <summary>The function under the mouse, or -1.</summary>
    public event Action<int>? Hover; /// <summary>The function that was clicked, or -1.</summary>
    public event Action<int>? Picked;

    private static Brush B(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }
    private static Pen P(string c, double w, bool dash = false) { var p = new Pen(B(c), w) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; if (dash) p.DashStyle = new DashStyle(new double[] { 3, 3 }, 0); p.Freeze(); return p; }
    public const string InColor = "#1D5FBF", OutColor = "#B45309"; // blue and orange stay apart for colour-blind eyes
    private static readonly Brush Back = B("#F9FAFB"), DirB = B("#ECEFF4"), FileB = B("#FFFFFF"), Dot = B("#3B9E90"), Type = B("#0C5E53"), Lone = B("#BFC6D1"), Ink = B("#14171C"), Soft = B("#5F6775"), InB = B(InColor), OutB = B(OutColor), Veil = B("#A6F9FAFB"), TagFill = B("#F5FFFFFF"), Me = B("#14171C"), Mark1 = B("#0F766E");
    private static readonly Pen FileP = P("#D7DCE4", 1), InP = P(InColor, 1.6), OutP = P(OutColor, 1.6), InD = P(InColor, 1.4, true), OutD = P(OutColor, 1.4, true), TagP = P("#DFE2E8", 1), White = P("#FFFFFF", 1.5);
    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI, Nirmala UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Bold = new(new FontFamily("Segoe UI Variable Text, Segoe UI, Nirmala UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    public CodeMapView() { AddVisualChild(_base); AddVisualChild(_top); _base.Transform = _m; ClipToBounds = true; Focusable = true; Cursor = Cursors.Hand; SizeChanged += (_, _) => { if (_fit) Fit(); else Place(); }; }
    protected override int VisualChildrenCount => 2; protected override Visual GetVisualChild(int i) => i == 0 ? _base : _top;
    protected override void OnRender(DrawingContext dc) => dc.DrawRectangle(Back, null, new Rect(RenderSize)); // also catches the mouse

    // ---- where everything stands ----

    /// <summary>Puts circles next to each other without overlap, the largest in the middle.</summary>
    private static Disc[] Pack(double[] r, double gap, out double radius)
    {
        var o = new Disc[r.Length]; var grid = new Dictionary<(int, int), List<int>>(); double cell = Math.Max(1, r.DefaultIfEmpty(1).Max() * 2 + gap), a = 0, d = 0; radius = 0;
        foreach (var i in Enumerable.Range(0, r.Length).OrderByDescending(i => r[i]).ThenBy(i => i))
        {
            if (radius == 0) { o[i] = new() { R = r[i] }; radius = r[i]; Put(i); continue; } double step = Math.Max(2, r[i] * 0.5); d = Math.Max(0, d - step * 3);
            for (; ; a += step / Math.Max(step, d), d += step * step / Math.Max(step, d) / 6.3) { double x = Math.Cos(a) * d, y = Math.Sin(a) * d * 0.82; if (!Free(x, y, r[i])) continue; o[i] = new() { X = x, Y = y, R = r[i] }; radius = Math.Max(radius, Math.Sqrt(x * x + y * y) + r[i]); Put(i); break; }
        }
        return o;
        void Put(int i) { var k = ((int)Math.Floor(o[i].X / cell), (int)Math.Floor(o[i].Y / cell)); if (!grid.TryGetValue(k, out var l)) grid[k] = l = new(); l.Add(i); }
        bool Free(double x, double y, double q) { int cx = (int)Math.Floor(x / cell), cy = (int)Math.Floor(y / cell); for (int u = -1; u <= 1; u++) for (int v = -1; v <= 1; v++) if (grid.TryGetValue((cx + u, cy + v), out var l)) foreach (var j in l) { double dx = o[j].X - x, dy = o[j].Y - y, s = o[j].R + q + gap; if (dx * dx + dy * dy < s * s) return false; } return true; }
    }

    private sealed record Plan(CodeGraph G, Point[] At, double[] R, List<(string, Disc, int)> Files, List<(string, Disc, int)> Dirs, double Size);
    private static Plan Make(CodeGraph g)
    {
        var at = new Point[g.Fns.Count]; var r = new double[g.Fns.Count]; for (int i = 0; i < r.Length; i++) r[i] = Math.Min(11, 3.6 + Math.Sqrt(g.In[i].Count) * 1.15);
        var files = new List<(string, Disc, int)>(); var dirs = new List<(string, Disc, int)>(); var groups = g.Fns.GroupBy(f => f.File).GroupBy(f => Path.GetDirectoryName(f.Key)?.Replace('\\', '/') ?? "").ToList(); var inner = new List<(string Dir, List<(string File, Fn[] F, Disc[] D, double R)> L, Disc[] P, double R)>();
        foreach (var dir in groups) { var l = dir.Select(f => { var fs = f.OrderBy(x => x.Line).ToArray(); var d = Pack(fs.Select(x => r[x.Id]).ToArray(), 4, out var q); return (f.Key, fs, d, q + 7); }).ToList(); var p = Pack(l.Select(x => x.Item4).ToArray(), 7, out var big); inner.Add((dir.Key, l, p, big + 12)); }
        var outer = Pack(inner.Select(x => x.R).ToArray(), 16, out var size);
        for (int i = 0; i < inner.Count; i++) { var d = inner[i]; dirs.Add((d.Dir == "" ? Path.GetFileName(g.Root) : d.Dir, outer[i], d.L.Count)); for (int j = 0; j < d.L.Count; j++) { var f = d.L[j]; double x = outer[i].X + d.P[j].X, y = outer[i].Y + d.P[j].Y; files.Add((f.File, new() { X = x, Y = y, R = f.R }, f.F.Length)); for (int k = 0; k < f.F.Length; k++) at[f.F[k].Id] = new(x + f.D[k].X, y + f.D[k].Y); } }
        return new(g, at, r, files, dirs, size);
    }

    public async Task Show(CodeGraph g)
    {
        var p = await Task.Run(() => Make(g)); (_g, _at, _r, _files, _dirs, _size) = (p.G, p.At, p.R, p.Files, p.Dirs, p.Size); _hot = _pick = -1; _grid.Clear();
        for (int i = 0; i < _at.Length; i++) { var k = Slot(_at[i]); if (!_grid.TryGetValue(k, out var l)) _grid[k] = l = new(); l.Add(i); }
        using (var dc = _base.RenderOpen())
        {
            dc.DrawGeometry(DirB, null, Circles(_dirs.Select(x => (new Point(x.D.X, x.D.Y), x.D.R)))); dc.DrawGeometry(FileB, FileP, Circles(_files.Select(x => (new Point(x.D.X, x.D.Y), x.D.R))));
            foreach (var part in Enumerable.Range(0, _at.Length).GroupBy(i => g.Fns[i].IsType ? Type : g.In[i].Count + g.Out[i].Count == 0 ? Lone : Dot)) foreach (var some in part.Chunk(1500)) dc.DrawGeometry(part.Key, null, Circles(some.Select(i => (_at[i], _r[i]))));
        }
        _fit = true; Fit();
    }
    private static Geometry Circles(IEnumerable<(Point, double)> l) { var s = new StreamGeometry { FillRule = FillRule.Nonzero }; using (var c = s.Open()) foreach (var (p, r) in l) { c.BeginFigure(new(p.X - r, p.Y), true, true); c.ArcTo(new(p.X + r, p.Y), new(r, r), 0, false, SweepDirection.Clockwise, true, false); c.ArcTo(new(p.X - r, p.Y), new(r, r), 0, false, SweepDirection.Clockwise, true, false); } s.Freeze(); return s; }
    private static (int, int) Slot(Point p) => ((int)Math.Floor(p.X / Cell), (int)Math.Floor(p.Y / Cell));

    /// <summary>Shows only these functions strongly, the rest stays pale.</summary>
    public void Mark(IEnumerable<int>? ids) { _marked = ids?.ToHashSet() ?? new(); if (_marked.Count > 0) { _pick = -1; Fit(); } else Draw(); }
    public void Clear() { _g = null; _marked = new(); _hot = _pick = -1; using (_base.RenderOpen()) { } Draw(); }
    public void Fit() { if (ActualWidth < 10 || _g == null) return; _fit = true; double l = _dirs.Min(x => x.D.X - x.D.R), r = _dirs.Max(x => x.D.X + x.D.R), t = _dirs.Min(x => x.D.Y - x.D.R), b = _dirs.Max(x => x.D.Y + x.D.R); _zoom = Math.Min(3, Math.Min((ActualWidth - 40) / (r - l), Math.Max(80, ActualHeight - 100) / (b - t))); _pan = new(ActualWidth / 2 - (l + r) / 2 * _zoom, 26 + Math.Max(80, ActualHeight - 100) / 2 - (t + b) / 2 * _zoom); Place(); }
    private void Place() { _m.Matrix = new Matrix(_zoom, 0, 0, _zoom, _pan.X, _pan.Y); Draw(); }
    private Point S(Point p) => new(p.X * _zoom + _pan.X, p.Y * _zoom + _pan.Y);

    /// <summary>Marks a function and brings it into view.</summary>
    public void Pick(int id, bool go = true)
    {
        _pick = id; _hot = -1; if (id >= 0 && go) { var s = S(_at[id]); if (_zoom < 0.9 || s.X < 60 || s.Y < 60 || s.X > ActualWidth - 60 || s.Y > ActualHeight - 60) { _fit = false; _zoom = Math.Max(_zoom, 1.3); _pan = new(ActualWidth / 2 - _at[id].X * _zoom, ActualHeight / 2 - _at[id].Y * _zoom); } } Place();
    }

    // ---- names and lines on top ----

    private void Draw()
    {
        using var dc = _top.RenderOpen(); if (_g == null) return; double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip; var taken = new List<Rect>(); var view = new Rect(RenderSize); int f = _hot >= 0 ? _hot : _pick;
        FormattedText T(string s, double size, Brush b, bool bold = false, double max = 260) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? Bold : Face, size, b, dpi) { MaxTextWidth = max, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        bool Label(string s, Point c, double size, Brush b, bool bold, bool box, double max = 260, bool force = false) { if (!force && !view.Contains(c)) return false; var t = T(s, size, b, bold, max); var r = new Rect(c.X - t.Width / 2 - 6, c.Y - t.Height / 2 - 2, t.Width + 12, t.Height + 4); if (box) { r.X = Math.Clamp(r.X, 4, Math.Max(4, ActualWidth - r.Width - 4)); r.Y = Math.Clamp(r.Y, 4, Math.Max(4, ActualHeight - r.Height - 4)); } if (!view.IntersectsWith(r) || !force && taken.Any(x => x.IntersectsWith(r))) return false; taken.Add(r); if (box) dc.DrawRoundedRectangle(TagFill, TagP, r, 6, 6); dc.DrawText(t, new(r.X + 6, r.Y + 2)); return true; }
        if (f >= 0)
        {
            dc.DrawRectangle(Veil, null, view); var me = S(_at[f]); var near = new List<(int Id, bool In, bool Sure)>(); foreach (var (x, sure) in _g.In[f]) near.Add((x, true, sure)); foreach (var (x, sure) in _g.Out[f]) near.Add((x, false, sure));
            foreach (var n in near.Take(400)) Line(dc, n.In ? S(_at[n.Id]) : me, n.In ? me : S(_at[n.Id]), n.In ? n.Sure ? InP : InD : n.Sure ? OutP : OutD, n.In ? InB : OutB, n.In ? _r[f] * _zoom : _r[n.Id] * _zoom);
            foreach (var n in near.Take(400)) dc.DrawEllipse(n.In ? InB : OutB, White, S(_at[n.Id]), Math.Max(4, _r[n.Id] * _zoom), Math.Max(4, _r[n.Id] * _zoom)); double mr = Math.Max(7, _r[f] * _zoom + 2); dc.DrawEllipse(Me, White, me, mr, mr);
            Label(_g.Fns[f].Full, new(me.X, me.Y - mr - 14), 14, Ink, true, true, 340, true); int left = 26; foreach (var n in near.OrderByDescending(n => _g.In[n.Id].Count)) { var s = S(_at[n.Id]); if (left > 0 && view.Contains(s) && Label(_g.Fns[n.Id].Full, new(s.X, s.Y + Math.Max(4, _r[n.Id] * _zoom) + 12), 12, n.In ? InB : OutB, false, true)) left--; }
            return;
        }
        if (_marked.Count > 0)
        {
            dc.DrawRectangle(Veil, null, view); foreach (var i in _marked) foreach (var (x, sure) in _g.Out[i]) if (_marked.Contains(x)) Line(dc, S(_at[i]), S(_at[x]), sure ? OutP : OutD, OutB, _r[x] * _zoom);
            foreach (var i in _marked) { double q = Math.Max(5, _r[i] * _zoom); dc.DrawEllipse(_g.Fns[i].IsType ? Type : Mark1, White, S(_at[i]), q, q); } int show = 24; foreach (var i in _marked.OrderByDescending(i => _g.In[i].Count(x => _marked.Contains(x.From)) + _g.Out[i].Count(x => _marked.Contains(x.To)))) { var s = S(_at[i]); if (show > 0 && Label(_g.Fns[i].Full, new(s.X, s.Y + Math.Max(5, _r[i] * _zoom) + 12), 12, Ink, false, true)) show--; } return;
        }
        if (_zoom * 7 > 11) foreach (var i in Seen(view)) { var s = S(_at[i]); if (_g.Fns[i].Kind != "file") Label(_g.Fns[i].Name, new(s.X, s.Y + _r[i] * _zoom + 8), 11, Ink, _g.Fns[i].IsType, false, 150); if (taken.Count > 260) break; }
        foreach (var (name, d, n) in _files.OrderByDescending(x => x.D.R)) { double r = d.R * _zoom; if (r < 24) break; var c = S(new(d.X, d.Y - d.R)); Label(Path.GetFileName(name), new(c.X, c.Y + 2), 11.5, Ink, true, true, Math.Max(60, r * 2)); if (taken.Count > 320) break; }
        if (_dirs.Count > 1) foreach (var (name, d, n) in _dirs.OrderByDescending(x => x.D.R)) { double r = d.R * _zoom; if (r < 26) break; var c = S(new(d.X, d.Y + d.R)); Label(name.Length > 34 ? "…" + name[^33..] : name, new(c.X, c.Y - 4), 12, Soft, true, true, Math.Max(90, r * 2)); }
    }
    private IEnumerable<int> Seen(Rect v) { var a = Slot(new((v.Left - _pan.X) / _zoom, (v.Top - _pan.Y) / _zoom)); var b = Slot(new((v.Right - _pan.X) / _zoom, (v.Bottom - _pan.Y) / _zoom)); var l = new List<int>(); for (int x = a.Item1; x <= b.Item1; x++) for (int y = a.Item2; y <= b.Item2; y++) if (_grid.TryGetValue((x, y), out var c)) l.AddRange(c); return l.OrderByDescending(i => _r[i]); }
    private static void Line(DrawingContext dc, Point a, Point b, Pen p, Brush fill, double stop)
    {
        var v = b - a; double len = v.Length; if (len < 2) return; var side = new Vector(-v.Y, v.X) * Math.Min(0.16, 26 / len); var mid = a + v / 2 + side; var end = b - mid; end.Normalize(); var tip = b - end * (Math.Max(4, stop) + 2); var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(a, false, false); c.QuadraticBezierTo(mid, tip, true, true); } g.Freeze(); dc.DrawGeometry(null, p, g);
        var n = new Vector(-end.Y, end.X); var h = new StreamGeometry(); using (var c = h.Open()) { c.BeginFigure(tip, true, true); c.LineTo(tip - end * 8 + n * 4, true, false); c.LineTo(tip - end * 8 - n * 4, true, false); } h.Freeze(); dc.DrawGeometry(fill, null, h);
    }

    // ---- mouse ----

    private int Under(Point m) { if (_g == null) return -1; var w = new Point((m.X - _pan.X) / _zoom, (m.Y - _pan.Y) / _zoom); var k = Slot(w); int best = -1; double top = double.MaxValue; for (int u = -1; u <= 1; u++) for (int v = -1; v <= 1; v++) if (_grid.TryGetValue((k.Item1 + u, k.Item2 + v), out var l)) foreach (var i in l) { double d = (_at[i] - w).Length - _r[i]; if (d < top && d < 6 / _zoom) { top = d; best = i; } } return best; }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); _down = true; _moved = false; _from = e.GetPosition(this); _was = _pan; CaptureMouse(); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var m = e.GetPosition(this); if (_down) { var d = m - _from; if (!_moved && d.Length < 4) return; _moved = true; _fit = false; _pan = _was + d; Place(); return; }
        var u = Under(m); if (u == _hot) return; _hot = u; Draw(); Hover?.Invoke(u);
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (!_down) return; _down = false; ReleaseMouseCapture(); if (_moved) return; var u = Under(e.GetPosition(this)); _pick = u; _hot = -1; Draw(); Picked?.Invoke(u); }
    protected override void OnMouseLeave(MouseEventArgs e) { if (_hot < 0) return; _hot = -1; Draw(); Hover?.Invoke(-1); }
    protected override void OnMouseWheel(MouseWheelEventArgs e) => Zoom(e.Delta > 0 ? 1.2 : 1 / 1.2, e.GetPosition(this));
    public void Zoom(double by, Point? at = null) { var m = at ?? new(ActualWidth / 2, ActualHeight / 2); var z = Math.Clamp(_zoom * by, 0.02, 8); _pan = new(m.X - (m.X - _pan.X) * z / _zoom, m.Y - (m.Y - _pan.Y) * z / _zoom); _zoom = z; _fit = false; Place(); }
    protected override void OnKeyDown(KeyEventArgs e) { const double s = 60; if (e.Key is Key.OemPlus or Key.Add) Zoom(1.2); else if (e.Key is Key.OemMinus or Key.Subtract) Zoom(1 / 1.2); else if (e.Key == Key.D0) Fit(); else if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down) { _fit = false; _pan += e.Key switch { Key.Left => new Vector(s, 0), Key.Right => new(-s, 0), Key.Up => new(0, s), _ => new(0, -s) }; Place(); } else { base.OnKeyDown(e); return; } e.Handled = true; }
}
