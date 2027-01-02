using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Pebbles.Services;

namespace Pebbles.Controls;

/// <summary>One function in the middle, who calls it on the left and what it calls on the right. A click on a box puts that one in the middle.</summary>
public sealed class CodeFlowView : FrameworkElement
{
    private sealed record Box(int Id, Rect R, bool In, bool Sure);
    private CodeGraph? _g; private int _id = -1, _hot = -1; private double _y, _max; private readonly List<Box> _boxes = new(); private Point _from; private double _was; private bool _down, _moved;
    public event Action<int>? Picked;
    private static Brush B(string c) { var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(c)); b.Freeze(); return b; }
    private static Pen P(Brush b, double w, bool dash = false) { var p = new Pen(b, w); if (dash) p.DashStyle = new DashStyle(new double[] { 3, 3 }, 0); p.Freeze(); return p; }
    private static readonly Brush Back = B("#F9FAFB"), InB = B(CodeMapView.InColor), OutB = B(CodeMapView.OutColor), InBg = B("#EFF5FD"), OutBg = B("#FDF4EA"), Me = B("#0C5E53"), White = B("#FFFFFF"), Pale = B("#B8DCD6"), Soft = B("#5F6775");
    private static readonly Pen InP = P(InB, 1.4), OutP = P(OutB, 1.4), InD = P(InB, 1.3, true), OutD = P(OutB, 1.3, true), InThin = P(B("#B9D0F0"), 1), OutThin = P(B("#EBCBA4"), 1), InFat = P(InB, 2.2), OutFat = P(OutB, 2.2);
    private static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI, Nirmala UI"); private static readonly Typeface Face = new(Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), Bold = new(Font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
    private const double H = 46, Gap = 10, Top = 48;

    public CodeFlowView() { ClipToBounds = true; Focusable = true; Cursor = Cursors.Hand; }
    public void Show(CodeGraph? g, int id) { _g = g; _id = id; _hot = -1; _y = 0; InvalidateVisual(); }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Back, null, new Rect(RenderSize)); _boxes.Clear(); double w = ActualWidth, h = ActualHeight; if (_g == null || _id < 0 || w < 100) return; double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        FormattedText T(string s, double size, Brush b, bool bold, double max) => new(s, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, bold ? Bold : Face, size, b, dpi) { MaxTextWidth = Math.Max(10, max), MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        double space = Math.Clamp(w * 0.09, 26, 110), bw = Math.Min(270, (w - 28 - space * 2) / 3), mid = w / 2; var ins = _g.In[_id].OrderByDescending(x => _g.In[x.From].Count).ToList(); var outs = _g.Out[_id].OrderByDescending(x => _g.In[x.To].Count).ToList();
        double view = h - Top - 50, tall = Math.Max(ins.Count, outs.Count) * (H + Gap) - Gap; _max = Math.Max(0, tall - view); _y = Math.Clamp(_y, 0, _max); double cy = Top + view / 2; var me = new Rect(mid - bw / 2, cy - 34, bw, 68);
        void Side(List<(int, bool)> l, bool isIn)
        {
            double x = isIn ? mid - bw / 2 - space - bw : mid + bw / 2 + space, full = l.Count * (H + Gap) - Gap, y = full <= view ? cy - full / 2 : Top - Math.Min(_y, full - view); foreach (var (id, sure) in l) { _boxes.Add(new(id, new Rect(x, y, bw, H), isIn, sure)); y += H + Gap; }
        }
        Side(ins, true); Side(outs, false); dc.PushClip(new RectangleGeometry(new Rect(0, Top - 4, w, Math.Max(1, view + 8))));
        foreach (var b in _boxes.Where(b => b.R.Bottom > Top - 200 && b.R.Top < h + 200).OrderBy(b => b.Id == _hot)) { var a = b.In ? new Point(b.R.Right, b.R.Top + H / 2) : new(me.Right, cy); var z = b.In ? new Point(me.Left - 7, cy) : new(b.R.Left - 7, b.R.Top + H / 2); double c = (z.X - a.X) / 2; var g = new StreamGeometry(); using (var s = g.Open()) { s.BeginFigure(a, false, false); s.BezierTo(new(a.X + c, a.Y), new(z.X - c, z.Y), z, true, true); } g.Freeze(); dc.DrawGeometry(null, b.Id == _hot ? b.In ? InFat : OutFat : b.Sure ? b.In ? InP : OutP : b.In ? InD : OutD, g); if (!b.In) Tip(new(b.R.Left, z.Y), OutB); }
        if (ins.Count > 0) Tip(new(me.Left, cy), InB);
        foreach (var b in _boxes.Where(b => b.R.Bottom > Top - 4 && b.R.Top < Top + view + 4)) { var f = _g.Fns[b.Id]; dc.DrawRoundedRectangle(b.In ? InBg : OutBg, b.Id == _hot ? b.In ? InFat : OutFat : b.In ? InThin : OutThin, b.R, 9, 9); int more = b.In ? _g.In[b.Id].Count : _g.Out[b.Id].Count; var n = T(more > 0 ? "+" + more : "", 11.5, Soft, false, 40); dc.DrawText(T(f.Name, 13, b.In ? InB : OutB, true, bw - 26 - n.Width), new(b.R.X + 10, b.R.Y + 5)); dc.DrawText(n, new(b.R.Right - n.Width - 9, b.R.Y + 6)); dc.DrawText(T((f.Owner == "" ? "" : f.Owner + ", ") + System.IO.Path.GetFileName(f.File), 11.5, Soft, false, bw - 20), new(b.R.X + 10, b.R.Y + 24)); }
        dc.Pop(); var m = _g.Fns[_id]; dc.DrawRoundedRectangle(Me, null, me, 12, 12); dc.DrawText(T(m.Name, 15, White, true, bw - 24), new(me.X + 12, me.Y + 12)); dc.DrawText(T((m.Owner == "" ? "" : m.Owner + ", ") + System.IO.Path.GetFileName(m.File), 12, Pale, false, bw - 24), new(me.X + 12, me.Y + 36));
        dc.DrawText(T(ins.Count == 0 ? "Nothing calls it" : $"{ins.Count} call it", 13, InB, true, bw), new(mid - bw / 2 - space - bw + 2, 16)); dc.DrawText(T(outs.Count == 0 ? "It calls nothing here" : $"It calls {outs.Count}", 13, OutB, true, bw), new(mid + bw / 2 + space + 2, 16));
        void Tip(Point p, Brush b) { var g = new StreamGeometry(); using (var s = g.Open()) { s.BeginFigure(p, true, true); s.LineTo(new(p.X - 8, p.Y - 4.5), true, false); s.LineTo(new(p.X - 8, p.Y + 4.5), true, false); } g.Freeze(); dc.DrawGeometry(b, null, g); }
    }

    private int Under(Point p) => p.Y < Top - 4 || p.Y > ActualHeight - 46 ? -1 : _boxes.FirstOrDefault(b => b.R.Contains(p))?.Id ?? -1;
    protected override void OnMouseWheel(MouseWheelEventArgs e) { _y = Math.Clamp(_y - e.Delta * 0.6, 0, _max); InvalidateVisual(); e.Handled = true; }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) { Focus(); _down = true; _moved = false; _from = e.GetPosition(this); _was = _y; CaptureMouse(); }
    protected override void OnMouseMove(MouseEventArgs e) { var p = e.GetPosition(this); if (_down) { if (!_moved && Math.Abs(p.Y - _from.Y) < 4) return; _moved = true; _y = Math.Clamp(_was - (p.Y - _from.Y), 0, _max); InvalidateVisual(); return; } var u = Under(p); if (u == _hot) return; _hot = u; ToolTip = u < 0 || _g == null ? null : $"{_g.Fns[u].Full}\n{_g.Fns[u].File}:{_g.Fns[u].Line}"; InvalidateVisual(); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (!_down) return; _down = false; ReleaseMouseCapture(); if (!_moved && Under(e.GetPosition(this)) is >= 0 and var u) Picked?.Invoke(u); }
    protected override void OnMouseLeave(MouseEventArgs e) { if (_hot < 0) return; _hot = -1; InvalidateVisual(); }
    protected override void OnKeyDown(KeyEventArgs e) { if (e.Key is Key.Up or Key.Down) { _y = Math.Clamp(_y + (e.Key == Key.Down ? 56 : -56), 0, _max); InvalidateVisual(); e.Handled = true; } else base.OnKeyDown(e); }
}
