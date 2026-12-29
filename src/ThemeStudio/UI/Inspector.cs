using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ThemeStudio.Engine;
using ThemeStudio.Media;
using ThemeStudio.Services;

namespace ThemeStudio.UI;

/// <summary>Builds the property rows on the right-hand side. Rows read through getters so they can refresh in place while you drag.</summary>
public class Rows
{
    public readonly StackPanel Panel = new() { Margin = new(12, 6, 14, 20) }; readonly List<Action> _refresh = new(); StackPanel _cur; bool _busy; readonly Window _w; static readonly HashSet<string> Closed = new();
    public Rows(Window w) { _w = w; _cur = Panel; }
    public void Clear() { Panel.Children.Clear(); _refresh.Clear(); _cur = Panel; }
    public void Refresh() { _busy = true; foreach (var r in _refresh) r(); _busy = false; }
    public void Section(string title, bool open = true)
    {
        var body = new StackPanel { Margin = new(0, 2, 0, 6) }; var h = new TextBlock { FontWeight = FontWeights.SemiBold, FontSize = 13, Cursor = Cursors.Hand, Padding = new(0, 10, 0, 5), Background = Brushes.Transparent }; if (!open && !Closed.Contains("+" + title)) Closed.Add(title);
        void Show() { bool o = !Closed.Contains(title); body.Visibility = o ? Visibility.Visible : Visibility.Collapsed; h.Text = (o ? "▾  " : "▸  ") + title; }
        h.MouseLeftButtonDown += (_, _) => { if (!Closed.Remove(title)) Closed.Add(title); else Closed.Add("+" + title); Show(); }; Show(); Panel.Children.Add(new Border { BorderBrush = T.Line, BorderThickness = new(0, 1, 0, 0), Child = h }); Panel.Children.Add(body); _cur = body;
    }
    public Grid Row(string label, UIElement ctl, UIElement? extra = null)
    {
        var g = new Grid { Margin = new(0, 2, 0, 2), MinHeight = 28 }; g.ColumnDefinitions.Add(new() { Width = new(112) }); g.ColumnDefinitions.Add(new()); g.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        g.Children.Add(new TextBlock { Text = label, Foreground = T.Dim, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = label }); Grid.SetColumn(ctl, 1); g.Children.Add(ctl); if (extra != null) { Grid.SetColumn(extra, 2); g.Children.Add(extra); } _cur.Children.Add(g); return g;
    }
    public void Note(string s) => _cur.Children.Add(new TextBlock { Text = s, Foreground = T.Dim, TextWrapping = TextWrapping.Wrap, FontSize = 12, Margin = new(0, 2, 0, 6) });
    public void Live(Func<string> f, Brush? b = null) { var t = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = b ?? T.Text, Margin = new(0, 2, 0, 6) }; _refresh.Add(() => t.Text = f()); _cur.Children.Add(t); }
    public void Buttons(params Button[] b) { var p = new WrapPanel { Margin = new(0, 4, 0, 4) }; foreach (var x in b) { x.Margin = new(0, 0, 6, 6); p.Children.Add(x); } _cur.Children.Add(p); }
    public void Num(string label, Func<double> get, Action<double> set, double step, double min = -1e6, double max = 1e6, string unit = "", UIElement? extra = null, bool slider = false)
    {
        var b = new TextBox { MinWidth = 60, IsUndoEnabled = false, VerticalContentAlignment = VerticalAlignment.Center, ToolTip = "Type a value, use the arrow keys, or drag the label" }; string F(double v) => Math.Round(v, 3).ToString(CultureInfo.InvariantCulture) + unit; Slider? sl = null;
        void Commit() { var t = b.Text.Replace(unit == "" ? "\u0001" : unit, "").Replace(',', '.').Trim(); if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && F(Math.Clamp(v, min, max)) != F(get())) set(Math.Clamp(v, min, max)); b.Text = F(get()); }
        b.LostKeyboardFocus += (_, _) => Commit(); b.PreviewKeyDown += (_, e) => { double k = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift) ? 10 : 1; if (e.Key == System.Windows.Input.Key.Enter) { Commit(); b.SelectAll(); e.Handled = true; } else if (e.Key is System.Windows.Input.Key.Up or System.Windows.Input.Key.Down) { set(Math.Clamp(Math.Round(get() + (e.Key == System.Windows.Input.Key.Up ? 1 : -1) * step * k, 4), min, max)); b.Text = F(get()); e.Handled = true; } };
        UIElement ctl = b; if (slider) { var d = new DockPanel(); b.Width = 66; DockPanel.SetDock(b, Dock.Right); d.Children.Add(b); sl = new Slider { Minimum = min, Maximum = max, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 8, 0), IsMoveToPointEnabled = true }; sl.ValueChanged += (_, e) => { if (!_busy) set(Math.Round(e.NewValue, 3)); }; d.Children.Add(sl); ctl = d; }
        var g = Row(label, ctl, extra); var tb = (TextBlock)g.Children[0]; tb.Cursor = Cursors.SizeWE; double x0 = 0, v0 = 0; tb.MouseLeftButtonDown += (_, e) => { x0 = e.GetPosition(null).X; v0 = get(); tb.CaptureMouse(); }; tb.MouseMove += (_, e) => { if (tb.IsMouseCaptured) set(Math.Clamp(Math.Round(v0 + Math.Round((e.GetPosition(null).X - x0) / 3) * step, 4), min, max)); }; tb.MouseLeftButtonUp += (_, _) => tb.ReleaseMouseCapture();
        _refresh.Add(() => { if (!b.IsKeyboardFocused) b.Text = F(get()); if (sl != null) sl.Value = get(); });
    }
    public void Combo(string label, IEnumerable<string> items, Func<string> get, Action<string> set, UIElement? extra = null)
    { var c = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, ItemsSource = items.ToList(), MaxDropDownHeight = 420 }; c.SelectionChanged += (_, _) => { if (!_busy && c.SelectedItem is string s && s != get()) set(s); }; Row(label, c, extra); _refresh.Add(() => c.SelectedItem = get()); }
    public void Check(string label, Func<bool> get, Action<bool> set) { var c = new CheckBox { Content = label, Margin = new(0, 2, 0, 2) }; c.Click += (_, _) => set(c.IsChecked == true); _refresh.Add(() => c.IsChecked = get()); _cur.Children.Add(c); }
    public void Text(string label, Func<string> get, Action<string> set, bool multi = false) { var b = new TextBox { AcceptsReturn = multi, MinHeight = multi ? 60 : 0, TextWrapping = TextWrapping.Wrap }; b.TextChanged += (_, _) => { if (!_busy && b.Text != get()) set(b.Text); }; Row(label, b); _refresh.Add(() => { if (b.Text != get()) b.Text = get(); }); }
    public void Color(string label, Func<string> get, Action<string> set)
    {
        var d = new DockPanel(); var sw = new Border { Width = 34, CornerRadius = new(4), BorderBrush = T.Line, BorderThickness = new(1), Margin = new(0, 0, 6, 0), Cursor = Cursors.Hand }; var b = new TextBox { IsUndoEnabled = false }; d.Children.Add(sw); d.Children.Add(b); sw.MouseLeftButtonDown += (_, _) => { if (Dialogs.PickColor(_w, get()) is { } c) set(c); };
        b.LostKeyboardFocus += (_, _) => { if (b.Text != get() && (b.Text == "rainbow" || SkiaSharp.SKColor.TryParse(b.Text, out _))) set(b.Text); b.Text = get(); }; Row(label, d); _refresh.Add(() => { if (!b.IsKeyboardFocused) b.Text = get(); try { sw.Background = T.B(get()); } catch { sw.Background = new LinearGradientBrush(Colors.Red, Colors.Cyan, 0); } });
    }
    public void File(string label, string filter, Func<string> get, Action<string> set, bool clear = false)
    {
        var d = new DockPanel(); var x = T.Btn("…", () => { if (Dialogs.Files(_w, filter, false, Path.GetDirectoryName(get())).FirstOrDefault() is { } f) set(f); }); x.Margin = new(4, 0, 0, 0); DockPanel.SetDock(x, Dock.Right); d.Children.Add(x); if (clear) { var c = T.Btn("✕", () => set(""), "Remove"); c.Margin = new(4, 0, 0, 0); DockPanel.SetDock(c, Dock.Right); d.Children.Add(c); }
        var t = new TextBlock { VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }; d.Children.Add(t); Row(label, d); _refresh.Add(() => { t.Text = get() == "" ? "None" : Path.GetFileName(get()); t.ToolTip = get(); t.Foreground = get() != "" && !System.IO.File.Exists(get()) ? T.Bad : T.Text; });
    }
}

