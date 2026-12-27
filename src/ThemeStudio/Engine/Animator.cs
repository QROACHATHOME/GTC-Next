namespace ThemeStudio.Engine;

/// <summary>Everything the renderer needs to draw one layer at one instant.</summary>
public class LayerState
{
    public bool Visible = true;
    public double X, Y, SX = 1, SY = 1, Rot, RotX, RotY, SkewX, SkewY, Opacity = 1;
    public double Blur, Pixelate, Flag, Ripple, RgbSplit, Glow, Hue;   // 0 = off
    public string Wipe = ""; public double WipeP = 1;                  // reveal shape and 0..1 progress
    public double PivotX = 0.5, PivotY = 0.5;
}

public static class Animator
{
    public const double DW = 1024, DH = 768;
    const double Tau = Math.PI * 2;

    // HyperSpin 1 types first, then the HyperSpin 2 (HyperTheme) presets.
    public static readonly string[] EnterTypes = {
        "none","ease","fade","bounce","elastic","elastic bounce","grow","grow bounce","grow blur","grow x","grow y","grow center shrink",
        "zoom out","pixelate","pixelate zoom out","blur","flip","flag","pump","tv","tv zoom out","sweep left","sweep right","strobe",
        "stripes","stripes 2","chase","scroll","pendulum","arc grow","arc shrink","bounce around 3d","bounce random","rain","rain float",
        "bounce drop","slide pixelate","reveal left","reveal right","reveal top","reveal bottom","reveal circle","swing","jump","settle","wave",
        "perspective flip","perspective pinch","rgb split","spin in" };
    public static readonly string[] StartTypes = { "none", "left", "right", "top", "bottom", "center", "screen center", "top left", "top right", "bottom left", "bottom right" };
    public static readonly string[] RestTypes = {
        "none","hover","hover horizontal","hover vertical","rock","rock fast","shake","squeeze","pulse","pulse fast","heartbeat","spin","spin slow","spin fast",
        "fly","float 3d","flag","ripple","pendulum","swing","wobble","jump","orbit","strobe","glow pulse","rgb glitch","color cycle","sway x","breathe" };
    public static readonly string[] ExitTypes = { "none", "fade", "shrink", "zoom in", "slide left", "slide right", "slide top", "slide bottom", "blur", "pixelate", "flip", "tv", "spin out" };
    public static readonly string[] KeyProps = { "X", "Y", "Scale", "ScaleX", "ScaleY", "Rotation", "RotX", "RotY", "SkewX", "SkewY", "Opacity", "Blur", "Pixelate", "Glow", "Hue" };

    public static double Base(Layer l, string p) => p switch
    {
        "X" => l.X, "Y" => l.Y, "Scale" => l.Scale, "ScaleX" => l.ScaleX, "ScaleY" => l.ScaleY, "Rotation" => l.Rotation,
        "RotX" => l.RotX, "RotY" => l.RotY, "SkewX" => l.SkewX, "SkewY" => l.SkewY, "Opacity" => l.Opacity, _ => 0
    };
    public static double Value(Layer l, string p, double t)
    {
        if (!l.Keys.TryGetValue(p, out var k) || k.Count == 0) return Base(l, p);
        if (t <= k[0].T) return k[0].V;
        for (int i = 1; i < k.Count; i++)
            if (t < k[i].T)
            {
                var a = k[i - 1]; var b = k[i];
                return a.V + (b.V - a.V) * Easing.Apply(a.Ease, (t - a.T) / Math.Max(1e-6, b.T - a.T));
            }
        return k[^1].V;
    }

    static double Smooth(double p) => p * p * (3 - 2 * p);
    static double Cos(double p) => (1 - Math.Cos(Math.PI * p)) / 2;
    static double BackOut(double p, double s) { double q = p - 1; return 1 + (s + 1) * q * q * q + s * q * q; }

