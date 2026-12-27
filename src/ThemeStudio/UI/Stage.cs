using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ThemeStudio.Engine;
using ThemeStudio.Services;
using Geometry = ThemeStudio.Engine.Geometry;

namespace ThemeStudio.UI;

/// <summary>The preview picture, with click-to-select, drag-to-move and a resize handle.</summary>
public class Stage : FrameworkElement
{
    readonly Studio _s; WriteableBitmap? _bmp; int _pending; readonly DrawingVisual _over = new(); public bool ShowHandles = true; public double Aspect = 16 / 9.0;
    enum Mode { None, Move, Size } Mode _m; Point _from; double _x, _y, _w, _h, _sc; bool _moved;
    public event Action<int>? Browse;
    public Stage(Studio s) { _s = s; Focusable = true; AddVisualChild(_over); ClipToBounds = true; s.Player.Frame = OnFrame; s.SelectionChanged += Overlay; s.Edited += Overlay; }
    protected override int VisualChildrenCount => 1; protected override Visual GetVisualChild(int i) => _over;
    Rect Area { get { double w = ActualWidth, h = w / Aspect; if (h > ActualHeight) { h = ActualHeight; w = h * Aspect; } return new((ActualWidth - w) / 2, (ActualHeight - h) / 2, w, h); } }

    void OnFrame(byte[] b, int w, int h)
    {
        if (Interlocked.Exchange(ref _pending, 1) == 1) return; // the screen is busy; skip rather than queue up
        using var done = new ManualResetEventSlim();
        var op = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Render, () =>
        {
            try { if (_bmp == null || _bmp.PixelWidth != w || _bmp.PixelHeight != h) { _bmp = new WriteableBitmap(w, h, 96, 96, PixelFormats.Bgr32, null); InvalidateVisual(); } _bmp.WritePixels(new Int32Rect(0, 0, w, h), b, w * 4, 0); if (ShowHandles) Overlay(); }
            finally { _pending = 0; done.Set(); }
        });
        while (!done.Wait(50)) if (op.Status == System.Windows.Threading.DispatcherOperationStatus.Aborted || Dispatcher.HasShutdownStarted) { _pending = 0; return; }
    }
    protected override void OnRender(DrawingContext dc) { dc.DrawRectangle(T.Bg, null, new(0, 0, ActualWidth, ActualHeight)); dc.DrawRectangle(Brushes.Black, null, Area); if (_bmp != null) dc.DrawImage(_bmp, Area); }
    protected override void OnRenderSizeChanged(SizeChangedInfo i) { base.OnRenderSizeChanged(i); Overlay(); }

    static readonly Pen P1 = new(T.Accent, 1.5), P2 = new(T.B("#90FFFFFF"), 1) { DashStyle = DashStyles.Dash };
    void Overlay()
    {
        using var dc = _over.RenderOpen(); if (!ShowHandles || _s.Layer is not { } l || _s.Player.Playing || l.Kind == LayerKind.Background) return;
        var a = Area; if (a.Width < 10) return; dc.PushClip(new RectangleGeometry(a)); dc.PushTransform(new TranslateTransform(a.X, a.Y));
        var (p, st) = Geometry.Corners(_s.Project, l, _s.Player.Time, _s.Duration, a.Width, a.Height); var g = new StreamGeometry(); using (var c = g.Open()) { c.BeginFigure(new(p[0].X, p[0].Y), false, true); for (int i = 1; i < 4; i++) c.LineTo(new(p[i].X, p[i].Y), true, false); }
        dc.DrawGeometry(null, st.Visible ? P1 : P2, g); if (l.Kind != LayerKind.Particles) dc.DrawRectangle(T.Accent, null, new(p[2].X - 5, p[2].Y - 5, 10, 10));
    }
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        Focus(); var a = Area; var q = e.GetPosition(this) - a.TopLeft; double t = _s.Player.Time, d = _s.Duration; if (_s.Doc == null) return;
        if (_s.Layer is { Kind: not LayerKind.Background and not LayerKind.Particles } cur && !_s.Player.Playing) { var (p, _) = Geometry.Corners(_s.Project, cur, t, d, a.Width, a.Height); if (Math.Abs(p[2].X - q.X) < 9 && Math.Abs(p[2].Y - q.Y) < 9) { Begin(Mode.Size, cur, q); return; } }
        var hit = _s.Project.Layers.AsEnumerable().Reverse().FirstOrDefault(l => l.Kind is not LayerKind.Background and not LayerKind.Particles && Geometry.Hit(_s.Project, l, t, d, a.Width, a.Height, q.X, q.Y));
        if (hit == null) return; _s.Select(hit.Id); Begin(Mode.Move, hit, q);
    }
    void Begin(Mode m, Layer l, Vector q) { _m = m; _from = (Point)q; _moved = false; _x = Animator.Value(l, "X", _s.Player.Time); _y = Animator.Value(l, "Y", _s.Player.Time); (_w, _h) = Geometry.Size(l); _sc = l.Scale; CaptureMouse(); }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        var a = Area; var q = (Point)(e.GetPosition(this) - a.TopLeft); if (_m == Mode.None || _s.Layer is not { } l) return; if (!_moved && (q - _from).Length < 3) return; _moved = true;
        double dx = (q.X - _from.X) / a.Width * Animator.DW, dy = (q.Y - _from.Y) / a.Height * Animator.DH; bool sh = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift); string id = l.Id;
        if (_m == Mode.Move) { if (sh) if (Math.Abs(dx) > Math.Abs(dy)) dy = 0; else dx = 0; Put(l, "X", Math.Round(_x + dx, 1)); Put(l, "Y", Math.Round(_y + dy, 1)); }
        else if (l.Kind == LayerKind.Video) _s.Edit(p => { var v = p.Layers.First(x => x.Id == id); v.W = Math.Max(20, Math.Round(_w + dx * 2, 1)); v.H = Math.Max(20, Math.Round(sh ? v.W * _h / _w : _h + dy * 2, 1)); }, "size" + id);
        else { var o = Geometry.Opaque(l); double k = 1 + dx * 2 / Math.Max(30, _w * _sc * o.Width); _s.Edit(p => p.Layers.First(x => x.Id == id).Scale = Math.Clamp(Math.Round(_sc * k, 3), .02, 20), "size" + id); }
    }
    /// <summary>Moves the base value, or the keyframe at the playhead when the property is animated.</summary>
    void Put(Layer l, string prop, double v) { string id = l.Id; _s.Edit(p => { var x = p.Layers.First(q => q.Id == id); if (x.Keys.TryGetValue(prop, out var k) && k.Count > 0) _s.SetKey(x, prop, _s.Player.Time, v); else if (prop == "X") x.X = v; else x.Y = v; }, "move" + id); }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) { _m = Mode.None; ReleaseMouseCapture(); }
    protected override void OnMouseWheel(MouseWheelEventArgs e) => Browse?.Invoke(e.Delta > 0 ? -1 : 1);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_s.Layer is not { } l) return; double n = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1; double x = Animator.Value(l, "X", _s.Player.Time), y = Animator.Value(l, "Y", _s.Player.Time);
        switch (e.Key) { case System.Windows.Input.Key.Left: Put(l, "X", x - n); break; case System.Windows.Input.Key.Right: Put(l, "X", x + n); break; case System.Windows.Input.Key.Up: Put(l, "Y", y - n); break; case System.Windows.Input.Key.Down: Put(l, "Y", y + n); break; default: return; }
        e.Handled = true;
    }
}