public class Inspector
{
    readonly Studio _s; readonly Window _w; public readonly Rows Element, Theme, Export; string _built = "";
    public Inspector(Studio s, Window w)
    {
        _s = s; _w = w; Element = new(w); Theme = new(w); Export = new(w); s.Opened += () => { _built = ""; BuildTheme(); BuildExport(); }; s.SelectionChanged += Sync; s.Edited += Sync; s.LibraryChanged += BuildExport;
    }
    /// <summary>The animated GIF or WebP this element shows, if it is one.</summary>
    static ImageInfo? Moving(Layer l) => l.Kind is LayerKind.Image or LayerKind.Background && l.Frames.Count == 0 && ImageInfo.Get(l.Source) is { Frames: > 1 } i ? i : null;
    string Shape() => _s.Layer is { } l ? $"{l.Id}|{l.Kind}|{l.Filters.Count}|{string.Join(",", l.Filters.Select(f => f.Type))}|{l.Borders.Count}|{string.Join(",", l.Keys.Select(k => k.Key + k.Value.Count))}|{l.Frames.Count}|{Moving(l)?.Length}|{l.Particles?.Files.Count}|{l.Enter is "none"}|{l.Exit is "none"}|{l.EnterEase.StartsWith("bez")}" : _s.Audio?.Id ?? "";
    void Sync() { var sh = Shape(); if (sh != _built) { _built = sh; Build(); } Element.Refresh(); Theme.Refresh(); Export.Refresh(); }