    /// <summary>The "boing" curve tuned in the AHK exporter (overshoot scaled to 25%).</summary>
    static double ElasticBounce(double q)
    {
        const double os = 0.25; double p1 = 1 + 2 * os, p2 = 1 + .5 * os, p3 = 1 + .25 * os;
        static double Seg(double q, double t0, double len, double a, double b) => a + (b - a) * Cos((q - t0) / len);
        return q < .6 ? Seg(q, 0, .6, 0, p1) : q < .7 ? Seg(q, .6, .1, p1, 1) : q < .85 ? Seg(q, .7, .15, 1, p2)
             : q < .93 ? Seg(q, .85, .08, p2, 1) : q < .98 ? Seg(q, .93, .05, 1, p3) : Seg(q, .98, .02, p3, 1);
    }
    public static double Hash(int n, int k) { uint h = (uint)(n * 374761393 + k * 668265263); h = (h ^ (h >> 13)) * 1274126177; h ^= h >> 16; return h / 4294967296.0; }

    static double MotionTime(Project p, Layer l) =>
        l.Time / Math.Max(.1, p.MotionSpeed) * (l.Enter == "elastic bounce" ? 1.6 : 1);
    /// <summary>When the entrance is finished and the resting motion takes over.</summary>
    public static double SettleTime(Project p, Layer l) => l.Delay + Math.Max(MotionTime(p, l), 0);

    public static LayerState Eval(Project prj, Layer l, double t, double w, double h, double duration)
    {
        var s = new LayerState { PivotX = l.AnchorX, PivotY = l.AnchorY };
        if (!l.Visible) { s.Visible = false; return s; }
        double V(string n) => Value(l, n, t);
        double sc = V("Scale");
        s.X = V("X"); s.Y = V("Y"); s.SX = sc * V("ScaleX"); s.SY = sc * V("ScaleY");
        s.Rot = V("Rotation"); s.RotX = V("RotX"); s.RotY = V("RotY"); s.SkewX = V("SkewX"); s.SkewY = V("SkewY");
        s.Opacity = V("Opacity"); s.Blur = V("Blur"); s.Pixelate = V("Pixelate"); s.Glow = V("Glow"); s.Hue = V("Hue");
        double gone = l.Exit != "none" ? Math.Min(duration, l.ExitAt + l.ExitTime) : duration;
        if (l.FadeIn > 0) s.Opacity *= Math.Clamp((t - l.Delay) / l.FadeIn, 0, 1);
        if (l.FadeOut > 0) s.Opacity *= Math.Clamp((gone - t) / l.FadeOut, 0, 1);
        if (l.Kind == LayerKind.Background) return s;
        if (t < l.Delay) { s.Visible = false; return s; }

        double bw = Math.Abs(w * s.SX), bh = Math.Abs(h * s.SY);
        if (l.Kind != LayerKind.Particles) Enter(prj, l, t, s, bw, bh);
        else if (l.Enter == "fade" && l.Time > 0) s.Opacity *= Math.Clamp((t - l.Delay) / l.Time, 0, 1);
        double settle = SettleTime(prj, l);
        if (t > settle && l.Rest != "none") Rest(l, t - settle, s);
        if (l.Exit != "none" && t >= l.ExitAt) Exit(l, t, s, bw, bh);
        s.Opacity = Math.Clamp(s.Opacity, 0, 1);
        return s;
    }

