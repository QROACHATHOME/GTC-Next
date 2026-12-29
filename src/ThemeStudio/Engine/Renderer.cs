using System.IO;
using SkiaSharp;

namespace ThemeStudio.Engine;

public class VideoFrame { public byte[] Data = Array.Empty<byte>(); public int W, H; public long Version; }
public interface IVideoProvider { VideoFrame? Get(Layer l, double mediaTime); }

/// <summary>Draws a project at any time t. Preview and export both use this class. Single-threaded.</summary>
public sealed class Renderer : IDisposable
{
    sealed class Asset : IDisposable
    {
        public List<SKImage> Frames = new(); public double[] Ends = Array.Empty<double>(); public DateTime Stamp; public FramePlayer? Player;
        public void Dispose() { foreach (var f in Frames) f.Dispose(); Frames.Clear(); Player?.Dispose(); }
    }
    /// <summary>Decodes the frames of an animated picture. Each frame builds on the one before it, so going forward is quick.</summary>
    sealed class FramePlayer : IDisposable
    {
        readonly SKCodec _c; readonly SKBitmap _b; readonly SKImageInfo _i; readonly GRContext? _g; readonly SKCodecFrameInfo[] _f; int _at = -1, _shown = -1; SKImage? _img;
        public FramePlayer(SKCodec c, GRContext? g) { _c = c; _g = g; _i = new(c.Info.Width, c.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul); _b = new(_i); _f = c.FrameCount > 1 ? c.FrameInfo : Array.Empty<SKCodecFrameInfo>(); }
        void Decode(int i)
        {
            if (_f.Length == 0) { _c.GetPixels(_i, _b.GetPixels(), SKCodecOptions.Default); return; } if (i == _at) return;
            for (int k = i > _at && _at >= 0 ? _at + 1 : 0; k <= i; k++)
            {
                int need = _f[k].RequiredFrame; bool have = need >= 0 && need == k - 1 && _at == k - 1; if (!have) _b.Erase(SKColors.Transparent);
                // frames that only lead up to the wanted one can be skipped when nothing later needs them
                if (k < i && _f[k + 1].RequiredFrame != k) { _at = k; continue; }
                _c.GetPixels(_i, _b.GetPixels(), have ? new SKCodecOptions(k, k - 1) : new SKCodecOptions(k)); _at = k;
            }
        }
        public SKImage Take(int i) { Decode(i); var raw = SKImage.FromPixelCopy(_i, _b.GetPixels(), _i.RowBytes); var tex = _g != null ? raw.ToTextureImage(_g, true) : null; if (tex != null) { raw.Dispose(); return tex; } return raw; }
        public SKImage Show(int i) { if (_shown == i && _img != null) return _img; _img?.Dispose(); _img = null; _img = Take(i); _shown = i; return _img; }
        public void Dispose() { _img?.Dispose(); _b.Dispose(); _c.Dispose(); }
    }
    readonly Dictionary<string, Asset?> _assets = new();
    readonly Dictionary<string, (long ver, SKImage img)> _video = new();
    readonly Dictionary<string, List<SKImage>> _sprites = new();
    readonly GlContext? _gl;
    readonly GRContext? _gr;
    SKSurface? _surface; int _sw, _sh;
    public bool Gpu => _gr != null;

    public Renderer(bool gpu = true) { if (gpu) { _gl = GlContext.TryCreate(); _gr = _gl?.Gr; } }

    static readonly SKSamplingOptions Cubic = new(SKCubicResampler.Mitchell), Mips = new(SKFilterMode.Linear, SKMipmapMode.Linear), Lin = new(SKFilterMode.Linear);
    static SKSamplingOptions Sampling(double scale) => scale >= 1.02 ? Cubic : Mips;

    SKSurface NewSurface(int w, int h)
    {
        var info = new SKImageInfo(w, h, SKColorType.Rgba8888, SKAlphaType.Premul);
        return (_gr != null ? SKSurface.Create(_gr, true, info) : SKSurface.Create(info)) ?? throw new InvalidOperationException($"Could not create a {w}x{h} drawing surface.");
    }

