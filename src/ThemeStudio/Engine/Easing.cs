using System.Globalization;

namespace ThemeStudio.Engine;

public static class Easing
{
    static readonly string[] Families = { "Power1", "Power2", "Power3", "Power4", "Sine", "Expo", "Circ", "Back", "Elastic", "Bounce" };
    public static readonly string[] Names =
        new[] { "Linear", "Hold", "Steps" }.Concat(Families.SelectMany(f => new[] { f + ".In", f + ".Out", f + ".InOut" })).ToArray();

    /// <summary>name is one of Names, or "bezier(x1,y1,x2,y2)" for a custom curve.</summary>
    public static double Apply(string name, double p)
    {
        p = Math.Clamp(p, 0, 1);
        if (name.StartsWith("bezier", StringComparison.OrdinalIgnoreCase)) return Bezier(name, p);
        switch (name) { case "" or "Linear": return p; case "Hold": return p < 1 ? 0 : 1; case "Steps": return p >= 1 ? 1 : Math.Floor(p * 6) / 6; }
        int dot = name.IndexOf('.'); if (dot < 0) return p;
        string fam = name[..dot], mode = name[(dot + 1)..];
        return mode switch
        {
            "In" => 1 - Out(fam, 1 - p),
            "Out" => Out(fam, p),
            _ => p < 0.5 ? (1 - Out(fam, 1 - 2 * p)) / 2 : 0.5 + Out(fam, 2 * p - 1) / 2
        };
    }
    static double Out(string f, double p)
    {
        double q = 1 - p;
        switch (f)
        {
            case "Power1": return 1 - q * q;
            case "Power2": return 1 - q * q * q;
            case "Power3": return 1 - q * q * q * q;
            case "Power4": return 1 - q * q * q * q * q;
            case "Sine": return Math.Sin(p * Math.PI / 2);
            case "Expo": return p >= 1 ? 1 : 1 - Math.Pow(2, -10 * p);
            case "Circ": return Math.Sqrt(Math.Max(0, 1 - q * q));
            case "Back": return 1 - q * q * (2.70158 * q - 1.70158);
            case "Elastic": return p <= 0 ? 0 : p >= 1 ? 1 : Math.Pow(2, -10 * p) * Math.Sin((p * 10 - 0.75) * 2 * Math.PI / 3) + 1;
            case "Bounce":
                const double n = 7.5625, d = 2.75;
                if (p < 1 / d) return n * p * p;
                if (p < 2 / d) { p -= 1.5 / d; return n * p * p + .75; }
                if (p < 2.5 / d) { p -= 2.25 / d; return n * p * p + .9375; }
                p -= 2.625 / d; return n * p * p + .984375;
        }
        return p;
    }
    static double Bezier(string s, double x)
    {
        int a = s.IndexOf('('), b = s.IndexOf(')');
        if (a < 0 || b < a) return x;
        var v = s[(a + 1)..b].Split(',').Select(o => double.TryParse(o, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0).ToArray();
        if (v.Length != 4) return x;
        double x1 = Math.Clamp(v[0], 0, 1), x2 = Math.Clamp(v[2], 0, 1), lo = 0, hi = 1, u = x;
        static double B(double p1, double p2, double t) { double q = 1 - t; return 3 * q * q * t * p1 + 3 * q * t * t * p2 + t * t * t; }
        for (int i = 0; i < 30; i++) { u = (lo + hi) / 2; if (B(x1, x2, u) < x) lo = u; else hi = u; }
        return B(v[1], v[3], u);
    }
}