    static void Enter(Project prj, Layer l, double t, LayerState s, double w, double h)
    {
        if (l.Time <= 0 || l.Enter is "rain" or "rain float") return;   // rain clones are drawn by the renderer
        double u = t - l.Delay, T = l.Time;
        double raw = Math.Clamp(u / MotionTime(prj, l), 0, 1), sm = Smooth(raw);
        double fade = Math.Clamp(u / Math.Max(.05, T * prj.FadeLength), 0, 1);
        string e = l.Enter;
        double p = e switch
        {
            "ease" => Cos(sm),
            "bounce" or "grow bounce" => BackOut(sm, .6),
            "elastic" => Easing.Apply("Elastic.Out", raw),
            "elastic bounce" => ElasticBounce(sm),
            "bounce drop" => Easing.Apply("Bounce.Out", raw),
            "settle" => Easing.Apply("Power4.Out", raw),
            _ => sm
        };
        if (l.EnterEase != "") { p = Easing.Apply(l.EnterEase, raw); }

        // travel from the start side; the target is the layer's own position
        double fx = s.X, fy = s.Y; string st = l.Start;
        if (st.Contains("left")) fx = -w / 2; if (st.Contains("right")) fx = DW + w / 2;
        if (st.Contains("top")) fy = -h / 2; if (st.Contains("bottom")) fy = DH + h / 2;
        if (st == "screen center") { fx = DW / 2; fy = DH / 2; }
        double tx = s.X, ty = s.Y;
        s.X = fx + (tx - fx) * p; s.Y = fy + (ty - fy) * p;

        s.Rot -= l.SpinZ * (1 - sm); s.RotX -= l.SpinX * (1 - sm); s.RotY -= l.SpinY * (1 - sm);

        void Mul(double k) { s.SX *= k; s.SY *= k; }
        double grow = Math.Max(raw, .02), inv = 1 - raw;
        double decay = Math.Exp(-4 * raw) * (1 - raw);
        switch (e)
        {
            case "fade": s.Opacity *= fade; break;
            case "zoom out": s.Opacity *= fade; Mul(4 - 3 * raw); break;
            case "pixelate zoom out": s.Opacity *= fade; Mul(4 - 3 * raw); s.Pixelate += 40 * inv; break;
            case "tv zoom out": Tv(s, raw); Mul(1 + 2 * inv); break;
            case "grow": Mul(grow); if (l.Kind != LayerKind.Video) s.Opacity *= fade; break;
            case "grow bounce": Mul(Math.Min(1.2, grow + .18 * Math.Sin(Math.PI * raw))); if (l.Kind != LayerKind.Video) s.Opacity *= fade; break;
            case "grow blur": Mul(grow); s.Blur += 14 * inv; s.Opacity *= fade; break;
            case "grow x": s.SX *= Math.Max(.01, p); break;
            case "grow y": s.SY *= Math.Max(.01, p); break;
            case "grow center shrink": Mul(raw < .6 ? Math.Max(.02, 1.5 * Cos(raw / .6)) : 1.5 - .5 * Cos((raw - .6) / .4)); break;
            case "blur": s.Blur += 12 * (1 - Math.Clamp(u / T, 0, 1)); s.Opacity *= Math.Min(1, u / T * 3); break;
            case "pixelate": s.Pixelate += 48 * (1 - Math.Clamp(u / T, 0, 1)); s.Opacity *= Math.Min(1, u / T * 4); break;
            case "slide pixelate": s.Pixelate += 36 * inv; break;
            case "flip": s.RotY += 360 * (1 - sm); break;
            case "perspective flip": s.RotX += 90 * (1 - Easing.Apply("Back.Out", raw)); s.Opacity *= Math.Min(1, raw * 4); break;
            case "perspective pinch": s.RotY += 70 * (1 - sm); Mul(.6 + .4 * sm); s.Opacity *= Math.Min(1, raw * 3); break;
            case "flag": s.Flag += Math.Clamp(1.2 * (1 - Math.Clamp(u / T - .4, 0, .6) / .6), 0, 1); s.Opacity *= Math.Min(1, raw * 4); break;
            case "wave": s.Ripple += inv; s.Opacity *= Math.Min(1, raw * 3); break;
            case "pump": Mul(raw < .34 ? .02 + 1.08 * Cos(raw / .34) : 1 + .1 * (1 - (raw - .34) / .66) * Math.Cos((raw - .34) / .66 * Tau * 2.5)); break;
            case "tv": Tv(s, raw); break;
            case "sweep left": s.Wipe = "right"; s.WipeP = sm; break;     // edge travels right-to-left
            case "sweep right": s.Wipe = "left"; s.WipeP = sm; break;
            case "reveal left": s.Wipe = "left"; s.WipeP = sm; break;
            case "reveal right": s.Wipe = "right"; s.WipeP = sm; break;
            case "reveal top": s.Wipe = "top"; s.WipeP = sm; break;
            case "reveal bottom": s.Wipe = "bottom"; s.WipeP = sm; break;
            case "reveal circle": s.Wipe = "circle"; s.WipeP = sm; break;
            case "stripes": s.Wipe = "stripes"; s.WipeP = sm; break;
            case "stripes 2": s.Wipe = "stripes2"; s.WipeP = sm; break;
            case "chase": s.Wipe = "chase"; s.WipeP = sm; break;
            case "scroll": if (l.Start == "none") s.X = DW + w / 2 + (tx - DW - w / 2) * raw; break;
            case "strobe": if (raw < 1) s.Opacity *= (int)(u * 12) % 2 == 0 ? 1 : .08; break;
            case "pendulum": s.PivotY = 0; s.Rot += 55 * decay * 2 * Math.Cos(raw * Tau * 2.5); s.Opacity *= Math.Min(1, raw * 5); break;
            case "swing": s.PivotY = 0; s.RotX += 80 * decay * 1.2 * Math.Cos(raw * Tau * 2.5); s.Opacity *= Math.Min(1, raw * 5); break;
            case "arc grow": case "arc shrink":
                {
                    if (l.Start == "none") { s.X = tx - 380 * (1 - sm); }
                    s.Y -= 220 * Math.Sin(Math.PI * sm) * (1 - .15 * sm);
                    Mul(e == "arc grow" ? Math.Max(.03, sm) : 3 - 2 * sm); s.Opacity *= Math.Min(1, raw * 4); break;
                }
            case "bounce around 3d":
                s.X = tx + 330 * Math.Sin(raw * Tau * 1.5) * inv; s.Y = ty - 240 * Math.Abs(Math.Sin(raw * Math.PI * 4)) * inv;
                s.RotY += 540 * (1 - sm); Mul(.4 + .6 * sm); break;
            case "bounce random":
                {
                    int n = 5; double f = raw * n; int i = Math.Min(n - 1, (int)f); double k = Cos(f - i);
                    int seed = l.Id.GetHashCodeStable();
                    double Px(int j) => j >= n ? tx : 100 + 824 * Hash(seed + j, 1); double Py(int j) => j >= n ? ty : 80 + 600 * Hash(seed + j, 2);
                    s.X = Px(i) + (Px(i + 1) - Px(i)) * k; s.Y = Py(i) + (Py(i + 1) - Py(i)) * k; break;
                }
            case "jump": s.Y -= 160 * Math.Abs(Math.Sin(raw * Math.PI * 3)) * inv; s.SY *= 1 - .12 * Math.Abs(Math.Cos(raw * Math.PI * 3)) * inv; break;
            case "rgb split": s.RgbSplit += 22 * inv * (1 + .5 * Math.Sin(u * 40)); s.Opacity *= Math.Min(1, raw * 4); break;
            case "spin in": s.Rot += 720 * (1 - sm); Mul(grow); break;
        }
    }
    static void Tv(LayerState s, double raw)
    {
        if (raw < .45) { s.SX *= Math.Max(.02, Cos(raw / .45)); s.SY *= .012; s.Glow += 1; }
        else { double k = Cos((raw - .45) / .55); s.SY *= .012 + .988 * k; s.Glow += 1 - k; }
    }