    /// <summary>Renders into a caller-supplied top-down BGRA buffer.</summary>
    public void Render(Project p, double t, double duration, int w, int h, IVideoProvider? video, IntPtr dst, int stride)
    {
        if (_surface == null || _sw != w || _sh != h) { _surface?.Dispose(); _surface = NewSurface(w, h); _sw = w; _sh = h; }
        var cv = _surface.Canvas; cv.ResetMatrix(); cv.Clear(SKColors.Black);
        double sx = w / Animator.DW, sy = h / Animator.DH, ox = 0, oy = 0;
        if (p.LayoutMode == "fit") { sx = sy = Math.Min(sx, sy); ox = (w - sx * Animator.DW) / 2; oy = (h - sy * Animator.DH) / 2; }
        foreach (var l in p.Layers) DrawLayer(cv, p, l, t, duration, sx, sy, ox, oy, w, h, video);
        if (p.FadeOut > 0 && t > duration - p.FadeOut)
            cv.DrawColor(SKColors.Black.WithAlpha((byte)(255 * Math.Clamp((t - duration + p.FadeOut) / p.FadeOut, 0, 1))), SKBlendMode.SrcOver);
        cv.Flush(); _gr?.Flush();
        if (!_surface.ReadPixels(new SKImageInfo(w, h, SKColorType.Bgra8888, SKAlphaType.Premul), dst, stride, 0, 0)) throw new InvalidOperationException("Reading the frame back from the GPU failed.");
    }

    // ------------------------------------------------------------------ assets
    Asset? Load(string path)
    {
        if (string.IsNullOrEmpty(path)) return null;
        DateTime stamp = File.Exists(path) ? File.GetLastWriteTimeUtc(path) : default;
        if (_assets.TryGetValue(path, out var a) && (a?.Stamp ?? default) == stamp) return a;
        a?.Dispose(); a = null;
        if (stamp != default)
            try
            {
                // read into memory, so the file can still be renamed or replaced
                var codec = SKCodec.Create(new MemoryStream(File.ReadAllBytes(path)));
                if (codec != null)
                {
                    a = new Asset { Stamp = stamp }; int n = Math.Max(1, codec.FrameCount); if (n > 1) a.Ends = ImageInfo.FrameEnds(codec);
                    var play = new FramePlayer(codec, _gr);
                    if (n > 1 && (long)n * codec.Info.Width * codec.Info.Height * 4 > KeepAll) a.Player = play;   // long or large: one frame at a time
                    else using (play) for (int i = 0; i < n; i++) a.Frames.Add(play.Take(i));
                }
            }
            catch (Exception) { a?.Dispose(); a = null; }
        return _assets[path] = a;
    }
    const long KeepAll = 256L << 20;
    SKImage? Still(string path, double t, bool loop = true)
    {
        var a = Load(path); if (a == null) return null; if (a.Ends.Length < 2) return a.Frames.Count > 0 ? a.Frames[0] : null;
        double end = a.Ends[^1], m = loop ? Math.Max(0, t) % end : Math.Clamp(t, 0, end); int i = Array.FindIndex(a.Ends, e => m < e); if (i < 0) i = a.Ends.Length - 1;
        return a.Player != null ? a.Player.Show(i) : a.Frames[i];
    }
    List<SKImage> Sprites(ParticleSettings p, double t)
    {
        if (p.Files.Count > 0)
        {
            var l = p.Files.Select(f => Still(f, t)).OfType<SKImage>().ToList();
            if (l.Count > 0) return l;
        }
        if (_sprites.TryGetValue(p.Sprite, out var s)) return s;
        var img = Particles.MakeSprite(p.Sprite); var tex = _gr != null ? img.ToTextureImage(_gr, true) : null;
        return _sprites[p.Sprite] = new() { tex ?? img };
    }

    static SKBlendMode Blend(string b) => b switch
    {
        "Add" => SKBlendMode.Plus, "Multiply" => SKBlendMode.Multiply, "Screen" => SKBlendMode.Screen, "Overlay" => SKBlendMode.Overlay,
        "Lighten" => SKBlendMode.Lighten, "Darken" => SKBlendMode.Darken, "Difference" => SKBlendMode.Difference, _ => SKBlendMode.SrcOver
    };
    public static readonly string[] BlendNames = { "Normal", "Add", "Screen", "Multiply", "Overlay", "Lighten", "Darken", "Difference" };
    static SKColor Col(string s) => SKColor.TryParse(s, out var c) ? c : SKColors.White;

