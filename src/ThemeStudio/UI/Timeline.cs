using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ThemeStudio.Engine;
using ThemeStudio.Media;
using ThemeStudio.Services;
using K = ThemeStudio.Engine.Key;

namespace ThemeStudio.UI;

/// <summary>Scrub bar, one bar per element, keyframes and sounds. Drag a bar to change when it happens, drag an edge to change how long.</summary>
public class Timeline : FrameworkElement
{
    const double Head = 190, Ruler = 26, RowH = 26, KeyH = 18;
    enum Part { Body, Left, Right, Exit, ExitRight, Key, Scrub, Audio, AudioLeft, AudioRight }
    record Row(Layer? L, AudioClip? A, string Prop, double Y, double H);
    record Hit(Rect R, Part P, Layer? L, AudioClip? A, K? Key, string Prop);
    readonly Studio _s; readonly DrawingVisual _head = new(); readonly List<Hit> _hits = new(); List<Row> _rows = new(); double _zoom = 1, _x0, _y0; Hit? _drag; Point _from; double _v0, _v1, _v2; bool _wasPlaying;
    /// <summary>Right-click on a track; the window shows the menu.</summary>
    public event Action<Layer?, AudioClip?>? MenuAsked;
    /// <summary>Shown beside the tracks, so themes with many tracks can be scrolled.</summary>
    public readonly System.Windows.Controls.Primitives.ScrollBar Bar = new() { Orientation = System.Windows.Controls.Orientation.Vertical, SmallChange = RowH, Visibility = Visibility.Collapsed }; bool _reveal, _barBusy; double _total;
    public Timeline(Studio s)
    {
        _s = s; Focusable = true; ClipToBounds = true; AddVisualChild(_head); s.Opened += () => { _zoom = 1; _x0 = _y0 = 0; InvalidateVisual(); }; s.Edited += InvalidateVisual; s.SelectionChanged += () => { _reveal = true; InvalidateVisual(); }; Bar.ValueChanged += (_, e) => { if (_barBusy) return; _y0 = e.NewValue; InvalidateVisual(); };
        CompositionTarget.Rendering += (_, _) => { if (IsVisible) Playhead(); };
    }
    protected override int VisualChildrenCount => 1; protected override Visual GetVisualChild(int i) => _head;
    double Pps => Math.Max(1, (ActualWidth - Head - 14) / Math.Max(.1, _s.Duration) * _zoom);
    double X(double t) => Head + t * Pps - _x0; double Tm(double x) => (x - Head + _x0) / Pps;
    double _lastX = -1;
    void Playhead() { double x = Math.Round(X(_s.Player.Time), 1); if (x == _lastX) return; _lastX = x; using var dc = _head.RenderOpen(); if (x < Head - 1 || _s.Doc == null) return; dc.DrawRectangle(Brushes.White, null, new(x - .75, 6, 1.5, Math.Max(0, ActualHeight - 6))); var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new(x - 6, 4), true, true); c.LineTo(new(x + 6, 4), false, false); c.LineTo(new(x + 6, 12), false, false); c.LineTo(new(x, 19), false, false); c.LineTo(new(x - 6, 12), false, false); } dc.DrawGeometry(Brushes.White, null, g); }

    protected override void OnRender(DrawingContext dc)
    {
        double W = ActualWidth, H = ActualHeight, dur = _s.Duration; dc.DrawRectangle(T.Panel, null, new(0, 0, W, H)); _hits.Clear(); _rows = new(); _lastX = -1; if (_s.Doc == null || W < Head + 40) return;
        double y = Ruler - _y0; void Layout() { y = Ruler - _y0; _rows.Clear();
        foreach (var l in _s.Project.Layers.AsEnumerable().Reverse()) { _rows.Add(new(l, null, "", y, RowH)); y += RowH; if (l.Id == _s.SelLayer) foreach (var k in l.Keys.Where(k => k.Value.Count > 0)) { _rows.Add(new(l, null, k.Key, y, KeyH)); y += KeyH; } }
        foreach (var a in _s.Project.Audio) { _rows.Add(new(null, a, "", y, RowH)); y += RowH; } }
        Layout(); double total = y + _y0, to = Math.Clamp(_y0, 0, Math.Max(0, total - H)); if (_reveal && _drag == null && _rows.FirstOrDefault(r => r.Prop == "" && (r.L != null ? r.L.Id == _s.SelLayer && _s.SelAudio == "" : r.A!.Id == _s.SelAudio)) is { } on) { double top = on.Y + _y0 - Ruler; to = Math.Max(0, Math.Min(top, Math.Max(to, top + RowH - (H - Ruler)))); }
        _reveal = false; if (to != _y0) { _y0 = to; Layout(); } if (_total != total || Bar.Value != _y0 || Bar.ViewportSize != H - Ruler) { _total = total; Dispatcher.BeginInvoke(SetBar); } var line = new Pen(T.Line, 1);
        dc.PushClip(new RectangleGeometry(new(0, Ruler, W, Math.Max(0, H - Ruler))));
        foreach (var r in _rows)
        {
            bool sel = r.L != null ? r.L.Id == _s.SelLayer && _s.SelAudio == "" : r.A!.Id == _s.SelAudio; if (sel) dc.DrawRectangle(T.Sel, null, new(0, r.Y, W, r.H)); dc.DrawLine(line, new(0, r.Y + r.H - .5), new(W, r.Y + r.H - .5));
            dc.PushClip(new RectangleGeometry(new(Head, r.Y, W - Head, r.H)));
            if (r.Prop != "") foreach (var k in r.L!.Keys[r.Prop]) { double x = X(k.T), cy = r.Y + r.H / 2; var d = new StreamGeometry(); using (var c = d.Open()) { c.BeginFigure(new(x - 5, cy), true, true); c.LineTo(new(x, cy - 5), false, false); c.LineTo(new(x + 5, cy), false, false); c.LineTo(new(x, cy + 5), false, false); } dc.DrawGeometry(T.Warn, null, d); _hits.Add(new(new(x - 6, r.Y, 12, r.H), Part.Key, r.L, null, k, r.Prop)); }
            else if (r.L != null) LayerBar(dc, r.L, r, dur); else AudioBar(dc, r.A!, r, dur);
            dc.Pop();
            bool vis = r.L?.Visible ?? !r.A!.Muted; var br = vis ? T.Text : T.Dim;
            if (r.Prop != "") dc.DrawText(T.Fmt(r.Prop, 11, T.Warn, 120), new(48, r.Y + 1));
            else { dc.DrawEllipse(vis ? (r.L != null ? T.KindBrush(r.L.Kind) : T.Sound) : null, new(vis ? Brushes.Transparent : T.Dim, 1.2), new(16, r.Y + r.H / 2), 4.5, 4.5); dc.DrawText(T.Fmt(r.L?.Name ?? r.A!.Name, 12, br, Head - 40), new(30, r.Y + 4)); }
        }
        dc.Pop(); dc.DrawLine(line, new(Head - .5, 0), new(Head - .5, H));
        // ruler
        dc.DrawRectangle(T.Panel2, null, new(0, 0, W, Ruler)); dc.DrawText(T.Fmt("Elements", 11, T.Dim), new(12, 5)); double step = new[] { .1, .25, .5, 1, 2, 5, 10, 15, 30, 60 }.First(s => s * Pps >= 55 || s == 60);
        dc.PushClip(new RectangleGeometry(new(Head, 0, W - Head, H)));
        for (double t = 0; t <= dur + .001; t += step) { double x = X(t); if (x < Head - 40 || x > W) continue; dc.DrawLine(new Pen(T.Hold, 1), new(x, 16), new(x, Ruler)); dc.DrawText(T.Fmt(t.ToString("0.##") + "s", 10.5, T.Dim), new(x + 3, 3)); }
        double ex = X(dur); if (ex < W) dc.DrawRectangle(T.B("#70101216"), null, new(ex, 0, W - ex, H)); dc.Pop();
    }
    void SetBar() { _barBusy = true; double view = Math.Max(1, ActualHeight - Ruler), max = Math.Max(0, _total - ActualHeight); Bar.Maximum = max; Bar.ViewportSize = view; Bar.LargeChange = view; Bar.Value = _y0; Bar.Visibility = max > 0 ? Visibility.Visible : Visibility.Collapsed; _barBusy = false; }
    void LayerBar(DrawingContext dc, Layer l, Row r, double dur)
    {
        double y = r.Y + 4, h = r.H - 8; bool bg = l.Kind == LayerKind.Background; double end = l.Exit != "none" ? Math.Min(dur, l.ExitAt + l.ExitTime) : dur, a = X(bg ? 0 : l.Delay), e = X(end); var c = T.KindBrush(l.Kind); dc.PushOpacity(l.Visible ? 1 : .4);
        dc.DrawRoundedRectangle(T.Hold, null, new(a, y, Math.Max(2, e - a), h), 3, 3); double w = Math.Max(8, l.Time * Pps);
        if (l.FadeOut > 0) Wedge(dc, X(end - l.FadeOut), e, y, h, false);
        if (!bg)
        {
            var b = new Rect(a, y, w, h); if (l.Time > 0 && l.Kind != LayerKind.Particles) { dc.DrawRoundedRectangle(c, null, b, 3, 3); if (l.FadeIn > 0) Wedge(dc, a, X(l.Delay + l.FadeIn), y, h, true); }
            string s = l.Kind == LayerKind.Particles ? "" : l.Enter + (l.Rest != "none" ? "  →  " + l.Rest : ""); dc.PushClip(new RectangleGeometry(new(a, y, Math.Max(0, e - a), h))); bool inside = l.Kind != LayerKind.Particles && T.Fmt(l.Enter, 11, T.Text).Width < w - 10;
            if (inside) { dc.DrawText(T.Fmt(l.Enter, 11, T.B("#14161B"), w - 8), new(a + 6, y + 1)); if (l.Rest != "none") dc.DrawText(T.Fmt(l.Rest, 11, T.Dim), new(a + w + 6, y + 1)); } else dc.DrawText(T.Fmt(s, 11, T.Dim), new(a + w + 5, y + 1)); dc.Pop();
            _hits.Add(new(new(a, r.Y, Math.Max(2, e - a), r.H), Part.Body, l, null, null, "")); if (l.Time > 0 && l.Kind != LayerKind.Particles) { _hits.Add(new(new(a - 4, r.Y, 8, r.H), Part.Left, l, null, null, "")); _hits.Add(new(new(a + w - 5, r.Y, 9, r.H), Part.Right, l, null, null, "")); }
        }
        if (l.Exit != "none") { double x = X(l.ExitAt), xw = Math.Max(8, l.ExitTime * Pps); dc.DrawRoundedRectangle(T.Bad, null, new(x, y, xw, h), 3, 3); dc.DrawText(T.Fmt(l.Exit, 11, T.B("#14161B"), Math.Max(10, xw - 6)), new(x + 5, y + 1)); _hits.Add(new(new(x, r.Y, xw, r.H), Part.Exit, l, null, null, "")); _hits.Add(new(new(x + xw - 5, r.Y, 9, r.H), Part.ExitRight, l, null, null, "")); }
        dc.Pop();
    }
    static void Wedge(DrawingContext dc, double a, double b, double y, double h, bool up) { var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new(a, y), true, true); c.LineTo(new(b, y), false, false); c.LineTo(up ? new(a, y + h) : new(b, y + h), false, false); } dc.DrawGeometry(T.B("#80101216"), null, g); }
    static double Len(AudioClip a, double dur) => a.Length > 0 ? a.Length : a.Loop ? Math.Max(.1, dur - a.Start) : Math.Max(.1, FFmpeg.Probe(a.Path).Duration - a.TrimIn);
    void AudioBar(DrawingContext dc, AudioClip a, Row r, double dur)
    {
        double y = r.Y + 3, h = r.H - 6, x = X(a.Start), w = Math.Max(6, Len(a, dur) * Pps); dc.PushOpacity(a.Muted ? .4 : 1); dc.DrawRoundedRectangle(T.B("#24483A"), new(T.Sound, 1), new(x, y, w, h), 3, 3);
        if (AudioCache.Peek(a.Path) is { Length: > 0 } pcm)
        {
            var g = new StreamGeometry(); using (var c = g.Open()) for (double px = Math.Max(0, Head - x); px < Math.Min(w, ActualWidth - x); px += 2)
                { long i = (long)((a.TrimIn + px / Pps) * AudioCache.Rate) * 2, n = (long)(2 / Pps * AudioCache.Rate) * 2; if (a.Loop) i %= pcm.Length; int m = 0; for (long j = i; j < i + n && j < pcm.Length; j += Math.Max(2, n / 24 / 2 * 2)) m = Math.Max(m, Math.Abs((int)pcm[j])); double v = Math.Min(1, m / 32768.0 * a.Volume) * (h - 4) / 2; c.BeginFigure(new(x + px, y + h / 2 - v), false, false); c.LineTo(new(x + px, y + h / 2 + v + .5), true, false); }
            dc.DrawGeometry(null, new Pen(T.Sound, 1), g);
        }
        dc.Pop(); _hits.Add(new(new(x, r.Y, w, r.H), Part.Audio, null, a, null, "")); _hits.Add(new(new(x - 4, r.Y, 8, r.H), Part.AudioLeft, null, a, null, "")); _hits.Add(new(new(x + w - 5, r.Y, 9, r.H), Part.AudioRight, null, a, null, ""));
    }

    Hit? At(Point p) => p.X < Head || p.Y < Ruler ? null : _hits.LastOrDefault(h => h.R.Contains(p) && h.P is Part.Key or Part.Left or Part.Right or Part.ExitRight or Part.AudioLeft or Part.AudioRight && h.R.Contains(p)) ?? _hits.LastOrDefault(h => h.R.Contains(p));
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus(); if (_s.Doc == null) return; var p = e.GetPosition(this); _from = p; var row = _rows.FirstOrDefault(r => p.Y >= r.Y && p.Y < r.Y + r.H);
        if (p.Y < Ruler) { if (p.X < Head) return; _wasPlaying = _s.Player.Playing; _s.Player.Pause(); _drag = new(default, Part.Scrub, null, null, null, ""); Scrub(p); CaptureMouse(); return; }
        if (row == null) return;
        if (p.X < Head) { if (p.X < 28 && row.Prop == "") { if (row.L != null) EditL(row.L, l => l.Visible = !l.Visible, ""); else EditA(row.A!, a => a.Muted = !a.Muted, ""); } if (row.L != null) _s.Select(row.L.Id); else _s.Select("", row.A!.Id); return; }
        var h = At(p); if (row.L != null) { if (row.Prop == "") _s.Select(row.L.Id); } else _s.Select("", row.A!.Id);
        if (e.ClickCount == 2 && row.Prop != "" && h?.P != Part.Key) { double t = Snap(Tm(p.X)); EditL(row.L!, l => _s.SetKey(l, row.Prop, t, Animator.Value(l, row.Prop, t)), ""); return; }
        if (h == null) { _s.Player.Seek(Tm(p.X)); return; }
        _drag = h; (_v0, _v1, _v2) = h.P switch { Part.Key => (h.Key!.T, 0, 0), Part.Exit or Part.ExitRight => (h.L!.ExitAt, h.L.ExitTime, 0), Part.Audio or Part.AudioLeft or Part.AudioRight => (h.A!.Start, Len(h.A, _s.Duration), h.A.TrimIn), _ => (h.L!.Delay, h.L.Time, 0) }; CaptureMouse();
    }
    void EditL(Layer l, Action<Layer> f, string m) { string id = l.Id; _s.Edit(p => { if (p.Layers.FirstOrDefault(x => x.Id == id) is { } q) f(q); }, m == "" ? "" : m + id); }
    void EditA(AudioClip a, Action<AudioClip> f, string m) { string id = a.Id; _s.Edit(p => { if (p.Audio.FirstOrDefault(x => x.Id == id) is { } q) f(q); }, m == "" ? "" : m + id); }
    static double Snap(double t) => Math.Max(0, Math.Round(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? t : Math.Round(t / .05) * .05, 3));
    void Scrub(Point p) => _s.Player.Seek(Math.Clamp(Tm(p.X), 0, _s.Duration));
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_drag == null) { var q = At(p); Cursor = p.Y < Ruler ? Cursors.Arrow : q?.P is Part.Left or Part.Right or Part.ExitRight or Part.AudioLeft or Part.AudioRight ? Cursors.SizeWE : q != null ? Cursors.Hand : Cursors.Arrow; ToolTip = q?.Key is { } k ? $"{q.Prop} {k.V:0.##} at {k.T:0.##}s ({k.Ease})" : null; return; }
        if (_drag.P == Part.Scrub) { Scrub(p); return; } if (Math.Abs(p.X - _from.X) < 3 && !_moved) return; _moved = true; double d = (p.X - _from.X) / Pps, dur = _s.Duration;
        switch (_drag.P)
        {
            case Part.Body: EditL(_drag.L!, l => l.Delay = Math.Min(dur, Snap(_v0 + d)), "tb"); break;
            case Part.Left: EditL(_drag.L!, l => { double n = Math.Min(Snap(_v0 + d), _v0 + _v1 - .05); l.Delay = n; l.Time = Math.Round(_v0 + _v1 - n, 3); }, "tl"); break;
            case Part.Right: EditL(_drag.L!, l => l.Time = Math.Max(.05, Snap(_v1 + d)), "tr"); break;
            case Part.Exit: EditL(_drag.L!, l => l.ExitAt = Math.Min(dur, Snap(_v0 + d)), "te"); break;
            case Part.ExitRight: EditL(_drag.L!, l => l.ExitTime = Math.Max(.05, Snap(_v1 + d)), "tx"); break;
            case Part.Key: { double from = _drag.Key!.T, to = Math.Min(dur, Snap(_v0 + d)); if (to == from) break; K? moved = null; EditL(_drag.L!, l => { var k = l.Keys[_drag.Prop]; moved = k.FirstOrDefault(x => Math.Abs(x.T - from) < .001); if (moved == null || k.Any(x => x != moved && Math.Abs(x.T - to) < .02)) { moved = null; return; } moved.T = to; k.Sort((a, b) => a.T.CompareTo(b.T)); }, "tk"); if (moved != null) _drag = _drag with { Key = moved }; break; }
            case Part.Audio: EditA(_drag.A!, a => a.Start = Math.Min(dur, Snap(_v0 + d)), "ab"); break;
            case Part.AudioLeft: EditA(_drag.A!, a => { double n = Math.Clamp(Snap(_v0 + d), Math.Max(0, _v0 - _v2), _v0 + _v1 - .05); a.Start = n; a.TrimIn = Math.Round(_v2 + n - _v0, 3); a.Length = Math.Round(_v1 - (n - _v0), 3); }, "al"); break;
            case Part.AudioRight: EditA(_drag.A!, a => a.Length = Math.Max(.05, Snap(_v1 + d)), "ar"); break;
        }
    }
    bool _moved;
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { if (_drag?.P == Part.Scrub && _wasPlaying) _s.Player.Play(); else if (_drag != null && !_moved && _drag.P != Part.Scrub) _s.Player.Seek(Tm(_from.X)); _drag = null; _moved = false; ReleaseMouseCapture(); }
    protected override void OnMouseRightButtonDown(MouseButtonEventArgs e) { if (At(e.GetPosition(this)) is { P: Part.Key } h) { EditL(h.L!, l => { l.Keys[h.Prop].RemoveAll(k => Math.Abs(k.T - h.Key!.T) < .001); if (l.Keys[h.Prop].Count == 0) l.Keys.Remove(h.Prop); }, ""); e.Handled = true; return; }
        Focus(); var p = e.GetPosition(this); if (_drag != null || p.Y < Ruler || _rows.FirstOrDefault(r => p.Y >= r.Y && p.Y < r.Y + r.H) is not { } row) return; if (row.L != null) _s.Select(row.L.Id); else _s.Select("", row.A!.Id); e.Handled = true; MenuAsked?.Invoke(row.L, row.A); }
    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        var m = Keyboard.Modifiers;
        if (m.HasFlag(ModifierKeys.Control)) { double x = Math.Max(Head, e.GetPosition(this).X), t = Tm(x); _zoom = Math.Clamp(_zoom * (e.Delta > 0 ? 1.25 : .8), 1, 60); _x0 = Math.Max(0, t * Pps - (x - Head)); }
        else if (m.HasFlag(ModifierKeys.Shift)) _x0 -= e.Delta; else _y0 -= e.Delta / 3.0;
        _x0 = Math.Clamp(_x0, 0, Math.Max(0, _s.Duration * Pps - (ActualWidth - Head - 14))); _y0 = Math.Max(0, _y0); InvalidateVisual();
    }
}
