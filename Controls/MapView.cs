using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Pebbles.Models;

namespace Pebbles.Controls;

public record MapHover(bool IsProject, string Badge, string Title, string Stats, string Detail, Point Pos);
public enum MapMode { Orbit, Branch, Galaxy }
public enum MapTheme { Aurora, Midnight, Solaris, Paper }

/// <summary>Interactive lightweight 3D/Branching Map with 3 layout modes (Solar Orbit, Mind Branch, 3D Galaxy) and 4 themes.</summary>
public class MapView : FrameworkElement
{
    private class Dot
    {
        public double X, Y, Z, R, Sx, Sy, Sz, OrbitR;
        public int Hub = -1;
        public string? Label;
        public Chat? Chat;
        public KgFact? Fact;
        public bool IsSuperseded;
        public bool Dimmed;
        public Brush Fill = Brushes.White;
        public string Badge = "";
        public string Stats = "";
        public string Detail = "";
    }

    private sealed record Palette(
        Brush Back,
        Brush Halo,
        Brush HotHalo,
        Brush PillBg,
        Pen PillBorder,
        Pen HotRing,
        Pen Thread,
        Pen Trunk,
        Pen HotEdge,
        Pen OrbitRing,
        Brush Ink,
        Brush HubFill,
        Color StarColor
    );

    private readonly List<Dot> _dots = new();
    private readonly List<Chat> _rawChats = new();
    private readonly List<KgFact> _rawFacts = new();
    private readonly List<(double X, double Y, double R, byte A)> _stars = new();
    private double _yaw = .35, _pitch = .22, _zoom = 1, _spin;
    private Point _from;
    private bool _drag, _moved, _on, _showKg = true;
    private string _filter = "";
    private DateTime? _cutoff;
    private Dot? _hot;
    private MapMode _mode = MapMode.Orbit;
    private MapTheme _theme = MapTheme.Aurora;

    public event Action<Chat>? Open;
    public event Action<string>? OpenProject;
    public event Action<string>? Hint;
    public event Action<MapHover?>? HoverChanged;

    private static T F<T>(T f) where T : Freezable { f.Freeze(); return f; }
    private static Brush B(byte r, byte g, byte b, byte a = 255) => F(new SolidColorBrush(Color.FromArgb(a, r, g, b)));
    private static Pen P(byte r, byte g, byte b, byte a, double w, bool dash = false)
    {
        var p = new Pen(B(r, g, b, a), w);
        if (dash) p.DashStyle = new DashStyle(new[] { 4.0, 5.0 }, 0);
        return F(p);
    }