    static void Rest(Layer l, double u, LayerState s)
    {
        double a = l.RestAmount * Math.Min(1, u / .6);      // ease in, so there is no jump when the entrance ends
        double v = u * l.RestSpeed;
        double S(double period, double ph = 0) => Math.Sin(Tau * v / period + ph);
        double C(double period, double ph = 0) => Math.Cos(Tau * v / period + ph);
        void Mul(double k) { s.SX *= k; s.SY *= k; }
        double Hx() => 6.4 * (S(2.4) + .55 * S(2.4 * .73, 1.2) + .25 * S(2.4 * .37, 2.1));
        double Hy() => 8.5 * (C(2.4) + .5 * C(2.4 * .81, .7) + .2 * C(2.4 * .43, 1.9));
        switch (l.Rest)
        {
            case "hover": s.X += a * Hx(); s.Y += a * Hy(); break;
            case "hover horizontal": s.X += a * Hx(); break;
            case "hover vertical": s.Y += a * Hy(); break;
            case "sway x": s.X += a * 40 * S(4); break;
            case "rock": s.Rot += a * 7 * S(1.35); break;
            case "rock fast": s.Rot += a * 7 * S(.6); break;
            case "shake": s.X += a * 4 * (Hash((int)(v * 30), 1) - .5) * 2; s.Y += a * 4 * (Hash((int)(v * 30), 2) - .5) * 2; break;
            case "squeeze": s.SX *= 1 + a * .015 * S(1.9); s.SY *= 1 - a * .015 * S(1.9); break;
            case "breathe": Mul(1 + a * .02 * S(4)); break;
            case "pulse": Mul(1 + a * .035 * (1 - C(1.2)) / 2 * 2); break;
            case "pulse fast": Mul(1 + a * .035 * (1 - C(.5)) / 2 * 2); break;
            case "heartbeat": { double b = v % 1.1; Mul(1 + a * .08 * (Math.Exp(-Math.Pow((b - .1) / .06, 2)) + .6 * Math.Exp(-Math.Pow((b - .32) / .07, 2)))); break; }
            case "spin": s.Rot += 90 * v * Math.Sign(l.RestAmount); break;
            case "spin slow": s.Rot += 30 * v * Math.Sign(l.RestAmount); break;
            case "spin fast": s.Rot += 300 * v * Math.Sign(l.RestAmount); break;
            case "fly": s.X += a * 60 * S(6); s.Y += a * 30 * S(3, .5); s.Rot += a * 4 * C(6); break;
            case "float 3d": s.RotY += a * 18 * S(5); s.RotX += a * 8 * S(3.7, 1); break;
            case "flag": s.Flag += a * .6; break;
            case "ripple": s.Ripple += a * .3; break;
            case "pendulum": s.PivotY = 0; s.Rot += a * 9 * S(2.2); break;
            case "swing": s.PivotY = 0; s.RotX += a * 20 * S(2.2); break;
            case "wobble": s.Rot += a * 3 * S(1.1); s.SkewX += a * 4 * S(.8, 1); break;
            case "jump": s.Y -= a * 26 * Math.Abs(S(1.4)); break;
            case "orbit": s.X += a * 30 * S(5); s.Y += a * 30 * (1 - C(5)); break;
            case "strobe": s.Opacity *= (int)(v * 6) % 2 == 0 ? 1 : 1 - .85 * Math.Min(1, a); break;
            case "glow pulse": s.Glow += a * (1 - C(2)) / 2; break;
            case "rgb glitch": { double g = v % 2.3; if (g < .28) { s.RgbSplit += a * 12 * (Hash((int)(v * 24), 3) + .3); s.X += a * 6 * (Hash((int)(v * 24), 4) - .5); } break; }
            case "color cycle": s.Hue += 60 * v * l.RestAmount; break;
        }
    }

