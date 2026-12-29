using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ThemeStudio.Engine;

public enum LayerKind { Background, Image, Video, Text, Particles }
public enum FitMode { Stretch, Contain, Cover }

/// <summary>One value on a property track. Ease describes the move from this key to the next one.</summary>
public class Key { public double T, V; public string Ease = "Sine.InOut"; }

public class BorderLine { public double Size; public string Color = "#000000"; }

public class FilterFx
{
    public string Type = "Blur";
    public double Amount = 1, B, C;
    public string Color = "#00FF00";
    public bool On = true;
}

public class ParticleSettings
{
    public string Sprite = "soft";              // built-in sprite name, or "file"
    public List<string> Files = new();          // custom sprites; one is picked at random per particle
    public double Rate = 20;                    // particles per second
    public int Burst; public double BurstEvery; // extra particles released together
    public int Limit = 600;
    public bool Prewarm = true;
    public double Width = 1024, Height = 10;    // emitter area (centred on the layer X/Y)
    public string Shape = "box";                // box | ellipse | ring
    public double LifeMin = 3, LifeMax = 5;
    public double SpeedMin = 40, SpeedMax = 90;
    public double AngleMin = 80, AngleMax = 100; // degrees; 0 = right, 90 = down
    public double Gravity, Wind, Drag;
    public double SwayAmount, SwayFreq = 0.4;
    public double SizeStartMin = 0.3, SizeStartMax = 0.7, SizeEnd = 1; // SizeEnd multiplies the start size
    public double SpinMin, SpinMax;             // degrees per second
    public bool AlignToMotion;
    public double FadeIn = 0.3, FadeOut = 0.6;
    public string ColorStart = "#FFFFFF", ColorEnd = "#FFFFFF";
    public double Twinkle;
    public int Seed = 1;
}

public class Layer
{
    public string Id = Guid.NewGuid().ToString("N")[..8];
    public string Name = "Layer";
    public LayerKind Kind;
    public bool Visible = true;

    // ---- media ----
    public string Source = "";
    public List<string> Frames = new();         // flip book images (overrides Source)
    public int SheetCols = 1, SheetRows = 1;    // sprite sheet grid
    public double FrameRate = 12;
    public double GifSpeed = 1;                 // animated GIF or WebP; 1 = as made. Loop decides whether it repeats
    public string Overlay = "";                 // HyperSpin Video.png frame drawn with the video
    public bool OverlayBelow; public double OverlayX, OverlayY;
    public string Mask = ""; public bool MaskInvert; public bool MaskLuma;
    public FitMode Fit = FitMode.Stretch;
    public double TrimIn; public bool Loop = true;
    public double Volume = 1; public bool Muted;
    public double MediaStart;                   // timeline second at which the clip starts running

    // ---- text ----
    public string Text = "Text", Font = "Segoe UI", Color = "#FFFFFF", TextOutline = "#000000";
    public double FontSize = 60, TextOutlineSize; public bool Bold = true, Italic;
    public double LetterSpacing;

    // ---- transform (1024 x 768 HyperSpin design space, X/Y = centre) ----
    public double X = 512, Y = 384, W, H;       // W/H 0 = natural size
    public double Scale = 1, ScaleX = 1, ScaleY = 1, Rotation, RotX, RotY, SkewX, SkewY, Opacity = 1;
    public double AnchorX = 0.5, AnchorY = 0.5;
    public string Blend = "Normal", Tint = "#FFFFFF";
    public double CornerRadius;
    public List<BorderLine> Borders = new();

    // ---- animation ----
    public string Enter = "none", Start = "none"; public double Delay, Time = 1;
    public double SpinZ, SpinX, SpinY;          // degrees turned while entering
    public double FadeIn, FadeOut;              // seconds, on top of any animation; FadeOut ends when the element leaves
    public string EnterEase = "";               // empty = the preset's own easing
    public string Rest = "none"; public double RestAmount = 1, RestSpeed = 1;
    public string Exit = "none"; public double ExitAt = 10, ExitTime = 1;
    public Dictionary<string, List<Key>> Keys = new();
    public List<FilterFx> Filters = new();
    public ParticleSettings? Particles;

    [JsonIgnore] public bool IsAnimatable => Kind != LayerKind.Background;
}

public class AudioClip
{
    public string Id = Guid.NewGuid().ToString("N")[..8];
    public string Name = "Sound", Path = "";
    public double Start, TrimIn, Length;        // Length 0 = to the end of the file
    public double Volume = 1, FadeIn, FadeOut;
    public double Duck;                         // 0..1, how far to lower everything else while playing
    public bool Loop, Muted;
}

public class Project
{
    public int Version = 1;
    public string Name = "";
    public double Duration;                     // 0 = use the export panel's default
    public string LayoutMode = "stretch";       // stretch = HyperSpin default, fit = keep 4:3 shapes
    public string BackgroundFx = "";            // empty = use the export panel's default
    public double MotionSpeed = 1.25, FadeLength = 1.368; // tuning carried over from the AHK exporter
    public double MasterVolume = 1, FadeOut;    // FadeOut = seconds of picture+sound fade at the end
    public List<Layer> Layers = new();          // bottom first
    public List<AudioClip> Audio = new();

    public static readonly JsonSerializerOptions Json = new()
    {
        IncludeFields = true, WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };
    static readonly JsonSerializerOptions Compact = new(Json) { WriteIndented = false };

    public string ToJson() => JsonSerializer.Serialize(this, Compact);
    public static Project FromJson(string s) { var p = JsonSerializer.Deserialize<Project>(s, Json) ?? new Project(); p.MapPaths(Tidy); return p; }
    /// <summary>One spelling for every full path (D:/x and D:\x are the same file), so files inside the theme folder are always recognised.</summary>
    public static string Tidy(string p) => p.Contains('/') && Path.IsPathFullyQualified(p) ? Path.GetFullPath(p) : p.Replace('/', '\\');
    public Project Clone() => FromJson(ToJson());

    /// <summary>Paths inside the theme folder are stored relative, so a theme folder can be moved.</summary>
    public void Save(string file)
    {
        var dir = Path.GetDirectoryName(file)!;
        var copy = Clone();
        copy.MapPaths(p => p.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase) ? p[(dir.Length + 1)..] : p);
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(copy, Json));
        File.Move(tmp, file, true);
    }
    public static Project Load(string file)
    {
        var dir = Path.GetDirectoryName(file)!;
        var p = FromJson(File.ReadAllText(file));
        p.MapPaths(s => s == "" || Path.IsPathRooted(s) ? s : Path.Combine(dir, s));
        return p;
    }
    public void MapPaths(Func<string, string> f)
    {
        foreach (var l in Layers)
        {
            l.Source = f(l.Source); l.Overlay = f(l.Overlay); l.Mask = f(l.Mask);
            l.Frames = l.Frames.Select(f).ToList();
            if (l.Particles != null) l.Particles.Files = l.Particles.Files.Select(f).ToList();
        }
        foreach (var a in Audio) a.Path = f(a.Path);
    }
}
