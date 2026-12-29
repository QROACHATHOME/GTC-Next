using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ThemeStudio.Engine;
using ThemeStudio.Media;

namespace ThemeStudio.Services;

public class ThemeEntry
{
    public string Name = "", Folder = "", Zip = "", Video = "";
    public string Key => Zip != "" ? Zip : Folder;
    public string ProjectFile => Zip != "" ? Path.ChangeExtension(Zip, ".themestudio.json") : Path.Combine(Folder, "ThemeStudio.json");
}

public static class HyperSpin
{
    static readonly string[] Img = { ".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp" };
    static readonly string[] VideoNames = { "video.mp4", "theme.mp4", "video.flv" };

    /// <summary>Finds theme folders, and HyperSpin 1 theme zips that do not already have an unpacked folder.</summary>
    public static List<ThemeEntry> Scan(string root)
    {
        var l = new List<ThemeEntry>(); if (!Directory.Exists(root)) return l; root = Path.GetFullPath(root);
        void Try(string d) { if (File.Exists(Path.Combine(d, "Theme.xml")) || File.Exists(Path.Combine(d, "ThemeStudio.json"))) l.Add(new() { Name = Path.GetFileName(d), Folder = d, Video = FindVideo(d, Path.GetFileName(d)) }); }
        Try(root);
        foreach (var d in SafeDirs(root)) Try(d);
        var have = l.Select(t => t.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var z in Directory.EnumerateFiles(root, "*.zip"))
        {
            var n = Path.GetFileNameWithoutExtension(z); if (have.Contains(n)) continue;
            try { using var a = ZipFile.OpenRead(z); if (!a.Entries.Any(e => e.Name.Equals("Theme.xml", StringComparison.OrdinalIgnoreCase))) continue; } catch { continue; }
            // HyperSpin 1 keeps videos in Media\<system>\Video beside Media\<system>\Themes
            string v = ""; foreach (var dir in new[] { root, Path.Combine(root, "..", "Video") }) foreach (var x in new[] { ".mp4", ".flv" }) { var f = Path.GetFullPath(Path.Combine(dir, n + x)); if (v == "" && File.Exists(f)) v = f; }
            l.Add(new() { Name = n, Zip = z, Video = v });
        }
        return l.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
    static IEnumerable<string> SafeDirs(string r) { try { return Directory.GetDirectories(r); } catch { return Array.Empty<string>(); } }

    static string FindVideo(string dir, string name)
    {
        var files = Directory.GetFiles(dir).Where(FFmpeg.IsVideo).Where(f => !Regex.IsMatch(Path.GetFileName(f), @"^(artwork\d+|background|bg)(\.backup\d*)?\.", RegexOptions.IgnoreCase)).OrderBy(f => f).ToList();
        return files.FirstOrDefault(f => VideoNames.Contains(Path.GetFileName(f).ToLowerInvariant()))
            ?? files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(name, StringComparison.OrdinalIgnoreCase)) ?? files.FirstOrDefault() ?? "";
    }
    public static string Unzip(string zip)
    {
        var fi = new FileInfo(zip); var dir = Path.Combine(AppSettings.Dir, "unpacked", Path.GetFileNameWithoutExtension(zip) + "_" + fi.LastWriteTimeUtc.Ticks.ToString("x"));
        if (Directory.Exists(dir)) return dir;
        Directory.CreateDirectory(dir);
        using var a = ZipFile.OpenRead(zip);
        foreach (var e in a.Entries.Where(e => e.Name != "")) e.ExtractToFile(Path.Combine(dir, Path.GetFileName(e.Name)), true);
        return dir;
    }

    public static Project Open(ThemeEntry t) => File.Exists(t.ProjectFile) ? Project.Load(t.ProjectFile) : Import(t, out _);

