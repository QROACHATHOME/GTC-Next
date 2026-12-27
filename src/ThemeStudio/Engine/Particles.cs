using SkiaSharp;

namespace ThemeStudio.Engine;

/// <summary>
/// Closed-form particles: every particle's position is computed directly from the time, never stepped,
/// so scrubbing backwards, live preview and export always agree.
/// </summary>
public static class Particles
{
    public static readonly string[] Sprites = { "soft", "dot", "star", "spark", "square", "ring", "smoke", "snowflake", "streak", "bubble", "leaf", "heart" };

    public static readonly Dictionary<string, Func<ParticleSettings>> Presets = new()
    {
        ["Snow"] = () => new() { Sprite = "soft", Rate = 28, Width = 1150, Height = 10, LifeMin = 8, LifeMax = 12, SpeedMin = 70, SpeedMax = 120, AngleMin = 80, AngleMax = 100, SwayAmount = 24, SwayFreq = .25, SizeStartMin = .12, SizeStartMax = .4, Twinkle = .1 },
        ["Rain"] = () => new() { Sprite = "streak", Rate = 220, Limit = 900, Width = 1300, Height = 10, LifeMin = .9, LifeMax = 1.2, SpeedMin = 900, SpeedMax = 1150, AngleMin = 97, AngleMax = 99, AlignToMotion = true, SizeStartMin = .4, SizeStartMax = .8, FadeIn = .05, FadeOut = .1, ColorStart = "#BFD9FF", ColorEnd = "#BFD9FF" },
        ["Embers"] = () => new() { Sprite = "soft", Rate = 45, Width = 1050, Height = 30, LifeMin = 3, LifeMax = 6, SpeedMin = 60, SpeedMax = 170, AngleMin = 250, AngleMax = 290, Gravity = -20, SwayAmount = 26, SwayFreq = .5, SizeStartMin = .08, SizeStartMax = .3, SizeEnd = .2, ColorStart = "#FFD27A", ColorEnd = "#FF3A00", Twinkle = .5 },
        ["Sparkles"] = () => new() { Sprite = "star", Rate = 22, Width = 1000, Height = 740, LifeMin = .7, LifeMax = 1.6, SpeedMin = 0, SpeedMax = 12, AngleMin = 0, AngleMax = 360, SpinMin = -60, SpinMax = 60, SizeStartMin = .2, SizeStartMax = .7, FadeIn = .3, FadeOut = .5, Twinkle = .4 },
        ["Confetti"] = () => new() { Sprite = "square", Rate = 60, Width = 1100, Height = 10, LifeMin = 4, LifeMax = 6, SpeedMin = 120, SpeedMax = 240, AngleMin = 70, AngleMax = 110, SwayAmount = 34, SwayFreq = .8, SpinMin = -360, SpinMax = 360, SizeStartMin = .15, SizeStartMax = .35, ColorStart = "rainbow", ColorEnd = "rainbow" },
        ["Smoke"] = () => new() { Sprite = "smoke", Rate = 9, Width = 160, Height = 20, LifeMin = 3, LifeMax = 5, SpeedMin = 50, SpeedMax = 100, AngleMin = 255, AngleMax = 285, SpinMin = -25, SpinMax = 25, SizeStartMin = 1, SizeStartMax = 1.8, SizeEnd = 3, FadeIn = .6, FadeOut = 2, ColorStart = "#999999", ColorEnd = "#555555" },
        ["Bubbles"] = () => new() { Sprite = "bubble", Rate = 10, Width = 1000, Height = 10, LifeMin = 6, LifeMax = 9, SpeedMin = 70, SpeedMax = 140, AngleMin = 260, AngleMax = 280, SwayAmount = 18, SwayFreq = .6, SizeStartMin = .2, SizeStartMax = .8, FadeOut = .3 },
        ["Leaves"] = () => new() { Sprite = "leaf", Rate = 6, Width = 1300, Height = 10, LifeMin = 7, LifeMax = 11, SpeedMin = 70, SpeedMax = 130, AngleMin = 85, AngleMax = 120, SwayAmount = 60, SwayFreq = .3, SpinMin = -120, SpinMax = 120, SizeStartMin = .4, SizeStartMax = .9, ColorStart = "#E08A2C", ColorEnd = "#A8441A" },
        ["Fountain"] = () => new() { Sprite = "spark", Rate = 90, Width = 20, Height = 6, LifeMin = 1.5, LifeMax = 2.4, SpeedMin = 380, SpeedMax = 620, AngleMin = 250, AngleMax = 290, Gravity = 520, SizeStartMin = .15, SizeStartMax = .35, SizeEnd = .3, ColorStart = "#FFF1B0", ColorEnd = "#FF8A00" },
        ["Explosions"] = () => new() { Sprite = "spark", Rate = 0, Burst = 90, BurstEvery = 2.5, Prewarm = false, Width = 10, Height = 10, LifeMin = .7, LifeMax = 1.5, SpeedMin = 100, SpeedMax = 650, AngleMin = 0, AngleMax = 360, Drag = 2, Gravity = 160, SizeStartMin = .15, SizeStartMax = .45, SizeEnd = .1, FadeIn = 0, ColorStart = "#FFFFFF", ColorEnd = "#FF5A1E" },
        ["Warp stars"] = () => new() { Sprite = "streak", Rate = 110, Width = 60, Height = 60, Shape = "ring", LifeMin = 1, LifeMax = 1.8, SpeedMin = 300, SpeedMax = 800, AngleMin = 0, AngleMax = 360, Drag = -1, AlignToMotion = true, SizeStartMin = .1, SizeStartMax = .35, SizeEnd = 3, FadeIn = .4, FadeOut = .1 },
        ["Hearts"] = () => new() { Sprite = "heart", Rate = 8, Width = 900, Height = 10, LifeMin = 4, LifeMax = 6, SpeedMin = 80, SpeedMax = 140, AngleMin = 260, AngleMax = 280, SwayAmount = 26, SizeStartMin = .3, SizeStartMax = .8, ColorStart = "#FF4D7A", ColorEnd = "#FF9CB8" },
    };