    // ------------------------------------------------------------------ layers
    void DrawLayer(SKCanvas cv, Project prj, Layer l, double t, double duration, double sx, double sy, double ox, double oy, int cw, int ch, IVideoProvider? video)
    {
        if (!l.Visible) return;
        if (l.Kind == LayerKind.Particles)
        {
            if (l.Particles == null) return;
            var ps = Animator.Eval(prj, l, t, 0, 0, duration);
            if (ps.Visible) Particles.Draw(cv, l.Particles, Sprites(l.Particles, (t - l.Delay) * l.GifSpeed), ps, t - l.Delay, sx, sy, ox, oy, Blend(l.Blend));
            return;
        }

        // ---- content and natural size (design units) ----
        SKImage? img = null; SKRect src = default; bool text = l.Kind == LayerKind.Text;
        bool isVideo = l.Kind == LayerKind.Video || (l.Kind == LayerKind.Background && Media.FFmpeg.IsVideo(l.Source));
        if (isVideo) img = VideoImage(l, t, video);
        else if (!text)
        {
            if (l.Frames.Count > 0) { int i = (int)Math.Floor(Math.Max(0, t - l.Delay) * l.FrameRate); img = Still(l.Frames[l.Loop ? i % l.Frames.Count : Math.Min(i, l.Frames.Count - 1)], 0); }
            else img = Still(l.Source, (t - l.Delay) * l.GifSpeed, l.Loop);
            if (img == null) return;
        }
        double natW = img?.Width ?? 400, natH = img?.Height ?? 300;
        if (img != null) src = new SKRect(0, 0, img.Width, img.Height);
        if (!isVideo && img != null && l.SheetCols * l.SheetRows > 1)
        {
            int n = l.SheetCols * l.SheetRows, i = (int)(Math.Max(0, t - l.Delay) * l.FrameRate); i = l.Loop ? i % n : Math.Min(i, n - 1);
            natW /= l.SheetCols; natH /= l.SheetRows;
            src = SKRect.Create((float)(i % l.SheetCols * natW), (float)(i / l.SheetCols * natH), (float)natW, (float)natH);
        }
        SKFont? font = null; string[] lines = Array.Empty<string>();
        if (text)
        {
            var face = SKTypeface.FromFamilyName(l.Font, l.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, l.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright);
            font = new SKFont(face, (float)l.FontSize) { Subpixel = true, Edging = SKFontEdging.Antialias };
            lines = l.Text.Replace("\r", "").Split('\n');
            natW = Math.Max(4, lines.Max(s => LineWidth(font, s, l.LetterSpacing)) + l.TextOutlineSize * 2); natH = lines.Length * l.FontSize * 1.25 + l.TextOutlineSize * 2;
        }
        double w = l.W > 0 ? l.W : natW, h = l.H > 0 ? l.H : natH;
        if (l.Kind == LayerKind.Background) { w = cw / sx; h = ch / sy; }

        var s = Animator.Eval(prj, l, t, w, h, duration);
        if (!s.Visible || s.Opacity <= .002) { font?.Dispose(); return; }
        if (l.Kind == LayerKind.Background) { s.X = Animator.DW / 2 + (s.X - 512); s.Y = Animator.DH / 2 + (s.Y - 384); BackgroundFx(prj, l, s, t); }

        if (l.Enter is "rain" or "rain float" && img != null) { DrawRain(cv, l, img, src, s, t, duration, sx, sy, ox, oy, w, h); font?.Dispose(); return; }

        // ---- filters: the layer's own, then those driven by animation ----
        var fx = l.Filters.Where(f => f.On).ToList();
        void Fx(string type, double a, double b = 1) { if (a > .001) fx.Add(new FilterFx { Type = type, Amount = a, B = b, C = type == "Bloom" ? 10 : 0 }); }
        if (l.Kind == LayerKind.Background) foreach (var f in BgFilters(prj.BackgroundFx, t)) fx.Add(f);
        Fx("Pixelate", s.Pixelate); Fx("RGB Split", s.RgbSplit); Fx("Flag", s.Flag); Fx("Ripple", s.Ripple); Fx("Blur", s.Blur);
        if (s.Glow > .001) fx.Add(new FilterFx { Type = "Bloom", Amount = s.Glow * 1.5, B = .15, C = 10 });
        if (Math.Abs(s.Hue) > .01) fx.Add(new FilterFx { Type = "Hue", Amount = s.Hue });

        // ---- content is drawn in output pixels around (0,0)..(pw,ph), then transformed ----
        float pw = (float)(w * sx), ph = (float)(h * sy), k = (float)((sx + sy) / 2);
        float edge = l.Borders.Count > 0 ? (float)l.Borders.Max(b => b.Size) / 2 * k : 0;
        void Content(SKCanvas c)
        {
            float rad = (float)l.CornerRadius * k;
            foreach (var b in l.Borders.Where(b => b.Size > 0).OrderByDescending(b => b.Size))
            {
                using var bp = new SKPaint { Color = Col(b.Color), IsAntialias = true }; float o = (float)b.Size / 2 * k; // Flash strokes sit half outside the edge
                c.DrawRoundRect(-o, -o, pw + 2 * o, ph + 2 * o, rad > 0 ? rad + o : 0, rad > 0 ? rad + o : 0, bp);
            }
            if (l.OverlayBelow) Overlay(c);
            if (text) DrawText(c, l, font!, lines, pw, ph, natW, natH);
            else if (img != null)
            {
                SKRect sr = src, dr = new(0, 0, pw, ph); double sa = src.Width / src.Height, da = pw / ph;
                if (l.Fit == FitMode.Contain) { if (sa > da) { float nh = (float)(pw / sa); dr = SKRect.Create(0, (ph - nh) / 2, pw, nh); } else { float nw = (float)(ph * sa); dr = SKRect.Create((pw - nw) / 2, 0, nw, ph); } }
                else if (l.Fit == FitMode.Cover) { if (sa > da) { float nw = (float)(src.Height * da); sr = SKRect.Create(src.Left + (src.Width - nw) / 2, src.Top, nw, src.Height); } else { float nh = (float)(src.Width / da); sr = SKRect.Create(src.Left, src.Top + (src.Height - nh) / 2, src.Width, nh); } }
                if (l.Borders.Count > 0 && l.Fit == FitMode.Contain) using (var bk = new SKPaint { Color = SKColors.Black }) c.DrawRect(0, 0, pw, ph, bk);
                bool clip = rad > 0; if (clip) { c.Save(); using var rr = new SKRoundRect(new SKRect(0, 0, pw, ph), rad); c.ClipRoundRect(rr, SKClipOperation.Intersect, true); }
                using var ip = new SKPaint { IsAntialias = true };
                c.DrawImage(img, sr, dr, Sampling(dr.Width / sr.Width * Math.Max(Math.Abs(s.SX), .01)), ip);
                if (clip) c.Restore();
            }
            else if (isVideo) { using var bk = new SKPaint { Color = new SKColor(18, 18, 22) }; c.DrawRect(0, 0, pw, ph, bk); }
            if (!l.OverlayBelow) Overlay(c);
            if (l.Mask != "" && Still(l.Mask, t) is SKImage m)
            {
                using var mp = new SKPaint { BlendMode = l.MaskInvert ? SKBlendMode.DstOut : SKBlendMode.DstIn };
                if (l.MaskLuma) { using var lf = SKColorFilter.CreateLumaColor(); mp.ColorFilter = lf; c.DrawImage(m, new SKRect(0, 0, m.Width, m.Height), new SKRect(0, 0, pw, ph), Mips, mp); }
                else c.DrawImage(m, new SKRect(0, 0, m.Width, m.Height), new SKRect(0, 0, pw, ph), Mips, mp);
            }
        }
        void Overlay(SKCanvas c)
        {
            if (l.Overlay == "" || Still(l.Overlay, t) is not SKImage o) return;
            float ow = (float)(o.Width * sx), oh = (float)(o.Height * sy); using var ip = new SKPaint { IsAntialias = true };
            c.DrawImage(o, new SKRect(0, 0, o.Width, o.Height), SKRect.Create((float)(pw / 2 + l.OverlayX * sx - ow / 2), (float)(ph / 2 + l.OverlayY * sy - oh / 2), ow, oh), Sampling(sx), ip);
        }

        using var paint = new SKPaint { IsAntialias = true, BlendMode = Blend(l.Blend), Color = SKColors.White.WithAlpha((byte)Math.Round(s.Opacity * 255)) };
        SKColorFilter? tintF = null; var tc = Col(l.Tint);
        if (tc != SKColors.White) paint.ColorFilter = tintF = SKColorFilter.CreateBlendMode(tc.WithAlpha(255), SKBlendMode.Modulate);

        cv.Save();
        var mtx = Matrix(s, pw, ph, sx, sy, ox, oy, ch); cv.Concat(in mtx);
        if (s.Wipe != "" && s.WipeP < 1) Wipe(cv, s.Wipe, s.WipeP, pw, ph);

        bool plain = l.Borders.Count == 0 && l.Overlay == "" && l.Mask == "" && l.CornerRadius <= 0 && !text && l.Fit == FitMode.Stretch && img != null;
        if (fx.Count > 0)
        {
            // room for blur, waves and shadows beyond the picture's own edge
            float pad = Math.Min(260 * k, edge + 4 + (float)fx.Max(f => f.Type switch
            { "Blur" => f.Amount * 2.6, "Glow" => f.Amount * 1.6, "Shadow" => f.Amount * 1.6 + Math.Max(Math.Abs(f.B), Math.Abs(f.C)), "Outline" => f.Amount + 2, "Flag" => f.Amount * 20, "Ripple" => f.Amount * 12, "RGB Split" => f.Amount + 1, "Bloom" => f.C * 2.6, "Pixelate" => f.Amount, _ => 0 }) * k);
            if (l.Kind == LayerKind.Background) pad = 0;
            int fw = (int)Math.Ceiling(pw + 2 * pad), fh = (int)Math.Ceiling(ph + 2 * pad);
            if (fw is > 0 and < 8000 && fh is > 0 and < 8000)
            {
                var a = NewSurface(fw, fh); a.Canvas.Clear(); a.Canvas.Translate(pad, pad); Content(a.Canvas); var cur = a.Snapshot(); a.Dispose();
                foreach (var f in fx)
                {
                    using var b = NewSurface(fw, fh); b.Canvas.Clear(); Filters.Draw(b.Canvas, cur, f, t, k);
                    var next = b.Snapshot(); cur.Dispose(); cur = next;
                }
                cv.DrawImage(cur, -pad, -pad, Lin, paint); cur.Dispose();
            }
        }
        else if (plain) cv.DrawImage(img, src, new SKRect(0, 0, pw, ph), Sampling(pw / src.Width * Math.Max(Math.Abs(s.SX), .01)), paint);
        else
        {
            bool group = s.Opacity < 1 || l.Blend != "Normal" || tintF != null || l.Mask != "";
            if (group) cv.SaveLayer(paint);
            Content(cv);
            if (group) cv.Restore();
        }
        cv.Restore(); tintF?.Dispose(); font?.Dispose();
    }

