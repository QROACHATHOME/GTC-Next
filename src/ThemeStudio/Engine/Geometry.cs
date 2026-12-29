using System.Collections.Concurrent;
using System.IO;
using SkiaSharp;

namespace ThemeStudio.Engine;

/// <summary>Size of a picture and where its visible pixels are. HyperSpin art is mostly full-canvas PNGs with a lot of empty space.</summary>
public class ImageInfo
{
    public int W, H, Frames = 1; public double Length; public SKRect Opaque; public double Coverage; public string MainColor = "#000000"; byte[] _a = Array.Empty<byte>(); int _mw, _mh;
    static readonly ConcurrentDictionary<string, ImageInfo?> _c = new();
    public static ImageInfo? Get(string path) => path == "" || !File.Exists(path) ? null : _c.GetOrAdd(path + "|" + File.GetLastWriteTimeUtc(path).Ticks, _ => { try { return Read(path); } catch { return null; } });
    /// <summary>When each frame ends, in seconds. Like web browsers, frames without a usable time last a tenth of a second.</summary>
    public static double[] FrameEnds(SKCodec c) { double end = 0; return c.FrameInfo.Select(f => end += (f.Duration <= 10 ? 100 : f.Duration) / 1000.0).ToArray(); }
    static ImageInfo? Read(string path)
    {
        using var codec = SKCodec.Create(path); if (codec == null) return null;
        var i = new ImageInfo { W = codec.Info.Width, H = codec.Info.Height }; if (codec.FrameCount > 1) { i.Frames = codec.FrameCount; i.Length = FrameEnds(codec)[^1]; } using var full = SKBitmap.Decode(path); if (full == null) return null; if (i.Frames > 1) AddFrames(codec, full);
        double k = Math.Min(1, 256.0 / Math.Max(i.W, i.H)); i._mw = Math.Max(1, (int)(i.W * k)); i._mh = Math.Max(1, (int)(i.H * k));
        using var s = full.Resize(new SKImageInfo(i._mw, i._mh, SKColorType.Rgba8888, SKAlphaType.Unpremul), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        i._a = new byte[i._mw * i._mh]; int x0 = i._mw, y0 = i._mh, x1 = -1, y1 = -1, n = 0; double r = 0, g = 0, b = 0, wt = 0;
        for (int y = 0; y < i._mh; y++) for (int x = 0; x < i._mw; x++)
            {
                var c = s.GetPixel(x, y); i._a[y * i._mw + x] = c.Alpha; if (c.Alpha < 24) continue;
                n++; x0 = Math.Min(x0, x); x1 = Math.Max(x1, x); y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
                c.ToHsv(out _, out var sat, out var val); double q = .05 + sat * val / 10000; r += c.Red * q; g += c.Green * q; b += c.Blue * q; wt += q;
            }
        i.Coverage = n / (double)(i._mw * i._mh); i.Opaque = x1 < 0 ? new(0, 0, i.W, i.H) : new((float)(x0 / k), (float)(y0 / k), (float)Math.Min(i.W, (x1 + 1) / k), (float)Math.Min(i.H, (y1 + 1) / k));
        if (wt > 0) i.MainColor = new SKColor((byte)(r / wt), (byte)(g / wt), (byte)(b / wt)).ToString().Replace("#ff", "#").ToUpperInvariant();
        return i;
    }
    /// <summary>Adds what a few later frames show, so the visible area is not just that of the first one.</summary>
    static void AddFrames(SKCodec codec, SKBitmap full)
    {
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Rgba8888, SKAlphaType.Premul); int n = codec.FrameCount, last = 0; using var cv = new SKCanvas(full); using var b = new SKBitmap(info); using var under = new SKPaint { BlendMode = SKBlendMode.DstOver };
        for (int k = 1; k <= 6; k++) { int f = k * (n - 1) / 6; if (f == last) continue; last = f; b.Erase(SKColors.Transparent); if (codec.GetPixels(info, b.GetPixels(), new SKCodecOptions(f)) == SKCodecResult.Success) cv.DrawBitmap(b, 0, 0, under); }
    }
    /// <summary>u, v in 0..1</summary>
    public bool Solid(double u, double v) => u is >= 0 and < 1 && v is >= 0 and < 1 && _a[(int)(v * _mh) * _mw + (int)(u * _mw)] > 40;
}