    static void Exit(Layer l, double t, LayerState s, double w, double h)
    {
        double p = l.ExitTime <= 0 ? 1 : Math.Clamp((t - l.ExitAt) / l.ExitTime, 0, 1), q = p * p;
        void Mul(double k) { s.SX *= k; s.SY *= k; }
        switch (l.Exit)
        {
            case "fade": s.Opacity *= 1 - p; break;
            case "shrink": Mul(Math.Max(.001, 1 - q)); break;
            case "zoom in": Mul(1 + 3 * q); s.Opacity *= 1 - p; break;
            case "slide left": s.X += (-w / 2 - 20 - s.X) * q; break;
            case "slide right": s.X += (DW + w / 2 + 20 - s.X) * q; break;
            case "slide top": s.Y += (-h / 2 - 20 - s.Y) * q; break;
            case "slide bottom": s.Y += (DH + h / 2 + 20 - s.Y) * q; break;
            case "blur": s.Blur += 20 * p; s.Opacity *= 1 - p; break;
            case "pixelate": s.Pixelate += 48 * p; s.Opacity *= 1 - q; break;
            case "flip": s.RotY += 90 * q; break;
            case "tv": Tv(s, 1 - p); break;
            case "spin out": s.Rot += 540 * q; Mul(Math.Max(.001, 1 - q)); break;
        }
        if (p >= 1) s.Visible = false;
    }
    static int GetHashCodeStable(this string s) { int h = 17; foreach (var c in s) h = unchecked(h * 31 + c); return h & 0xFFFFFF; }
}