    /// <summary>Layer pixels to screen pixels, with perspective for X/Y rotation. Rotation happens after the 4:3 to 16:9 stretch, so art never shears.</summary>
    public static SKMatrix Matrix(LayerState s, float pw, float ph, double sx, double sy, double ox, double oy, int ch)
    {
        double a = s.RotX * Math.PI / 180, b = s.RotY * Math.PI / 180, c = s.Rot * Math.PI / 180;
        double ca = Math.Cos(a), sa = Math.Sin(a), cb = Math.Cos(b), sb = Math.Sin(b), cc = Math.Cos(c), sc = Math.Sin(c), D = ch * 1.9;
        // R = Rz * Rx * Ry applied to (x, y, 0)
        double r00 = cc * cb - sc * sa * sb, r01 = -sc * ca, r10 = sc * cb + cc * sa * sb, r11 = cc * ca, r20 = -ca * sb, r21 = sa;
        var rot = new SKMatrix((float)r00, (float)r01, 0, (float)r10, (float)r11, 0, (float)(r20 / D), (float)(r21 / D), 1);
        double px = s.PivotX * pw, py = s.PivotY * ph;
        var pre = SKMatrix.CreateTranslation((float)-px, (float)-py)
            .PostConcat(SKMatrix.CreateScale((float)s.SX, (float)s.SY))
            .PostConcat(SKMatrix.CreateSkew((float)Math.Tan(s.SkewX * Math.PI / 180), (float)Math.Tan(s.SkewY * Math.PI / 180)))
            .PostConcat(rot);
        // the pivot stays where it is when the layer is at rest
        return pre.PostConcat(SKMatrix.CreateTranslation((float)(ox + s.X * sx + px - pw / 2), (float)(oy + s.Y * sy + py - ph / 2)));
    }