    /// <summary>Where a preset belongs: rising ones at the bottom edge, falling ones at the top.</summary>
    public static double PresetY(string n) => n is "Embers" or "Bubbles" or "Hearts" ? 780 : n is "Snow" or "Rain" or "Confetti" or "Leaves" ? -20 : 384;
    static double Lerp(double a, double b, double t) => a + (b - a) * t;
    static SKColor Col(string s) => SKColor.TryParse(s, out var c) ? c : SKColors.White;

    /// <summary>Draws the system. sx/sy convert design units to output pixels; ox/oy is the layout offset.</summary>
    public static void Draw(SKCanvas cv, ParticleSettings p, IReadOnlyList<SKImage> sprites, LayerState s, double t, double sx, double sy, double ox, double oy, SKBlendMode blend, List<(double X, double Y, double Size, double Alpha, int Sprite)>? seen = null)
    {
        if ((sprites.Count == 0 && seen == null) || t < 0) return;
        double life = Math.Max(.05, Math.Max(p.LifeMin, p.LifeMax));
        using var paint = new SKPaint { BlendMode = blend, IsAntialias = true };
        bool rainbow = p.ColorStart == "rainbow"; SKColor c0 = Col(p.ColorStart), c1 = Col(p.ColorEnd);
        bool tint = rainbow || c0 != SKColors.White || c1 != SKColors.White;
        double k = (sx + sy) / 2; float unit = p.Files.Any(System.IO.File.Exists) ? 1 : .25f;

        void One(int id, double born)
        {
            double R(int n) => Animator.Hash(id * 7 + p.Seed * 1013, n);
            double L = Math.Max(.05, Lerp(p.LifeMin, p.LifeMax, R(1))), age = t - born;
            if (age < 0 || age >= L) return;
            double al = 1;
            if (p.FadeIn > 0) al = Math.Min(al, age / Math.Min(p.FadeIn, L / 2));
            if (p.FadeOut > 0) al = Math.Min(al, (L - age) / Math.Min(p.FadeOut, L / 2));
            if (p.Twinkle > 0) al *= 1 - p.Twinkle * (.5 + .5 * Math.Sin(age * (6 + 8 * R(9)) + R(10) * 6.28));
            al *= s.Opacity; if (al <= .003) return;

            double ex, ey, ang0 = R(3) * Math.PI * 2;
            if (p.Shape == "box") { ex = (R(2) - .5) * p.Width; ey = (R(3) - .5) * p.Height; }
            else { double r = p.Shape == "ring" ? 1 : Math.Sqrt(R(2)); ex = Math.Cos(ang0) * r * p.Width / 2; ey = Math.Sin(ang0) * r * p.Height / 2; }
            double dir = p.Shape == "ring" && Math.Abs(p.AngleMax - p.AngleMin) >= 359 ? ang0 : Lerp(p.AngleMin, p.AngleMax, R(4)) * Math.PI / 180;
            double sp = Lerp(p.SpeedMin, p.SpeedMax, R(5)), vx = Math.Cos(dir) * sp, vy = Math.Sin(dir) * sp;
            double dist = Math.Abs(p.Drag) < 1e-4 ? age : (1 - Math.Exp(-p.Drag * age)) / p.Drag;
            double x = ex + vx * dist + p.Wind * age * age / 2, y = ey + vy * dist + p.Gravity * age * age / 2;
            if (p.SwayAmount != 0) { double ph = R(6) * 6.28; x += p.SwayAmount * (Math.Sin(age * p.SwayFreq * 6.283 + ph) - Math.Sin(ph)); }

            double q = age / L, size = Lerp(p.SizeStartMin, p.SizeStartMax, R(7)) * Lerp(1, p.SizeEnd, q);
            double rot = Lerp(p.SpinMin, p.SpinMax, R(8)) * age + (p.SpinMin != 0 || p.SpinMax != 0 ? R(11) * 360 : 0);
            if (p.AlignToMotion) { double kd = Math.Exp(-p.Drag * age); rot = Math.Atan2(vy * kd + p.Gravity * age, vx * kd + p.Wind * age) * 180 / Math.PI; }
            if (seen != null) { double q0 = s.Rot * Math.PI / 180, X0 = x * s.SX, Y0 = y * s.SY; seen.Add((ox + (s.X + X0 * Math.Cos(q0) - Y0 * Math.Sin(q0)) * sx, oy + (s.Y + X0 * Math.Sin(q0) + Y0 * Math.Cos(q0)) * sy, size * k * Math.Abs(s.SX), al, Math.Min(Math.Max(1, p.Files.Count) - 1, (int)(R(12) * Math.Max(1, p.Files.Count))))); return; }
            var img = sprites[Math.Min(sprites.Count - 1, (int)(R(12) * sprites.Count))];

            if (tint)
            {
                SKColor c = rainbow ? SKColor.FromHsv((float)(R(13) * 360), 75, 100)
                    : new((byte)Lerp(c0.Red, c1.Red, q), (byte)Lerp(c0.Green, c1.Green, q), (byte)Lerp(c0.Blue, c1.Blue, q));
                paint.ColorFilter?.Dispose();
                paint.ColorFilter = SKColorFilter.CreateBlendMode(c, SKBlendMode.Modulate);
            }
            paint.Color = SKColors.White.WithAlpha((byte)(Math.Clamp(al, 0, 1) * 255));
            cv.Save();
            // emitter rotation and scale follow the layer
            double r0 = s.Rot * Math.PI / 180, X = x * s.SX, Y = y * s.SY;
            cv.Translate((float)(ox + (s.X + X * Math.Cos(r0) - Y * Math.Sin(r0)) * sx), (float)(oy + (s.Y + X * Math.Sin(r0) + Y * Math.Cos(r0)) * sy));
            cv.RotateDegrees((float)(rot + s.Rot));
            float z = (float)(size * k * Math.Abs(s.SX)) * unit; cv.Scale(z, z);
            cv.DrawImage(img, -img.Width / 2f, -img.Height / 2f, new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear), paint);
            cv.Restore();
        }