    void E(Action<Layer> f, string m) { string id = _s.SelLayer; _s.Edit(p => { if (p.Layers.FirstOrDefault(l => l.Id == id) is { } l) f(l); }, m + id); }
    void A(Action<AudioClip> f, string m) { string id = _s.SelAudio; _s.Edit(p => { if (p.Audio.FirstOrDefault(l => l.Id == id) is { } l) f(l); }, m + id); }
    Layer L => _s.Layer ?? _none; static readonly Layer _none = new() { Particles = new() }; AudioClip Au => _s.Audio ?? _noneA; static readonly AudioClip _noneA = new();
    void N(string label, Func<Layer, double> g, Action<Layer, double> set, double step, double min = -1e6, double max = 1e6, string unit = "", bool slider = false) => Element.Num(label, () => g(L), v => E(l => set(l, v), label), step, min, max, unit, null, slider);

    /// <summary>A number that can also be animated: ◇ adds a keyframe at the playhead, ◆ removes the one that is there.</summary>
    void KeyNum(string label, string prop, Action<Layer, double> set, double step, double min = -1e6, double max = 1e6, string unit = "", bool slider = false)
    {
        var b = new Button { Width = 26, Padding = new(0), Margin = new(5, 0, 0, 0), ToolTip = "Add or remove a keyframe at the playhead" }; double Tm() => _s.Player.Time;
        bool Has() => L.Keys.TryGetValue(prop, out var k) && k.Any(x => Math.Abs(x.T - Tm()) < .02);
        b.Click += (_, _) => { double t = Tm(), v = Animator.Value(L, prop, t); bool had = Has(); E(l => { if (had) { l.Keys[prop].RemoveAll(x => Math.Abs(x.T - t) < .02); if (l.Keys[prop].Count == 0) l.Keys.Remove(prop); } else _s.SetKey(l, prop, t, v); }, ""); };
        Element.Num(label, () => Animator.Value(L, prop, Tm()), v => E(l => { if (l.Keys.TryGetValue(prop, out var k) && k.Count > 0) _s.SetKey(l, prop, Tm(), v); else set(l, v); }, prop), step, min, max, unit, b, slider);
        b.Loaded += (_, _) => Mark(); void Mark() { bool any = L.Keys.ContainsKey(prop); b.Content = Has() ? "◆" : "◇"; b.Foreground = any ? T.Warn : T.Dim; } _s.Edited += Mark; b.Unloaded += (_, _) => _s.Edited -= Mark;
    }
    void Build()
    {
        var r = Element; r.Clear(); if (_s.Audio != null) { BuildAudio(); return; } if (_s.Layer is not { } l) { r.Note(_s.Doc == null ? "Choose a theme on the left." : "Choose an element in the timeline, or click one in the preview."); return; }
        bool bg = l.Kind == LayerKind.Background, pt = l.Kind == LayerKind.Particles; r.Text("Name", () => L.Name, v => E(x => x.Name = v, "name"));
        if (l.Kind is LayerKind.Image or LayerKind.Background && l.Frames.Count == 0) r.File("File", "Pictures and videos|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp;*.mp4;*.mov;*.webm;*.mkv", () => L.Source, v => E(x => x.Source = v, "")); if (l.Kind == LayerKind.Video) r.File("File", Dialogs.Videos, () => L.Source, v => E(x => x.Source = v, ""));
        if (l.Kind == LayerKind.Text)
        {
            r.Section("Text"); r.Text("Text", () => L.Text, v => E(x => x.Text = v, "text"), true); r.Combo("Font", Fonts.SystemFontFamilies.Select(f => f.Source).OrderBy(f => f), () => L.Font, v => E(x => x.Font = v, "")); N("Size", x => x.FontSize, (x, v) => x.FontSize = v, 1, 4, 600); r.Color("Colour", () => L.Color, v => E(x => x.Color = v, "")); N("Outline", x => x.TextOutlineSize, (x, v) => x.TextOutlineSize = v, .5, 0, 40); r.Color("Outline colour", () => L.TextOutline, v => E(x => x.TextOutline = v, "")); N("Letter spacing", x => x.LetterSpacing, (x, v) => x.LetterSpacing = v, .5, -20, 100); r.Check("Bold", () => L.Bold, v => E(x => x.Bold = v, "")); r.Check("Italic", () => L.Italic, v => E(x => x.Italic = v, ""));
        }
        if (!bg)
        {
            r.Section(pt ? "Timing" : "Entrance"); if (!pt) { r.Combo("Animation", Animator.EnterTypes, () => L.Enter, v => E(x => x.Enter = v, "")); r.Combo("Comes from", Animator.StartTypes, () => L.Start, v => E(x => x.Start = v, "")); }
            N("Starts at", x => x.Delay, (x, v) => x.Delay = v, .05, 0, 3600, " s"); if (!pt) { N("Takes", x => x.Time, (x, v) => x.Time = v, .05, 0, 600, " s"); Ease("Easing", () => L.EnterEase == "" ? "(preset)" : L.EnterEase, v => E(x => x.EnterEase = v == "(preset)" ? "" : v, ""), true); N("Turns (Z)", x => x.SpinZ, (x, v) => x.SpinZ = v, 15, unit: "°"); N("Turns (X)", x => x.SpinX, (x, v) => x.SpinX = v, 15, unit: "°"); N("Turns (Y)", x => x.SpinY, (x, v) => x.SpinY = v, 15, unit: "°"); }
        }
        r.Section("Fade"); N("Fade in", x => x.FadeIn, (x, v) => x.FadeIn = v, .05, 0, 600, " s"); N("Fade out", x => x.FadeOut, (x, v) => x.FadeOut = v, .05, 0, 600, " s"); r.Note("Works together with any animation. Fade out ends when the element leaves, or at the end of the video.");
        if (!bg)
        {
            if (!pt) { r.Section("While on screen"); r.Combo("Motion", Animator.RestTypes, () => L.Rest, v => E(x => x.Rest = v, "")); N("Amount", x => x.RestAmount, (x, v) => x.RestAmount = v, .05, 0, 4, "", true); N("Speed", x => x.RestSpeed, (x, v) => x.RestSpeed = v, .05, .1, 4, "", true); }
            r.Section("Exit", l.Exit != "none"); r.Combo("Animation", Animator.ExitTypes, () => L.Exit, v => E(x => { if (x.Exit == "none" && v != "none") x.ExitAt = Math.Max(x.Delay, Math.Round(_s.Duration - 1.5, 2)); x.Exit = v; }, "")); if (l.Exit != "none") { N("Starts at", x => x.ExitAt, (x, v) => x.ExitAt = v, .05, 0, 3600, " s"); N("Takes", x => x.ExitTime, (x, v) => x.ExitTime = v, .05, 0, 600, " s"); }
        }
        if (pt) BuildParticles(l);
        r.Section("Position and size", !bg); KeyNum("X", "X", (x, v) => x.X = v, 1); KeyNum("Y", "Y", (x, v) => x.Y = v, 1); if (!bg && !pt) { N("Width", x => x.W, (x, v) => x.W = v, 1, 0, 8000); N("Height", x => x.H, (x, v) => x.H = v, 1, 0, 8000); }
        KeyNum("Scale", "Scale", (x, v) => x.Scale = v, .01, 0, 50); if (!pt) { KeyNum("Scale X", "ScaleX", (x, v) => x.ScaleX = v, .01, -50, 50); KeyNum("Scale Y", "ScaleY", (x, v) => x.ScaleY = v, .01, -50, 50); } KeyNum("Rotation", "Rotation", (x, v) => x.Rotation = v, 1, unit: "°");
        if (!pt) { KeyNum("Tilt X", "RotX", (x, v) => x.RotX = v, 1, unit: "°"); KeyNum("Tilt Y", "RotY", (x, v) => x.RotY = v, 1, unit: "°"); KeyNum("Skew X", "SkewX", (x, v) => x.SkewX = v, 1, -80, 80, "°"); KeyNum("Skew Y", "SkewY", (x, v) => x.SkewY = v, 1, -80, 80, "°"); N("Pivot X", x => x.AnchorX, (x, v) => x.AnchorX = v, .05, 0, 1, "", true); N("Pivot Y", x => x.AnchorY, (x, v) => x.AnchorY = v, .05, 0, 1, "", true); }
        if (!pt) r.Note("Positions use HyperSpin's 1024 × 768 space. Width or height 0 = the picture's own size.");
        if (l.Kind == LayerKind.Video)
        {
            r.Section("Video and its sound"); r.Num("Volume", () => L.Volume * 100, v => E(x => x.Volume = v / 100, "vol"), 5, 0, 200, "%", null, true); r.Check("Mute", () => L.Muted, v => E(x => x.Muted = v, "")); N("Skip the first", x => x.TrimIn, (x, v) => x.TrimIn = v, .5, 0, 36000, " s"); N("Clip starts at", x => x.MediaStart, (x, v) => x.MediaStart = v, .1, 0, 3600, " s"); r.Check("Loop", () => L.Loop, v => E(x => x.Loop = v, "")); r.Combo("Fit", Enum.GetNames<FitMode>(), () => L.Fit.ToString(), v => E(x => x.Fit = Enum.Parse<FitMode>(v), ""));
            r.File("Frame picture", Dialogs.Images, () => L.Overlay, v => E(x => x.Overlay = v, ""), true); r.Check("Frame goes behind the video", () => L.OverlayBelow, v => E(x => x.OverlayBelow = v, ""));
        }
        if (Moving(l) is { } mv)
        {
            r.Section("Animated picture"); r.Note($"{mv.Frames} frames, {mv.Length:0.##} seconds. Starts when the element appears."); r.Num("Speed", () => L.GifSpeed * 100, v => E(x => x.GifSpeed = v / 100, "gif"), 5, 5, 400, "%", null, true); r.Check("Loop", () => L.Loop, v => E(x => x.Loop = v, "")); r.Note("Without Loop it stops on its last frame.");
        }
        else if (l.Kind == LayerKind.Image)
        {
            r.Section("Picture frames", l.Frames.Count > 0 || l.SheetCols * l.SheetRows > 1); r.Note(l.Frames.Count > 0 ? $"Flip book with {l.Frames.Count} pictures." : "Turn this into a flip book (several pictures) or a sprite sheet (one picture cut into a grid). GIFs animate by themselves.");
            r.Buttons(T.Btn("Choose flip book pictures…", () => { var f = Dialogs.Files(_w, Dialogs.Images, true); if (f.Length > 0) E(x => x.Frames = f.OrderBy(n => n.Length).ThenBy(n => n).ToList(), ""); }), T.Btn("Clear", () => E(x => { x.Frames.Clear(); x.SheetCols = x.SheetRows = 1; }, ""))); if (l.Frames.Count == 0) { N("Sheet columns", x => x.SheetCols, (x, v) => x.SheetCols = (int)v, 1, 1, 64); N("Sheet rows", x => x.SheetRows, (x, v) => x.SheetRows = (int)v, 1, 1, 64); } N("Pictures per second", x => x.FrameRate, (x, v) => x.FrameRate = v, 1, .1, 120); r.Check("Loop", () => L.Loop, v => E(x => x.Loop = v, ""));
        }
        r.Section("Look"); KeyNum("Opacity", "Opacity", (x, v) => x.Opacity = v, .05, 0, 1, "", true); r.Combo("Blend", Renderer.BlendNames, () => L.Blend, v => E(x => x.Blend = v, "")); if (!pt) r.Color("Tint", () => L.Tint, v => E(x => x.Tint = v, ""));
        if (!bg && !pt)
        {
            N("Round corners", x => x.CornerRadius, (x, v) => x.CornerRadius = v, 1, 0, 400); r.File("Mask", Dialogs.Images, () => L.Mask, v => E(x => x.Mask = v, ""), true); if (l.Mask != "") { r.Check("Invert mask", () => L.MaskInvert, v => E(x => x.MaskInvert = v, "")); r.Check("Mask by brightness", () => L.MaskLuma, v => E(x => x.MaskLuma = v, "")); }
            for (int i = 0; i < l.Borders.Count; i++) { int k = i; r.Num($"Border {i + 1} size", () => k < L.Borders.Count ? L.Borders[k].Size : 0, v => E(x => x.Borders[k].Size = v, "bs" + k), 1, 0, 200); r.Color($"Border {i + 1} colour", () => k < L.Borders.Count ? L.Borders[k].Color : "#000000", v => E(x => x.Borders[k].Color = v, "")); }
            r.Buttons(T.Btn("Add border", () => E(x => x.Borders.Add(new() { Size = x.Borders.Count == 0 ? 4 : x.Borders.Max(b => b.Size) + 4, Color = x.Borders.Count % 2 == 0 ? "#FFFFFF" : "#000000" }), "")), T.Btn("Remove last", () => E(x => { if (x.Borders.Count > 0) x.Borders.RemoveAt(x.Borders.Count - 1); }, "")));
        }
        if (!pt)
        {
            r.Section("Filters", l.Filters.Count > 0);
            for (int i = 0; i < l.Filters.Count; i++)
            {
                int k = i; var d = Filters.Get(l.Filters[i].Type); FilterFx F() => k < L.Filters.Count ? L.Filters[k] : new(); r.Check(d.Name, () => F().On, v => E(x => x.Filters[k].On = v, "")); r.Num(d.Hint, () => F().Amount, v => E(x => x.Filters[k].Amount = v, "fa" + k), (d.Max - d.Min) / 100, d.Min, d.Max, "", null, true);
                if (d.B != null) r.Num(d.B, () => F().B, v => E(x => x.Filters[k].B = v, "fb" + k), .05); if (d.C != null) r.Num(d.C, () => F().C, v => E(x => x.Filters[k].C = v, "fc" + k), .05); if (d.Color) r.Color("Colour", () => F().Color, v => E(x => x.Filters[k].Color = v, "")); r.Buttons(T.Btn("Remove " + d.Name, () => E(x => x.Filters.RemoveAt(k), "")));
            }
            var add = new ComboBox { ItemsSource = Filters.All.Select(f => f.Name).ToList(), HorizontalAlignment = HorizontalAlignment.Stretch }; add.SelectionChanged += (_, _) => { if (add.SelectedItem is string n) { var d = Filters.Get(n); E(x => x.Filters.Add(new() { Type = n, Amount = d.Default, B = d.BDefault, C = d.CDefault, Color = n is "Chroma Key" ? "#00FF00" : n is "Color Replace" ? "#FF0000" : n == "Glow" ? "#FFD27A" : "#000000" }), ""); } }; r.Row("Add filter", add);
            KeyNum("Animated blur", "Blur", (x, v) => _s.SetKey(x, "Blur", _s.Player.Time, v), 1, 0, 100); KeyNum("Animated pixelate", "Pixelate", (x, v) => _s.SetKey(x, "Pixelate", _s.Player.Time, v), 1, 0, 100); KeyNum("Animated glow", "Glow", (x, v) => _s.SetKey(x, "Glow", _s.Player.Time, v), .1, 0, 3); KeyNum("Animated hue", "Hue", (x, v) => _s.SetKey(x, "Hue", _s.Player.Time, v), 5, -720, 720);
        }
        if (l.Keys.Count > 0)
        {
            r.Section("Keyframes"); r.Note("Drag ◆ in the timeline to move one, right-click to delete it, double-click an empty spot to add one.");
            foreach (var prop in l.Keys.Keys) for (int i = 0; i < l.Keys[prop].Count; i++) { int k = i; string p = prop; Engine.Key Q() => L.Keys.TryGetValue(p, out var z) && k < z.Count ? z[k] : new(); r.Num($"{p} · {i + 1} value", () => Q().V, v => E(x => x.Keys[p][k].V = v, "kv" + p + k), 1); r.Num("     time", () => Q().T, v => E(x => { x.Keys[p][k].T = v; x.Keys[p].Sort((a, b) => a.T.CompareTo(b.T)); }, ""), .05, 0, 3600, " s"); if (i < l.Keys[prop].Count - 1) Ease("     easing", () => Q().Ease, v => E(x => x.Keys[p][k].Ease = v, "")); }
        }
    }
    void Ease(string label, Func<string> get, Action<string> set, bool preset = false)
    {
        var items = (preset ? new[] { "(preset)" } : Array.Empty<string>()).Concat(Easing.Names).Append("Custom curve").ToList(); Element.Combo(label, items, () => get().StartsWith("bez") ? "Custom curve" : get(), v => set(v == "Custom curve" ? "bezier(0.25,0.1,0.25,1)" : v)); if (get().StartsWith("bez")) Element.Text("     x1,y1,x2,y2", () => get().Replace("bezier(", "").TrimEnd(')'), v => { if (v.Split(',').Length == 4 && v.Split(',').All(q => double.TryParse(q, NumberStyles.Float, CultureInfo.InvariantCulture, out _))) set($"bezier({v})"); });
    }
    void BuildParticles(Layer l)
    {
        var r = Element; void P(string n, Func<ParticleSettings, double> g, Action<ParticleSettings, double> s, double st, double lo = -1e5, double hi = 1e5, string u = "") => r.Num(n, () => g(L.Particles ?? new()), v => E(x => s(x.Particles!, v), "p" + n), st, lo, hi, u);
        r.Section("Particles"); r.Combo("Start from", new[] { "" }.Concat(Particles.Presets.Keys), () => "", v => { if (v != "") E(x => { var f = x.Particles!.Files; x.Particles = Particles.Presets[v](); x.Particles.Files = f; x.Name = v; x.Y = Particles.PresetY(v); }, ""); });
        r.Combo("Shape", Particles.Sprites, () => L.Particles!.Sprite, v => E(x => { x.Particles!.Sprite = v; x.Particles.Files.Clear(); }, "")); r.Buttons(T.Btn(l.Particles!.Files.Count > 0 ? $"Own pictures ({l.Particles.Files.Count})…" : "Use own pictures…", () => { var f = Dialogs.Files(_w, Dialogs.Images, true); if (f.Length > 0) E(x => x.Particles!.Files = f.ToList(), ""); }));
        P("Per second", p => p.Rate, (p, v) => p.Rate = v, 1, 0, 2000); P("On screen for, min", p => p.LifeMin, (p, v) => p.LifeMin = v, .1, .05, 120, " s"); P("On screen for, max", p => p.LifeMax, (p, v) => p.LifeMax = v, .1, .05, 120, " s"); P("Size min", p => p.SizeStartMin, (p, v) => p.SizeStartMin = v, .05, 0, 50); P("Size max", p => p.SizeStartMax, (p, v) => p.SizeStartMax = v, .05, 0, 50); P("Grows to ×", p => p.SizeEnd, (p, v) => p.SizeEnd = v, .1, 0, 50); P("Fade in", p => p.FadeIn, (p, v) => p.FadeIn = v, .05, 0, 60, " s"); P("Fade out", p => p.FadeOut, (p, v) => p.FadeOut = v, .05, 0, 60, " s"); r.Color("Colour", () => L.Particles!.ColorStart, v => E(x => x.Particles!.ColorStart = v, "")); r.Color("Ends as", () => L.Particles!.ColorEnd, v => E(x => x.Particles!.ColorEnd = v, "")); P("Twinkle", p => p.Twinkle, (p, v) => p.Twinkle = v, .05, 0, 1);
        r.Section("Particle movement"); P("Speed min", p => p.SpeedMin, (p, v) => p.SpeedMin = v, 5); P("Speed max", p => p.SpeedMax, (p, v) => p.SpeedMax = v, 5); P("Direction min", p => p.AngleMin, (p, v) => p.AngleMin = v, 5, u: "°"); P("Direction max", p => p.AngleMax, (p, v) => p.AngleMax = v, 5, u: "°"); r.Note("0° = right, 90° = down, 180° = left, 270° = up."); P("Gravity", p => p.Gravity, (p, v) => p.Gravity = v, 10); P("Wind", p => p.Wind, (p, v) => p.Wind = v, 5); P("Drag", p => p.Drag, (p, v) => p.Drag = v, .1, -5, 20); P("Sway", p => p.SwayAmount, (p, v) => p.SwayAmount = v, 2); P("Sway speed", p => p.SwayFreq, (p, v) => p.SwayFreq = v, .05, 0, 20); P("Spin min", p => p.SpinMin, (p, v) => p.SpinMin = v, 10, u: "°/s"); P("Spin max", p => p.SpinMax, (p, v) => p.SpinMax = v, 10, u: "°/s"); r.Check("Point along the movement", () => L.Particles!.AlignToMotion, v => E(x => x.Particles!.AlignToMotion = v, ""));
        r.Section("Where they appear"); r.Combo("Area", new[] { "box", "ellipse", "ring" }, () => L.Particles!.Shape, v => E(x => x.Particles!.Shape = v, "")); P("Area width", p => p.Width, (p, v) => p.Width = v, 10, 0, 5000); P("Area height", p => p.Height, (p, v) => p.Height = v, 10, 0, 5000); P("Burst of", p => p.Burst, (p, v) => p.Burst = (int)v, 5, 0, 2000); P("Burst every", p => p.BurstEvery, (p, v) => p.BurstEvery = v, .1, 0, 600, " s"); P("Most at once", p => p.Limit, (p, v) => p.Limit = (int)v, 50, 1, 5000); r.Check("Already running at the start", () => L.Particles!.Prewarm, v => E(x => x.Particles!.Prewarm = v, "")); P("Variation", p => p.Seed, (p, v) => p.Seed = (int)v, 1, 0, 9999);
    }
    void BuildAudio()
    {
        var r = Element; void P(string n, Func<AudioClip, double> g, Action<AudioClip, double> s, double st, double lo = 0, double hi = 36000, string u = " s", bool sl = false) => r.Num(n, () => g(Au), v => A(x => s(x, v), "a" + n), st, lo, hi, u, null, sl);
        r.Text("Name", () => Au.Name, v => A(x => x.Name = v, "name")); r.File("File", Dialogs.Sounds, () => Au.Path, v => A(x => x.Path = v, "")); r.Section("Timing"); P("Plays at", a => a.Start, (a, v) => a.Start = v, .05); P("Skip the first", a => a.TrimIn, (a, v) => a.TrimIn = v, .05); P("Length", a => a.Length, (a, v) => a.Length = v, .05); r.Note("Length 0 = play to the end of the file."); r.Check("Loop", () => Au.Loop, v => A(x => x.Loop = v, ""));
        r.Section("Level"); P("Volume", a => a.Volume * 100, (a, v) => a.Volume = v / 100, 5, 0, 200, "%", true); r.Check("Mute", () => Au.Muted, v => A(x => x.Muted = v, "")); P("Fade in", a => a.FadeIn, (a, v) => a.FadeIn = v, .05); P("Fade out", a => a.FadeOut, (a, v) => a.FadeOut = v, .05); P("Lower the rest", a => a.Duck * 100, (a, v) => a.Duck = v / 100, 5, 0, 100, "%", true); r.Note("Lowers the game video and other sounds while this one plays, so it can be heard.");
    }
    void BuildTheme()
    {
        var r = Theme; r.Clear(); if (_s.Doc == null) return; void P(string n, Func<Project, double> g, Action<Project, double> s, double st, double lo, double hi, string u, bool sl = false) => r.Num(n, () => g(_s.Project), v => _s.Edit(p => s(p, v), "t" + n), st, lo, hi, u, null, sl);
        r.Section("This theme"); P("Length", p => p.Duration, (p, v) => p.Duration = v, 1, 0, 3600, " s"); r.Live(() => $"Exports as {_s.Duration:0.##} seconds." + (_s.Project.Duration == 0 ? " 0 = use the length on the Export tab." : ""), T.Dim); P("Volume", p => p.MasterVolume * 100, (p, v) => p.MasterVolume = v / 100, 5, 0, 200, "%", true); P("Fade to black", p => p.FadeOut, (p, v) => p.FadeOut = v, .1, 0, 60, " s"); r.Combo("Screen shape", new[] { "Stretch to fill (HyperSpin)", "Keep 4:3 shapes" }, () => _s.Project.LayoutMode == "fit" ? "Keep 4:3 shapes" : "Stretch to fill (HyperSpin)", v => _s.Edit(p => p.LayoutMode = v.StartsWith("Keep") ? "fit" : "stretch"));
        r.Combo("Background effect", new[] { "(use Export tab)" }.Concat(Renderer.BgFxNames), () => _s.Project.BackgroundFx == "" ? "(use Export tab)" : _s.Project.BackgroundFx, v => _s.Edit(p => p.BackgroundFx = v.StartsWith("(") ? "" : v));
        r.Section("Feel"); P("Motion speed", p => p.MotionSpeed, (p, v) => p.MotionSpeed = v, .05, .2, 4, "×", true); P("Preset fade length", p => p.FadeLength, (p, v) => p.FadeLength = v, .05, .2, 4, "×", true); r.Note("1.25 and 1.368 are the usual values for HyperSpin themes.");
        r.Section("Check"); r.Live(() => { var p = _s.Project; var bad = p.Layers.SelectMany(l => l.Frames.Append(l.Source).Append(l.Overlay).Append(l.Mask).Concat(l.Particles?.Files ?? new())).Concat(p.Audio.Select(a => a.Path)).Where(f => f != "" && !System.IO.File.Exists(f)).Distinct().Select(f => "Missing file: " + Path.GetFileName(f)); var late = p.Layers.Where(l => l.Visible && l.Delay >= _s.Duration).Select(l => $"{l.Name} starts after the video ends."); var all = (_s.Doc?.Notes ?? new()).Concat(bad).Concat(late).ToList(); return all.Count == 0 ? "No problems found." : string.Join("\n", all); });
        r.Section("HyperSpin 1"); r.Buttons(T.Btn("Write to Theme.xml", () => { if (_s.Doc == null) return; if (MessageBox.Show(_w, "Write positions, timing and animations into this theme's Theme.xml?\n\nThe original is kept beside it as Theme.xml.bak.", "Write to Theme.xml", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return; try { var lost = HyperSpin.WriteXml(_s.Doc.Entry, _s.Project); _s.Say("Theme.xml updated." + (lost.Count > 0 ? " Not in the HyperSpin 1 format: " + string.Join("; ", lost) : "")); } catch (Exception e) { _s.Say("Theme.xml was not changed: " + e.Message); } }), T.Btn("Reload from Theme.xml", _s.ReloadXml, "Starts again from Theme.xml. Undo brings your edits back."));
        r.Refresh();
    }
    public void BuildExport()
    {
        var r = Export; r.Clear(); var a = _s.Set; var x = a.Export; void Done() { a.Save(); if (_s.Doc != null) _s.Push(); r.Refresh(); Theme.Refresh(); }
        r.Section("Video"); r.Num("Length", () => x.Duration, v => { x.Duration = v; Done(); }, 1, 0, 3600, " s"); r.Note("Used by every theme without its own length. 0 = as long as the gameplay video."); r.Combo("Frame rate", new[] { "30", "60", "120" }, () => x.Fps.ToString("0"), v => { x.Fps = double.Parse(v); Done(); }); var sizes = new Dictionary<string, (int, int)> { ["1920 × 1080"] = (1920, 1080), ["1280 × 720"] = (1280, 720), ["2560 × 1440"] = (2560, 1440), ["3840 × 2160 (4K)"] = (3840, 2160), ["1440 × 1080 (4:3)"] = (1440, 1080), ["1024 × 768 (4:3)"] = (1024, 768), ["1080 × 1920 (vertical)"] = (1080, 1920) };
        r.Combo("Size", sizes.Keys, () => sizes.FirstOrDefault(s => s.Value == (x.W, x.H)).Key ?? "", v => { (x.W, x.H) = sizes[v]; Done(); Resized?.Invoke(); }); r.Combo("Encoder", ExportSettings.Encoders, () => x.Encoder, v => { x.Encoder = v; Done(); }); r.Num("Quality", () => x.Quality, v => { x.Quality = (int)v; Done(); }, 1, 10, 35, "", null, true); r.Note("Lower = better picture, larger file. 18 is a good start."); r.Combo("Background effect", Renderer.BgFxNames, () => x.BackgroundFx, v => { x.BackgroundFx = v; Done(); }); r.Check("Even out loudness between themes", () => x.EvenLoudness, v => { x.EvenLoudness = v; Done(); }); r.Num("Videos at once", () => a.Parallel, v => { a.Parallel = (int)v; Done(); }, 1, 1, 3);
        r.Section("LaunchBox / BigBox"); r.Check("Copy finished videos into LaunchBox", () => a.SendToLaunchBox, v => { a.SendToLaunchBox = v; Done(); });
        if (_s.Doc != null) { r.Live(() => { var e = _s.Doc!.Entry; if (_s.Lb == null) return "Reading the LaunchBox library, or no LaunchBox folder is set."; var t = _s.TargetFor(e); if (t != null) return $"{e.Name}  →  {t.Title}  ({t.Platform})"; int n = _s.Lb.Match(e.Name, Path.GetFileNameWithoutExtension(e.Video)).Count; return n > 1 ? $"{n} LaunchBox games match \"{e.Name}\". Choose the right one." : $"No LaunchBox game matches \"{e.Name}\". Choose one."; }); r.Buttons(T.Btn("Choose game…", () => { if (_s.Lb != null && Dialogs.PickGame(_w, _s.Lb, _s.Doc!.Entry.Name) is { } t) { a.Targets[_s.Doc.Entry.Key] = t; Done(); } })); }
        r.Combo("If one exists", AppSettings.ExistsModes, () => a.IfExists, v => { a.IfExists = v; Done(); }); r.Note("Replaced videos are moved to \"Replaced videos\" in the export folder.");
        r.Section("HyperSpin 2", a.SendToHs2); r.Check("Copy finished videos into HyperSpin 2", () => a.SendToHs2, v => { a.SendToHs2 = v; Done(); }); string md = Path.Combine(a.HyperSpin2, "Media"); var sys = a.HyperSpin2 != "" && Directory.Exists(md) ? Directory.GetDirectories(md).Select(d => Path.GetFileName(d)!).Where(n => n is not "Default" and not "Collections").ToList() : new(); r.Combo("System", sys, () => a.Hs2System, v => { a.Hs2System = v; Done(); }); r.Refresh();
    }
    public event Action? Resized;
}