    static void Wipe(SKCanvas cv, string kind, double p, float w, float h)
    {
        using var path = new SKPath(); float q = (float)p, m = 40;
        switch (kind)
        {
            case "left": path.AddRect(new(-m, -m, -m + (w + 2 * m) * q, h + m)); break;
            case "right": path.AddRect(new(w + m - (w + 2 * m) * q, -m, w + m, h + m)); break;
            case "top": path.AddRect(new(-m, -m, w + m, -m + (h + 2 * m) * q)); break;
            case "bottom": path.AddRect(new(-m, h + m - (h + 2 * m) * q, w + m, h + m)); break;
            case "circle": path.AddCircle(w / 2, h / 2, (float)Math.Sqrt(w * w + h * h) / 2 * q); break;
            case "stripes": { int n = 14; float b = h / n; for (int i = 0; i < n; i++) path.AddRect(i % 2 == 0 ? new(0, i * b, w * q, (i + 1) * b + 1) : new(w - w * q, i * b, w, (i + 1) * b + 1)); break; }
            case "stripes2": { int n = 18; float b = w / n; for (int i = 0; i < n; i++) path.AddRect(SKRect.Create(i * b, 0, b * q + .5f, h)); break; }
            case "chase": { int n = 12; float b = w / n; for (int i = 0; i < n; i++) { float z = Math.Clamp(q * 2.2f - 1.2f * i / n, 0, 1); path.AddRect(SKRect.Create(i * b, 0, b + .5f, h * z)); } break; }
        }
        cv.ClipPath(path, SKClipOperation.Intersect, true);
    }