        double rate = Math.Min(p.Rate, p.Limit / life);
        if (rate > 0)
        {
            int i0 = (int)Math.Ceiling((t - life) * rate), i1 = (int)Math.Floor(t * rate);
            if (!p.Prewarm) i0 = Math.Max(0, i0);
            for (int i = i0; i <= i1; i++) One(i + 100000, i / rate);
        }
        if (p.Burst > 0)
        {
            int n = Math.Min(p.Burst, 2000);
            if (p.BurstEvery <= 0) for (int j = 0; j < n; j++) One(5000000 + j, 0);
            else for (int b = Math.Max(0, (int)Math.Ceiling((t - life) / p.BurstEvery)); b * p.BurstEvery <= t; b++)
                    for (int j = 0; j < n; j++) One(5000000 + b * 2003 + j, b * p.BurstEvery);
        }
        paint.ColorFilter?.Dispose();
    }

    /// <summary>White 64 px sprites, so the colour settings can tint them.</summary>
    public static SKImage MakeSprite(string name)
    {
        const int N = 64; const float C = 32;
        using var sf = SKSurface.Create(new SKImageInfo(N * 4, N * 4, SKColorType.Rgba8888, SKAlphaType.Premul));
        var cv = sf.Canvas; cv.Clear(); cv.Scale(4); // drawn at 4x so large particles stay smooth; a size of 1 is still 64 px
        using var p = new SKPaint { Color = SKColors.White, IsAntialias = true };
        void Radial(params (float pos, byte a)[] st)
        {
            using var g = SKShader.CreateRadialGradient(new(C, C), C, st.Select(x => SKColors.White.WithAlpha(x.a)).ToArray(), st.Select(x => x.pos).ToArray(), SKShaderTileMode.Clamp);
            p.Shader = g; cv.DrawRect(0, 0, N, N, p); p.Shader = null;
        }
        switch (name)
        {
            case "dot": cv.DrawCircle(C, C, 28, p); break;
            case "star":
            case "spark":
                {
                    Radial((0, 200), (.25f, 60), (1, 0));
                    using var path = new SKPath(); int pts = name == "star" ? 5 : 4; float inner = name == "star" ? 12 : 4;
                    for (int i = 0; i < pts * 2; i++) { double a = Math.PI * i / pts - Math.PI / 2; float r = i % 2 == 0 ? 30 : inner; var q = new SKPoint(C + (float)Math.Cos(a) * r, C + (float)Math.Sin(a) * r); if (i == 0) path.MoveTo(q); else path.LineTo(q); }
                    path.Close(); cv.DrawPath(path, p); break;
                }
            case "square": cv.DrawRect(10, 16, 44, 32, p); break;
            case "ring": p.IsStroke = true; p.StrokeWidth = 5; cv.DrawCircle(C, C, 26, p); break;
            case "bubble":
                Radial((0, 10), (.75f, 30), (.92f, 170), (1, 0)); cv.DrawOval(23, 20, 6, 4, p); break;
            case "smoke":
                for (int i = 0; i < 7; i++)
                {
                    float x = C + (float)(Animator.Hash(i, 1) - .5) * 26, y = C + (float)(Animator.Hash(i, 2) - .5) * 26, r = 14 + 6 * (float)Animator.Hash(i, 3);
                    using var g = SKShader.CreateRadialGradient(new(x, y), r, new[] { SKColors.White.WithAlpha(150), SKColors.White.WithAlpha(0) }, SKShaderTileMode.Clamp); p.Shader = g; cv.DrawCircle(x, y, r, p);
                }
                p.Shader = null; break;
            case "snowflake":
                p.IsStroke = true; p.StrokeWidth = 3.5f; p.StrokeCap = SKStrokeCap.Round;
                for (int i = 0; i < 6; i++) { cv.Save(); cv.RotateDegrees(i * 60, C, C); cv.DrawLine(C, C, C, 4, p); cv.DrawLine(C, 14, C - 7, 7, p); cv.DrawLine(C, 14, C + 7, 7, p); cv.Restore(); }
                break;
            case "streak":
                using (var g = SKShader.CreateLinearGradient(new(0, C), new(N, C), new[] { SKColors.White.WithAlpha(0), SKColors.White }, SKShaderTileMode.Clamp)) { p.Shader = g; cv.DrawRoundRect(0, C - 1.8f, N, 3.6f, 1.8f, 1.8f, p); }
                break;
            case "leaf":
                using (var path = new SKPath()) { path.MoveTo(4, C); path.QuadTo(C, 2, 60, C); path.QuadTo(C, 62, 4, C); cv.DrawPath(path, p); }
                p.Color = new SKColor(150, 150, 150); p.IsStroke = true; p.StrokeWidth = 2; cv.DrawLine(4, C, 56, C, p); break;
            case "heart":
                using (var path = new SKPath()) { path.MoveTo(C, 58); path.CubicTo(-14, 26, 14, -4, C, 18); path.CubicTo(50, -4, 78, 26, C, 58); cv.DrawPath(path, p); }
                break;
            default: Radial((0, 255), (.3f, 180), (1, 0)); break;
        }
        return sf.Snapshot();
    }
}