    private static readonly Typeface Face = new(new FontFamily("Segoe UI Variable Text, Segoe UI, Nirmala UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private static readonly Dictionary<string, Brush> Colors = new()
    {
        ["Claude"] = B(255, 168, 102),
        ["Codex"] = B(118, 178, 255),
        ["Antigravity"] = B(74, 222, 172),
        ["Gemini"] = B(186, 148, 255),
        ["ChatGPT"] = B(96, 228, 175),
        ["GitHub"] = B(160, 178, 200),
        ["Pebbles"] = B(94, 234, 212),
        ["Notes"] = B(250, 214, 110)
    };

    private static readonly Dictionary<MapTheme, Palette> Palettes = new()
    {
        [MapTheme.Aurora] = new(
            F(new RadialGradientBrush(Color.FromRgb(14, 54, 50), Color.FromRgb(5, 17, 19)) { RadiusX = .85, RadiusY = .85 }),
            F(new RadialGradientBrush(Color.FromArgb(100, 110, 235, 198), Color.FromArgb(0, 110, 235, 198))),
            F(new RadialGradientBrush(Color.FromArgb(175, 140, 248, 218), Color.FromArgb(0, 140, 248, 218))),
            B(7, 26, 26, 215), P(130, 220, 196, 95, 1), P(220, 255, 244, 255, 1.8),
            P(140, 214, 194, 50, .9), P(120, 214, 190, 105, 1.4), P(130, 245, 210, 215, 1.9),
            P(120, 215, 192, 42, 1, true), B(236, 248, 244), B(130, 238, 206), Color.FromRgb(190, 240, 226)
        ),
        [MapTheme.Midnight] = new(
            F(new RadialGradientBrush(Color.FromRgb(20, 24, 58), Color.FromRgb(7, 8, 22)) { RadiusX = .85, RadiusY = .85 }),
            F(new RadialGradientBrush(Color.FromArgb(110, 105, 175, 255), Color.FromArgb(0, 105, 175, 255))),
            F(new RadialGradientBrush(Color.FromArgb(185, 165, 130, 255), Color.FromArgb(0, 165, 130, 255))),
            B(12, 14, 38, 220), P(135, 175, 255, 105, 1), P(210, 230, 255, 255, 1.8),
            P(145, 165, 255, 55, .9), P(130, 175, 255, 115, 1.4), P(170, 140, 255, 225, 1.9),
            P(125, 165, 255, 45, 1, true), B(236, 242, 255), B(120, 195, 255), Color.FromRgb(180, 205, 255)
        ),
        [MapTheme.Solaris] = new(
            F(new RadialGradientBrush(Color.FromRgb(48, 28, 22), Color.FromRgb(16, 10, 10)) { RadiusX = .85, RadiusY = .85 }),
            F(new RadialGradientBrush(Color.FromArgb(110, 255, 185, 95), Color.FromArgb(0, 255, 185, 95))),
            F(new RadialGradientBrush(Color.FromArgb(180, 255, 210, 130), Color.FromArgb(0, 255, 210, 130))),
            B(30, 17, 14, 220), P(245, 185, 110, 105, 1), P(255, 235, 195, 255, 1.8),
            P(245, 180, 110, 52, .9), P(245, 180, 110, 115, 1.4), P(255, 205, 125, 225, 1.9),
            P(245, 180, 110, 44, 1, true), B(255, 244, 230), B(255, 190, 105), Color.FromRgb(255, 220, 175)
        ),
        [MapTheme.Paper] = new(
            F(new RadialGradientBrush(Color.FromRgb(248, 251, 249), Color.FromRgb(229, 239, 235)) { RadiusX = .85, RadiusY = .85 }),
            F(new RadialGradientBrush(Color.FromArgb(85, 20, 122, 112), Color.FromArgb(0, 20, 122, 112))),
            F(new RadialGradientBrush(Color.FromArgb(145, 15, 95, 86), Color.FromArgb(0, 15, 95, 86))),
            B(255, 255, 255, 238), P(20, 122, 112, 95, 1), P(15, 82, 76, 255, 2.0),
            P(20, 105, 96, 65, 1.0), P(15, 95, 86, 125, 1.6), P(13, 148, 136, 235, 2.1),
            P(20, 110, 100, 45, 1, true), B(16, 42, 39), B(20, 135, 122), Color.FromRgb(120, 155, 145)
        )
    };

    public MapView()
    {
        ClipToBounds = true;
        Focusable = true;
        var rng = new Random(42);
        for (int i = 0; i < 65; i++) _stars.Add((rng.NextDouble(), rng.NextDouble(), 0.7 + rng.NextDouble() * 1.4, (byte)(25 + rng.Next(45))));
        IsVisibleChanged += (_, _) => { if (IsVisible && _mode != MapMode.Branch) Spin(.008); else Stop(); };
    }

    public void SetMode(MapMode mode) { _mode = mode; RebuildLayout(); if (_mode == MapMode.Branch) { Stop(); _yaw = 0; _pitch = 0; _zoom = 1; } else ResetView(); }
    public void SetTheme(MapTheme theme) { _theme = theme; InvalidateVisual(); }
    public void SetFilter(string filter) { _filter = (filter ?? "").Trim(); RebuildLayout(); }
    public void SetShowKg(bool show) { _showKg = show; RebuildLayout(); }
    public void SetCutoff(DateTime? cutoff) { _cutoff = cutoff; RebuildLayout(); }
    public (DateTime Min, DateTime Max) DateBounds()
    {
        if (_rawChats.Count == 0) return (DateTime.Today.AddMonths(-6), DateTime.Today);
        var valid = _rawChats.Select(c => c.Updated).Where(d => d.Year > 2000).ToList();
        return valid.Count == 0 ? (DateTime.Today.AddMonths(-6), DateTime.Today) : (valid.Min().Date, valid.Max().Date.AddDays(1));
    }
    public void ResetView() { _yaw = _mode == MapMode.Orbit ? .25 : .35; _pitch = _mode == MapMode.Orbit ? .42 : .18; _zoom = 1; if (_mode != MapMode.Branch) Spin(.008); InvalidateVisual(); }

    public void Load(List<Chat> chats, List<KgFact>? facts = null)
    {
        _rawChats.Clear();
        _rawChats.AddRange(chats);
        _rawFacts.Clear();
        if (facts != null) _rawFacts.AddRange(facts);
        RebuildLayout();
    }

    private void RebuildLayout()
    {
        _dots.Clear();
        _hot = null;
        var pal = Palettes[_theme];
        var filteredChats = _cutoff is { } cut ? _rawChats.Where(c => c.Updated <= cut).ToList() : _rawChats;
        var totalChats = filteredChats.Count;
        var totalMsgs = filteredChats.Sum(c => c.Count);
        var groups = filteredChats.Where(c => !Services.Topics.Is(c.Project))
            .GroupBy(c => c.Project)
            .OrderByDescending(g => g.Count())
            .Take(14)
            .ToList();
        string fl = _filter.ToLowerInvariant();

        var root = new Dot
        {
            X = _mode == MapMode.Branch ? -320 : 0,
            R = 16,
            Label = "You",
            Fill = pal.HubFill,
            Badge = "WORKSPACE",
            Stats = $"{groups.Count} projects · {totalChats:N0} chats · {totalMsgs:N0} msgs",
            Detail = "Switch Mode (Orbit / Branch / Galaxy) or Theme above.\nDrag to rotate · Scroll to zoom · Hover any node for full details."
        };
        _dots.Add(root);

        const double gold = 2.399963;
        var hubs = new List<Dot>();
        for (int g = 0; g < groups.Count; g++)
        {
            var gList = groups[g].OrderByDescending(c => c.Updated).ToList();
            var msgs = gList.Sum(c => c.Count);
            var sources = string.Join(" · ", gList.GroupBy(c => c.Source).OrderByDescending(s => s.Count()).Take(4).Select(s => $"{s.Key} ({s.Count()})"));
            var recent = string.Join("\n", gList.Take(3).Select(c => $"• {c.Title}"));
            var latest = gList.FirstOrDefault();
            var first = gList.LastOrDefault();

            double hx = 0, hy = 0, hz = 0, orbitR = 0;
            if (_mode == MapMode.Orbit)
            {
                int ring = g / 5;
                orbitR = 145 + ring * 95;
                double ang = (g % 5) * (Math.PI * 2 / Math.Min(5, groups.Count - ring * 5)) + ring * 0.65;
                hx = Math.Cos(ang) * orbitR;
                hz = Math.Sin(ang) * orbitR;
                hy = (ring - 1) * 26;
            }
            else if (_mode == MapMode.Branch)
            {
                int col = g % 2;
                int row = g / 2;
                int rows = (groups.Count + 1) / 2;
                hx = col == 0 ? -40 : 205;
                hy = (row - (rows - 1) / 2.0) * 92;
                hz = 0;
            }
            else
            {
                double y = 1 - 2 * (g + .5) / Math.Max(1, groups.Count), r = Math.Sqrt(1 - y * y), a = gold * g;
                hx = Math.Cos(a) * r * 285;
                hy = y * 215;
                hz = Math.Sin(a) * r * 285;
            }

            hubs.Add(new Dot
            {
                X = hx, Y = hy, Z = hz, OrbitR = orbitR,
                R = 9 + Math.Min(9, Math.Sqrt(gList.Count) * .85),
                Label = groups[g].Key,
                Hub = 0,
                Fill = pal.HubFill,
                Badge = "PROJECT",
                Stats = $"{gList.Count} chats · {msgs:N0} msgs · {first?.When ?? "—"} → {latest?.When ?? "—"}",
                Detail = $"AI apps: {sources}\nRecent chats:\n{recent}\nClick node to open project"
            });
        }

        if (_mode == MapMode.Galaxy)
        {
            for (int pass = 0; pass < 12; pass++)
                for (int i = 0; i < hubs.Count; i++)
                    for (int j = i + 1; j < hubs.Count; j++)
                    {
                        double dx = hubs[j].X - hubs[i].X, dy = hubs[j].Y - hubs[i].Y, dz = hubs[j].Z - hubs[i].Z;
                        double d2 = dx * dx + dy * dy + dz * dz;
                        if (d2 < 140 * 140 && d2 > 1)
                        {
                            double dist = Math.Sqrt(d2), push = (140 - dist) * 0.25 / dist;
                            hubs[i].X -= dx * push; hubs[i].Y -= dy * push; hubs[i].Z -= dz * push;
                            hubs[j].X += dx * push; hubs[j].Y += dy * push; hubs[j].Z += dz * push;
                        }
                    }
        }

        for (int g = 0; g < groups.Count; g++)
        {
            int hub = _dots.Count;
            var h = hubs[g];
            _dots.Add(h);
            var items = groups[g].OrderByDescending(c => c.Updated).Take(_mode == MapMode.Branch ? 14 : 30).ToList();
            for (int i = 0; i < items.Count; i++)
            {
                var ch = items[i];
                double cx = 0, cy = 0, cz = 0;
                if (_mode == MapMode.Branch)
                {
                    double fan = (i - (items.Count - 1) / 2.0) * 14;
                    cx = h.X + 78 + (i % 3) * 18;
                    cy = h.Y + fan * 0.48;
                    cz = 0;
                }
                else
                {
                    double sy = 1 - 2 * (i + .5) / Math.Max(1, items.Count), sr = Math.Sqrt(1 - sy * sy), sa = gold * i + g, d = 42 + i % 4 * 13;
                    cx = h.X + Math.Cos(sa) * sr * d;
                    cy = h.Y + sy * d;
                    cz = h.Z + Math.Sin(sa) * sr * d;
                }

                bool chMatch = fl == "" || ch.Title.Contains(fl, StringComparison.OrdinalIgnoreCase) || ch.Project.Contains(fl, StringComparison.OrdinalIgnoreCase) || ch.Source.Contains(fl, StringComparison.OrdinalIgnoreCase);
                _dots.Add(new Dot
                {
                    X = cx, Y = cy, Z = cz,
                    R = 3.8,
                    Hub = hub,
                    Chat = ch,
                    Dimmed = fl != "" && !chMatch,
                    Fill = Colors.GetValueOrDefault(ch.Source, pal.Ink),
                    Badge = ch.Source.ToUpperInvariant(),
                    Stats = $"{ch.Project} · {ch.When} · {ch.Count} msgs",
                    Detail = string.IsNullOrWhiteSpace(ch.Snippet) ? "Click dot to open this chat" : ch.Snippet
                });
            }

            if (_showKg)
            {
                var pFacts = _rawFacts.Where(f => f.Project.Equals(groups[g].Key, StringComparison.OrdinalIgnoreCase)
                    && (_cutoff == null || DateTime.TryParse(f.ValidFrom, out var fdt) && fdt <= _cutoff.Value))
                    .Take(10).ToList();
                for (int fi = 0; fi < pFacts.Count; fi++)
                {
                    var kf = pFacts[fi];
                    bool sup = !string.IsNullOrEmpty(kf.ValidTo) || !string.IsNullOrEmpty(kf.InvalidatedAt);
                    double ang = gold * (items.Count + fi + 3);
                    double rad = _mode == MapMode.Branch ? 120 : 62 + (fi % 2) * 14;
                    double fx = h.X + (_mode == MapMode.Branch ? 145 : Math.Cos(ang) * rad);
                    double fy = h.Y + (_mode == MapMode.Branch ? (fi - pFacts.Count / 2.0) * 13 : Math.Sin(ang) * rad * 0.65);
                    double fz = _mode == MapMode.Branch ? 0 : h.Z + Math.Sin(ang + 1.2) * rad;
                    bool fMatch = fl == "" || kf.FactText.Contains(fl, StringComparison.OrdinalIgnoreCase) || kf.Subject.Contains(fl, StringComparison.OrdinalIgnoreCase) || kf.Project.Contains(fl, StringComparison.OrdinalIgnoreCase);
                    _dots.Add(new Dot
                    {
                        X = fx, Y = fy, Z = fz,
                        R = 4.6,
                        Hub = hub,
                        Fact = kf,
                        IsSuperseded = sup,
                        Dimmed = fl != "" && !fMatch,
                        Fill = sup ? B(245, 158, 11) : B(45, 212, 191),
                        Badge = sup ? "SUPERSEDED FACT" : "ACTIVE FACT",
                        Stats = $"{kf.Project} · since {kf.ValidFrom}" + (sup ? $" → {kf.ValidTo ?? kf.InvalidatedAt}" : " · live"),
                        Detail = kf.FactText
                    });
                }
            }
        }

        HoverChanged?.Invoke(new MapHover(true, "WORKSPACE OVERVIEW", $"{groups.Count} Projects Mapped", $"{totalChats:N0} chats · {totalMsgs:N0} messages", "Try Orbit, Branch, or Galaxy modes and 4 themes above.\nHover any project or chat dot for full details.", default));
        InvalidateVisual();
    }

    private void Spin(double v) { if (!SystemParameters.ClientAreaAnimation) return; _spin = v; if (!_on) { _on = true; CompositionTarget.Rendering += Tick; } }
    private void Stop() { _spin = 0; if (_on) { _on = false; CompositionTarget.Rendering -= Tick; } }
    private void Tick(object? s, EventArgs e) { if (_drag) return; _yaw += _spin; _spin *= .975; if (Math.Abs(_spin) < .0002) Stop(); InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        var pal = Palettes[_theme];
        dc.DrawRectangle(pal.Back, null, new Rect(RenderSize));
        if (ActualWidth < 50) return;

        foreach (var st in _stars)
            dc.DrawEllipse(F(new SolidColorBrush(Color.FromArgb(st.A, pal.StarColor.R, pal.StarColor.G, pal.StarColor.B))), null, new Point(st.X * ActualWidth, st.Y * ActualHeight), st.R, st.R);

        double cx = ActualWidth / 2, cy = ActualHeight / 2 + 12, f = Math.Min(ActualWidth, ActualHeight * 1.25) * .95 * _zoom;
        double c = Math.Cos(_yaw), s = Math.Sin(_yaw), pc = Math.Cos(_pitch), ps = Math.Sin(_pitch);

        if (_mode == MapMode.Orbit)
        {
            foreach (double r in new[] { 145.0, 240.0, 335.0 })
            {
                double scale = f / 780.0;
                double rx = r * scale;
                double ry = Math.Max(14, Math.Abs(Math.Sin(_pitch)) * r * scale);
                dc.DrawEllipse(null, pal.OrbitRing, new Point(cx, cy), rx, ry);
            }
        }

        foreach (var d in _dots)
        {
            if (_mode == MapMode.Branch)
            {
                double scale = Math.Min(ActualWidth / 920.0, ActualHeight / 680.0) * _zoom;
                d.Sz = Math.Clamp(scale, 0.7, 2.2);
                d.Sx = cx + d.X * d.Sz;
                d.Sy = cy + d.Y * d.Sz;
            }
            else
            {
                double x = d.X * c - d.Z * s, z = d.X * s + d.Z * c, y = d.Y * pc - z * ps;
                d.Sz = f / Math.Max(150, 780 + d.Y * ps + z * pc);
                d.Sx = cx + x * d.Sz;
                d.Sy = cy + y * d.Sz;
            }
        }

        int hotIdx = _hot != null ? _dots.IndexOf(_hot) : -1;
        foreach (var d in _dots)
        {
            if (d.Hub < 0) continue;
            var p1 = new Point(_dots[d.Hub].Sx, _dots[d.Hub].Sy);
            var p2 = new Point(d.Sx, d.Sy);
            bool isHotEdge = _hot != null && (d == _hot || d.Hub == hotIdx || _hot.Hub == d.Hub && _hot.Chat == null);
            var pen = isHotEdge ? pal.HotEdge : (d.Hub == 0 ? pal.Trunk : pal.Thread);
            var geo = new StreamGeometry();
            using (var ctx = geo.Open())
            {
                ctx.BeginFigure(p1, false, false);
                if (_mode == MapMode.Branch)
                {
                    double mx = (p1.X + p2.X) / 2;
                    ctx.BezierTo(new Point(mx, p1.Y), new Point(mx, p2.Y), p2, true, false);
                }
                else
                {
                    var mid = new Point((p1.X + p2.X) / 2 + (p2.Y - p1.Y) * 0.08, (p1.Y + p2.Y) / 2 - (p2.X - p1.X) * 0.08);
                    ctx.QuadraticBezierTo(mid, p2, true, false);
                }
            }
            geo.Freeze();
            dc.DrawGeometry(null, pen, geo);
        }

        foreach (var d in _dots.OrderBy(d => d.Sz))
        {
            double r = d.R * d.Sz * (d == _hot ? 1.55 : 1);
            if (d.Dimmed) dc.PushOpacity(0.18);
            if (d.Label != null || d == _hot)
            {
                double hr = r * (d == _hot ? 2.8 : 2.2);
                dc.DrawEllipse(d == _hot ? pal.HotHalo : pal.Halo, null, new Point(d.Sx, d.Sy), hr, hr);
            }
            var fill = d.Label != null ? pal.HubFill : d.Fill;
            if (d.Fact != null)
            {
                var diamond = new StreamGeometry();
                using (var ctx = diamond.Open())
                {
                    ctx.BeginFigure(new Point(d.Sx, d.Sy - r * 1.25), true, true);
                    ctx.LineTo(new Point(d.Sx + r * 1.25, d.Sy), true, false);
                    ctx.LineTo(new Point(d.Sx, d.Sy + r * 1.25), true, false);
                    ctx.LineTo(new Point(d.Sx - r * 1.25, d.Sy), true, false);
                }
                diamond.Freeze();
                dc.DrawGeometry(d.IsSuperseded ? null : fill, d == _hot ? pal.HotRing : new Pen(fill, d.IsSuperseded ? 1.6 : 1.0), diamond);
            }
            else
            {
                dc.DrawEllipse(fill, d == _hot ? pal.HotRing : null, new Point(d.Sx, d.Sy), r, r);
            }
            if (d.Dimmed) dc.Pop();
        }

        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var placed = new List<Rect>();
        foreach (var d in _dots.Where(d => d.Label != null).OrderByDescending(d => d == _hot).ThenByDescending(d => d.Sz))
        {
            var t = new FormattedText(d.Label!, System.Globalization.CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, Face, d.Hub < 0 ? 13 : 12, pal.Ink, dpi);
            double padX = 8, padY = 3;
            double x = d.Sx - t.Width / 2 - padX;
            double y = d.Sy + d.R * d.Sz + 5;
            var box = new Rect(x, y, t.Width + padX * 2, t.Height + padY * 2);
            foreach (var prev in placed)
                if (box.IntersectsWith(prev)) box.Y = prev.Bottom + 4;
            placed.Add(box);

            dc.PushOpacity(d == _hot ? 1.0 : Math.Clamp(d.Sz * 1.15, .6, .98));
            dc.DrawRoundedRectangle(pal.PillBg, d == _hot ? pal.HotRing : pal.PillBorder, box, 9, 9);
            dc.DrawText(t, new Point(box.X + padX, box.Y + padY));
            dc.Pop();
        }
    }

    private Dot? At(Point p) => _dots.Where(d => d.Chat != null || d.Fact != null || d.Hub == 0 || d.Label == "You")
        .Select(d => (d, l: Math.Sqrt(Math.Pow(d.Sx - p.X, 2) + Math.Pow(d.Sy - p.Y, 2))))
        .Where(x => x.l < Math.Max(11, x.d.R * x.d.Sz + 5))
        .OrderBy(x => x.l)
        .FirstOrDefault().d;

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Stop(); _drag = true; _moved = false; _from = e.GetPosition(this); CaptureMouse(); }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_drag)
        {
            if ((p - _from).Length > 3) _moved = true;
            if (_moved && _mode != MapMode.Branch)
            {
                _spin = (p.X - _from.X) * -.005;
                _yaw += _spin;
                _pitch = Math.Clamp(_pitch + (p.Y - _from.Y) * .005, -1.3, 1.3);
                _from = p;
                InvalidateVisual();
            }
            return;
        }
        var h = At(p);
        if (h == _hot) return;
        _hot = h;
        Cursor = h != null && (h.Chat != null || h.Hub == 0) ? Cursors.Hand : Cursors.Arrow;
        Hint?.Invoke(h?.Chat != null ? $"{h.Chat.Title} — {h.Chat.Project}, {h.Chat.When}" : "");
        HoverChanged?.Invoke(h == null ? null : new MapHover(h.Chat == null, h.Badge, h.Chat?.Title ?? h.Label ?? "", h.Stats, h.Detail, new Point(h.Sx, h.Sy)));
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e) { if (_hot != null) { _hot = null; HoverChanged?.Invoke(null); InvalidateVisual(); } }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        bool m = _moved;
        var v = _spin;
        _drag = false;
        ReleaseMouseCapture();
        if (m) { if (_mode != MapMode.Branch) Spin(Math.Clamp(v, -.05, .05)); return; }
        var hit = At(e.GetPosition(this));
        if (hit?.Chat is { } c) Open?.Invoke(c);
        else if (hit is { Hub: 0, Label: not null }) OpenProject?.Invoke(hit.Label);
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e) { _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.12 : .89), .5, 3); InvalidateVisual(); }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_mode == MapMode.Branch) return;
        switch (e.Key) { case Key.Left: _yaw += .12; break; case Key.Right: _yaw -= .12; break; case Key.Up: _pitch -= .1; break; case Key.Down: _pitch += .1; break; default: return; }
        e.Handled = true;
        InvalidateVisual();
    }
}