    public static double LineWidth(SKFont f, string s, double sp) => f.MeasureText(s) + Math.Max(0, s.Length - 1) * sp;
    static void DrawText(SKCanvas c, Layer l, SKFont font, string[] lines, float pw, float ph, double nw, double nh)
    {
        c.Save(); c.Scale((float)(pw / nw), (float)(ph / nh));
        using var fill = new SKPaint { Color = Col(l.Color), IsAntialias = true };
        using var line = new SKPaint { Color = Col(l.TextOutline), IsAntialias = true, IsStroke = true, StrokeWidth = (float)l.TextOutlineSize * 2, StrokeJoin = SKStrokeJoin.Round };
        for (int i = 0; i < lines.Length; i++)
        {
            float x = (float)((nw - LineWidth(font, lines[i], l.LetterSpacing)) / 2), y = (float)(l.TextOutlineSize + l.FontSize * (1 + i * 1.25));
            void D(SKPaint p)
            {
                if (l.LetterSpacing == 0) { c.DrawText(lines[i], x, y, SKTextAlign.Left, font, p); return; }
                float cx = x; foreach (var r in lines[i].EnumerateRunes()) { var g = r.ToString(); c.DrawText(g, cx, y, SKTextAlign.Left, font, p); cx += font.MeasureText(g) + (float)l.LetterSpacing; }
            }
            if (l.TextOutlineSize > 0) D(line);
            D(fill);
        }
        c.Restore();
    }

    SKImage? VideoImage(Layer l, double t, IVideoProvider? video)
    {
        double mt = t - l.MediaStart; if (video == null || mt < 0) return null;
        var f = video.Get(l, mt); if (f == null || f.W == 0) return null;
        if (_video.TryGetValue(l.Id, out var c)) { if (c.ver == f.Version) return c.img; c.img.Dispose(); }
        var info = new SKImageInfo(f.W, f.H, SKColorType.Bgra8888, SKAlphaType.Opaque);
        SKImage img; unsafe { fixed (byte* b = f.Data) img = SKImage.FromPixelCopy(info, (IntPtr)b, f.W * 4); }
        if (_gr != null && img.ToTextureImage(_gr, false) is SKImage tex) { img.Dispose(); img = tex; }
        _video[l.Id] = (f.Version, img); return img;
    }