/// <summary>Where a layer really is on screen at a given time, using the renderer's own transform.</summary>
public static class Geometry
{
    public static (double w, double h) Size(Layer l)
    {
        double w = 400, h = 300;
        switch (l.Kind)
        {
            case LayerKind.Background: return (Animator.DW, Animator.DH);
            case LayerKind.Particles: return (l.Particles?.Width ?? 0, l.Particles?.Height ?? 0);
            case LayerKind.Text:
                using (var f = new SKFont(SKTypeface.FromFamilyName(l.Font, l.Bold ? SKFontStyleWeight.Bold : SKFontStyleWeight.Normal, SKFontStyleWidth.Normal, l.Italic ? SKFontStyleSlant.Italic : SKFontStyleSlant.Upright), (float)l.FontSize))
                { var ln = l.Text.Replace("\r", "").Split('\n'); w = Math.Max(4, ln.Max(s => Renderer.LineWidth(f, s, l.LetterSpacing)) + l.TextOutlineSize * 2); h = ln.Length * l.FontSize * 1.25 + l.TextOutlineSize * 2; }
                break;
            case LayerKind.Video: var v = Media.FFmpeg.Probe(l.Source); if (v.W > 0) (w, h) = (v.W, v.H); break;
            default: if (ImageInfo.Get(l.Frames.Count > 0 ? l.Frames[0] : l.Source) is { } i) (w, h) = ((double)i.W / l.SheetCols, (double)i.H / l.SheetRows); break;
        }
        return (l.W > 0 ? l.W : w, l.H > 0 ? l.H : h);
    }
    /// <summary>Visible part of the layer as 0..1 of its own box.</summary>
    public static SKRect Opaque(Layer l)
    {
        if (l.Kind == LayerKind.Image && l.Frames.Count == 0 && l.SheetCols * l.SheetRows == 1 && ImageInfo.Get(l.Source) is { } i) return new(i.Opaque.Left / i.W, i.Opaque.Top / i.H, i.Opaque.Right / i.W, i.Opaque.Bottom / i.H);
        return new(0, 0, 1, 1);
    }
    public static (SKMatrix m, float pw, float ph, LayerState s) Transform(Project p, Layer l, double t, double dur, double cw, double ch)
    {
        double sx = cw / Animator.DW, sy = ch / Animator.DH, ox = 0, oy = 0; if (p.LayoutMode == "fit") { sx = sy = Math.Min(sx, sy); ox = (cw - sx * Animator.DW) / 2; oy = (ch - sy * Animator.DH) / 2; }
        var (w, h) = Size(l); if (l.Kind == LayerKind.Background) { w = cw / sx; h = ch / sy; }
        var s = Animator.Eval(p, l, t, w, h, dur); float pw = (float)(w * sx), ph = (float)(h * sy);
        return (Renderer.Matrix(s, pw, ph, sx, sy, ox, oy, (int)ch), pw, ph, s);
    }
    /// <summary>Corners of the visible pixels on a cw x ch screen.</summary>
    public static (SKPoint[] pts, LayerState s) Corners(Project p, Layer l, double t, double dur, double cw, double ch)
    {
        var (m, pw, ph, s) = Transform(p, l, t, dur, cw, ch); var o = Opaque(l);
        return (m.MapPoints(new SKPoint[] { new(o.Left * pw, o.Top * ph), new(o.Right * pw, o.Top * ph), new(o.Right * pw, o.Bottom * ph), new(o.Left * pw, o.Bottom * ph) }), s);
    }
    public static bool Hit(Project p, Layer l, double t, double dur, double cw, double ch, double x, double y)
    {
        var (m, pw, ph, s) = Transform(p, l, t, dur, cw, ch); if (!s.Visible || s.Opacity < .05 || !m.TryInvert(out var inv)) return false;
        var q = inv.MapPoint((float)x, (float)y); double u = q.X / pw, v = q.Y / ph; if (u is < 0 or >= 1 || v is < 0 or >= 1) return false;
        return l.Kind != LayerKind.Image || l.Frames.Count > 0 || l.SheetCols * l.SheetRows > 1 || (ImageInfo.Get(l.Source)?.Solid(u, v) ?? true);
    }
}