    static double Num(XElement? e, string n, double def = 0)
    {
        var s = Attr(e, n); var m = Regex.Match(s, @"-?\d*\.?\d+"); return m.Success ? double.Parse(m.Value, CultureInfo.InvariantCulture) : def;
    }
    static string Attr(XElement? e, string n) => e?.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(n, StringComparison.OrdinalIgnoreCase))?.Value.Trim() ?? "";
    static (double, double)? Pair(XElement e, string n)
    {
        var m = Regex.Matches(Attr(e, n), @"-?\d*\.?\d+").Select(x => double.Parse(x.Value, CultureInfo.InvariantCulture)).ToArray();
        return m.Length == 0 ? null : (m[0], m.Length > 1 ? m[1] : m[0]);
    }
    static string Color(string s)
    {
        uint v = s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? Convert.ToUInt32(s[2..], 16) : s.StartsWith('#') ? Convert.ToUInt32(s[1..], 16) : uint.TryParse(s, out var d) ? d : 0;
        return "#" + (v & 0xFFFFFF).ToString("X6");
    }
    static bool True(string s) => s.ToLowerInvariant() is "true" or "1" or "yes" or "on";

    public static Project Import(ThemeEntry t, out List<string> notesOut)
    {
        var notes = notesOut = new List<string>(); string dir = t.Zip != "" ? Unzip(t.Zip) : t.Folder; var p = new Project { Name = t.Name };
        XElement root;
        try { root = XDocument.Load(Path.Combine(dir, "Theme.xml")).Root!; }
        catch (System.Xml.XmlException ex)
        {
            // hand-edited themes often contain stray '&' or repeated attributes
            notes.Add("Theme.xml has an error (" + ex.Message + "); repaired while loading.");
            var txt = Regex.Replace(File.ReadAllText(Path.Combine(dir, "Theme.xml")), @"&(?!\w+;|#\d+;)", "&amp;");
            txt = Regex.Replace(txt, @"<(\w+)([^<>]*?)(/?)>", m =>
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                var at = Regex.Matches(m.Groups[2].Value, @"([\w:]+)\s*=\s*(""[^""]*""|'[^']*')").Where(a => seen.Add(a.Groups[1].Value)).Select(a => $"{a.Groups[1].Value}={a.Groups[2].Value}");
                return $"<{m.Groups[1].Value} {string.Join(" ", at)}{m.Groups[3].Value}>";
            });
            root = XDocument.Parse(txt).Root!;
        }
        XElement? El(string n) => root.DescendantsAndSelf().FirstOrDefault(e => e.Name.LocalName.Equals(n, StringComparison.OrdinalIgnoreCase));
        var files = Directory.GetFiles(dir);
        string Find(string stem, bool video = true) => files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(stem, StringComparison.OrdinalIgnoreCase) && (video && FFmpeg.IsVideo(f)))
            ?? files.FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Equals(stem, StringComparison.OrdinalIgnoreCase) && Img.Contains(Path.GetExtension(f).ToLowerInvariant())) ?? "";
        bool Swf(string stem) => files.Any(f => Path.GetFileName(f).Equals(stem + ".swf", StringComparison.OrdinalIgnoreCase));

        string bg = Find("background"); if (bg == "") bg = Find("bg");
        if (bg != "") p.Layers.Add(new() { Name = "Background", Kind = LayerKind.Background, Source = bg });
        else notes.Add(Swf("background") ? "Background.swf is Flash and cannot be played; add a PNG or MP4 background." : "No background image.");

        void Anim(Layer l, XElement e)
        {
            l.X = Num(e, "x", 512); l.Y = Num(e, "y", 384); l.Delay = Num(e, "delay"); l.Time = Num(e, "time", 1);
            string ty = Attr(e, "type").ToLowerInvariant(), st = Attr(e, "start").ToLowerInvariant(), rs = Attr(e, "rest").ToLowerInvariant();
            if (rs == "squeeza") rs = "squeeze";
            if (ty == "") ty = "none"; if (st == "") st = "none"; if (rs == "") rs = "none";
            if (!Animator.EnterTypes.Contains(ty)) { notes.Add($"{l.Name}: unknown animation \"{ty}\", using ease."); ty = "ease"; }
            if (!Animator.StartTypes.Contains(st)) { notes.Add($"{l.Name}: unknown start \"{st}\"."); st = "none"; }
            if (!Animator.RestTypes.Contains(rs)) { notes.Add($"{l.Name}: unknown rest \"{rs}\"."); rs = "none"; }
            l.Enter = ty; l.Start = st; l.Rest = rs;
            // "r" is where the turn ends: r=5 leaves a tilt, r=-1080 spins three times on the way in
            l.SpinZ = Num(e, "r"); l.Rotation = l.SpinZ % 360; l.SpinX = Num(e, "rx"); l.RotX = l.SpinX % 360; l.SpinY = Num(e, "ry"); l.RotY = l.SpinY % 360;
        }
        var arts = new Dictionary<int, Layer>();
        // HyperSpin 1 itself stops at a few, but any number is read
        var numbers = files.Select(f => Path.GetFileNameWithoutExtension(f)).Concat(root.DescendantsAndSelf().Select(e => e.Name.LocalName)).Select(n => Regex.Match(n, @"^artwork([1-9]\d{0,3})$", RegexOptions.IgnoreCase)).Where(m => m.Success).Select(m => int.Parse(m.Groups[1].Value)).Distinct().Order().ToList();
        foreach (int i in numbers)
        {
            var e = El("artwork" + i); string f = Find("artwork" + i);
            if (e == null) { if (f != "") notes.Add($"Artwork{i} has a picture but no entry in Theme.xml; not shown."); continue; }
            if (f == "") { if (Swf("artwork" + i)) notes.Add($"Artwork{i}.swf is Flash and cannot be played; convert it to PNG."); continue; }
            var l = new Layer { Name = "Artwork " + i, Kind = FFmpeg.IsVideo(f) ? LayerKind.Video : LayerKind.Image, Source = f, Muted = true };
            Anim(l, e); arts[i] = l;
        }
        Layer? vid = null; var ve = El("video"); if (t.Video == "" && t.Zip != "") t.Video = new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Where(f => FFmpeg.IsVideo(f.Name)).OrderByDescending(f => f.Length).FirstOrDefault()?.FullName ?? "";
        if (ve != null)
        {
            vid = new Layer { Name = "Video", Kind = LayerKind.Video, Source = t.Video, W = Num(ve, "w", 400), H = Num(ve, "h", 300) }; Anim(vid, ve);
            if (t.Video == "") notes.Add("No gameplay video found for this theme.");
            for (int i = 1; i <= 3; i++) { string n = i == 1 ? "" : i.ToString(); double z = Num(ve, "bsize" + n); if (z > 0) vid.Borders.Add(new() { Size = z, Color = Color(Attr(ve, "bcolor" + n)) }); }
            if (Attr(ve, "bshape").Equals("round", StringComparison.OrdinalIgnoreCase)) vid.CornerRadius = 10;
            if (Attr(ve, "forceaspect").Equals("none", StringComparison.OrdinalIgnoreCase)) vid.Fit = FitMode.Contain;
            string ov = Find("video", false); if (ov != "") { vid.Overlay = ov; vid.OverlayBelow = True(Attr(ve, "overlaybelow")); vid.OverlayX = Num(ve, "overlayoffsetx"); vid.OverlayY = Num(ve, "overlayoffsety"); }
        }
        else notes.Add("Theme.xml has no video entry.");
        bool below = !(Attr(ve, "below").ToLowerInvariant() is "false" or "0" or "no");
        if (vid != null && below) p.Layers.Add(vid);
        foreach (var (i, l) in arts.OrderBy(a => a.Key)) { if (i == 3 && vid != null && !below) p.Layers.Add(vid); p.Layers.Add(l); }
        if (vid != null && !p.Layers.Contains(vid)) p.Layers.Add(vid);

        var pe = El("particle");
        if (pe != null && True(Attr(pe, "onoff"))) AddParticles(p, pe, new[] { Find("particle", false), Find("sprite", false) }.FirstOrDefault(s => s != "") ?? "", Swf("particle"), notes);
        return p;
    }

    static void AddParticles(Project p, XElement e, string sprite, bool swf, List<string> notes)
    {
        double life = Math.Max(.5, Num(e, "lifespan", 4000) / 1000); var sp = Pair(e, "speed") ?? (30, 60); var an = Pair(e, "angle") ?? (250, 290);
        var sz = Pair(e, "startScale") ?? Pair(e, "scale") ?? (.5, 1); var rot = Pair(e, "rotate") ?? (0, 0);
        double fade = Num(e, "fade") / 1000, rate = Math.Max(Num(e, "ppm", 60) / 60, 12 / life);  // never fewer than about a dozen on screen
        var s = new ParticleSettings
        {
            Sprite = "star", Rate = rate, Width = Math.Max(1, Num(e, "width", 1024)), Height = Math.Max(1, Num(e, "height", 1)),
            LifeMin = life * .85, LifeMax = life * 1.15, SpeedMin = Math.Min(sp.Item1, sp.Item2), SpeedMax = Math.Max(sp.Item1, sp.Item2), AngleMin = Math.Min(an.Item1, an.Item2), AngleMax = Math.Max(an.Item1, an.Item2),
            Gravity = Num(e, "gravity"), SwayAmount = Num(e, "xOscillate"), SizeStartMin = Math.Min(sz.Item1, sz.Item2), SizeStartMax = Math.Max(sz.Item1, sz.Item2),
            SpinMin = rot.Item1 * 30, SpinMax = rot.Item2 * 30, FadeIn = fade > 0 ? Math.Min(fade, life / 3) : .25, FadeOut = fade > 0 ? Math.Min(fade, life / 3) : .7
        };
        if (Attr(e, "movement").Equals("false", StringComparison.OrdinalIgnoreCase)) s.SpeedMin = s.SpeedMax = 0;
        if (sprite != "") s.Files.Add(sprite); else notes.Add(swf ? "Particle.swf is Flash; using a built-in star sprite instead." : "No particle picture found; using a built-in star sprite.");
        var bm = Attr(e, "blendmode").ToLowerInvariant();
        var l = new Layer { Name = "Particles", Kind = LayerKind.Particles, X = Num(e, "x", 512), Y = Num(e, "y", 0), Particles = s, Time = 0, Blend = bm is "add" or "screen" or "multiply" or "overlay" ? char.ToUpper(bm[0]) + bm[1..] : "Normal" };
        int at = p.Layers.FindIndex(x => x.Name.Replace(" ", "").Equals(Attr(e, "depth"), StringComparison.OrdinalIgnoreCase));
        if (at < 0) p.Layers.Add(l); else p.Layers.Insert(True(Attr(e, "particlesontop")) ? at + 1 : at, l);
    }

    /// <summary>Writes timing, position and animation back to Theme.xml (a copy of the original is kept once as Theme.xml.bak).</summary>
    public static List<string> WriteXml(ThemeEntry t, Project p)
    {
        if (t.Zip != "") throw new InvalidOperationException("This theme is a zip file. Unpack it to a folder to change its Theme.xml.");
        string f = Path.Combine(t.Folder, "Theme.xml"); var doc = XDocument.Load(f, LoadOptions.PreserveWhitespace); var lost = new List<string>();
        foreach (var l in p.Layers)
        {
            string tag = l.Name.Replace(" ", "").ToLowerInvariant(); var e = doc.Descendants().FirstOrDefault(x => x.Name.LocalName.Equals(tag, StringComparison.OrdinalIgnoreCase));
            if (e == null || !(tag == "video" || tag.StartsWith("artwork"))) { if (l.Kind != LayerKind.Background) lost.Add(l.Name + ": not part of the HyperSpin 1 format"); continue; }
            void Set(string n, object v) { var a = e.Attributes().FirstOrDefault(a => a.Name.LocalName.Equals(n, StringComparison.OrdinalIgnoreCase)); var s = Convert.ToString(v, CultureInfo.InvariantCulture)!; if (a != null) { if (!(double.TryParse(a.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var was) && v is double now && was == now)) a.Value = s; } else if (s is "0" or "none") return; else e.SetAttributeValue(n, s); }
            double R(double v) => Math.Round(v, 3);
            Set("x", R(l.X)); Set("y", R(l.Y)); Set("delay", R(l.Delay)); Set("time", R(l.Time)); Set("type", l.Enter); Set("start", l.Start); Set("rest", l.Rest); Set("r", R(l.SpinZ % 360 == l.Rotation ? l.SpinZ : l.Rotation));
            if (tag == "video") { Set("w", R(l.W)); Set("h", R(l.H)); }
            if (l.Keys.Count > 0 || l.Filters.Count > 0 || l.Exit != "none" || l.Scale != 1 || l.FadeIn > 0 || l.FadeOut > 0) lost.Add(l.Name + ": keyframes, filters, fades, scale and exits stay in the Studio project only");
        }
        if (!File.Exists(f + ".bak")) File.Copy(f, f + ".bak");
        using (var w = System.Xml.XmlWriter.Create(f, new() { Encoding = new System.Text.UTF8Encoding(false), OmitXmlDeclaration = doc.Declaration == null })) doc.Save(w); return lost;
    }
}