    // ------------------------------------------------------------------ background effects (same list as the AHK exporter)
    public static readonly string[] BgFxNames = { "None", "Random", "Ken Burns (slow zoom)", "Blur Pulse", "Rotate Wobble", "Film Grain", "Vignette", "Color Pop" };
    static void BackgroundFx(Project p, Layer l, LayerState s, double t)
    {
        if (p.BackgroundFx.StartsWith("Ken")) { double z = 1.0 + .10 * (.5 - .5 * Math.Cos(t * Math.PI * 2 / 40)); s.SX *= z; s.SY *= z; }
        if (p.BackgroundFx == "Rotate Wobble") { s.SX *= 1.03; s.SY *= 1.03; s.Rot += .66 * Math.Sin(Math.PI * 2 * t / 10); }
    }
    static IEnumerable<FilterFx> BgFilters(string fx, double t) => fx switch
    {
        "Blur Pulse" => new[] { new FilterFx { Type = "Blur", Amount = 1.6 * (.5 + .5 * Math.Sin(Math.PI * 2 * t / 6)) } },
        "Film Grain" => new[] { new FilterFx { Type = "Film Grain", Amount = .3 } },
        "Vignette" => new[] { new FilterFx { Type = "Vignette", Amount = .8 } },
        "Color Pop" => new[] { new FilterFx { Type = "Adjustment", Amount = .015, B = .0575, C = .138 } },
        _ => Array.Empty<FilterFx>()
    };

    /// <summary>type="rain" / "rain float": falling copies of this one artwork, with the counts and sizes tuned in the AHK exporter.</summary>
    static void DrawRain(SKCanvas cv, Layer l, SKImage img, SKRect src, LayerState s, double t, double dur, double sx, double sy, double ox, double oy, double w, double h)
    {
        bool fl = l.Enter == "rain float"; int count = fl ? 22 : 28;
        double fade = fl ? .45 : .2, travel = fl ? Math.Max(4.8, l.Time * 1.55) : Math.Max(2.7, l.Time * .95), pad = fl ? 190 : 160;
        double clamp = Math.Min(1, Math.Min(.55 * Animator.DW / w, .55 * Animator.DH / h));
        using var paint = new SKPaint { IsAntialias = true, BlendMode = Blend(l.Blend) };
        for (int n = 1; n <= count; n++)
        {
            double A = (n * 37 + 11) % 100 / 100.0, B = (n * 53 + 29) % 100 / 100.0, C = (n * 71 + 47) % 100 / 100.0, D = (n * 89 + 61) % 100 / 100.0, X = (n * 97 + 13) % 100 / 100.0;
            double tt = travel + B * (fl ? 1.6 : .7), u = t - l.Delay - A * (fl ? .9 : .55) - (n - 1) * tt / count;
            if (u < 0) continue;
            int cycle = (int)(u / tt); u -= cycle * tt; X = (X + cycle * .381) % 1; double p = u / tt;
            double z = clamp * (fl ? .8 + .72 * C : .96 + .88 * C) * s.SX * (fl ? 1 + .05 * Math.Sin(6.283 * u / 2.35 + D * 3) : 1);
            double iw = w * z, ih = h * z, x = -iw / 2 - pad + X * (Animator.DW + 2 * pad + iw);
            x += fl ? (22 + 10 * C) * Math.Sin(6.283 * u / 3.1 + A * 2.6) + 10 * Math.Sin(6.283 * u / 1.72 + B * 2.9) : 5 * Math.Sin(6.283 * u / 1.15 + A * 2.1);
            double y = -ih / 2 - 40 + p * (Animator.DH + ih + 80);
            double rot = fl ? (10 + 8 * D) * Math.Sin(6.283 * u / 2.55 + C * 2.7) : (3 + 4 * D) * Math.Sin(6.283 * u / .95 + C * 2.7);
            double al = Math.Min(1, Math.Min(u / fade, (tt - u) / fade)) * s.Opacity;
            paint.Color = SKColors.White.WithAlpha((byte)(Math.Clamp(al, 0, 1) * 255));
            cv.Save(); cv.Translate((float)(ox + x * sx), (float)(oy + y * sy)); cv.RotateDegrees((float)rot);
            cv.DrawImage(img, src, SKRect.Create((float)(-iw * sx / 2), (float)(-ih * sy / 2), (float)(iw * sx), (float)(ih * sy)), Mips, paint); cv.Restore();
        }
    }

    public void Dispose()
    {
        foreach (var a in _assets.Values) a?.Dispose();
        foreach (var v in _video.Values) v.img.Dispose();
        foreach (var s in _sprites.Values) foreach (var i in s) i.Dispose();
        _surface?.Dispose(); _gl?.Dispose();
    }
}
