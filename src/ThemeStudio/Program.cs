using System.IO;
using System.Runtime.InteropServices;
using SkiaSharp;
using ThemeStudio.Engine;
using ThemeStudio.Media;
using ThemeStudio.Services;

namespace ThemeStudio;

public static class Program
{
    [DllImport("kernel32")] static extern bool AttachConsole(int pid);

    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Length > 0 && args[0].StartsWith("--")) { AttachConsole(-1); try { return Cli(args); } catch (Exception e) { Console.Error.WriteLine(e); return 1; } }
        var app = new App(); app.InitializeComponent(); return app.Run();
    }
    // --snap <theme folder> <out.png> <t1,t2,...> [cpu]     contact sheet of a theme
    // --export <theme folder> <out.mp4> [seconds]           headless export
    // --check <themes root>                                 import notes for every theme
    static int Cli(string[] a)
    {
        var set = AppSettings.Load();
        ThemeEntry T(string d) => HyperSpin.Scan(d).First();
        switch (a[0])
        {
            case "--call": { var b = System.Text.Encoding.UTF8.GetBytes(ControlServer.Call(a.Length > 1 && a[1] != "-" ? a[1] : Console.In.ReadToEnd(), a.Contains("launch")) + "\n"); using var so = Console.OpenStandardOutput(); so.Write(b); return 0; }
            case "--mcp": ControlServer.Mcp(); return 0;
            case "--shaders": Filters.CompileAll(); Console.WriteLine("ok " + Filters.ShaderNames.Count()); return 0;
            case "--check":
                foreach (var t in HyperSpin.Scan(a[1])) { try { var p = HyperSpin.Import(t, out var n); Console.WriteLine($"{t.Name}: {p.Layers.Count} layers{(n.Count > 0 ? " | " + string.Join(" | ", n) : "")}"); } catch (Exception e) { Console.WriteLine($"{t.Name}: FAILED {e.Message}"); } }
                return 0;
            case "--export":
                {
                    var p = HyperSpin.Open(T(a[1])); var s = set.Export.Clone(); if (a.Length > 3) s.Duration = double.Parse(a[3]); var w = System.Diagnostics.Stopwatch.StartNew();
                    Exporter.Run(p, s, Path.GetFullPath(a[2]), null, default, null, Console.WriteLine); Console.WriteLine($"done in {w.Elapsed.TotalSeconds:0.0}s"); return 0;
                }
            case "--snap":
                {
                    var p = a[1].EndsWith(".json") ? Project.Load(a[1]) : HyperSpin.Open(T(a[1])); var times = a[3].Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
                    const int W = 480, H = 270; int cols = Math.Min(4, times.Length), rows = (times.Length + cols - 1) / cols;
                    using var sheet = SKSurface.Create(new SKImageInfo(W * cols, H * rows)); using var r = new Renderer(a.Length < 5); using var v = new ExportVideo(10, 960, 960); using var bmp = new SKBitmap(1920, 1080, SKColorType.Bgra8888, SKAlphaType.Opaque);
                    for (int i = 0; i < times.Length; i++) { r.Render(p, times[i], 40, 1920, 1080, v, bmp.GetPixels(), bmp.RowBytes); using var im = SKImage.FromBitmap(bmp); sheet.Canvas.DrawImage(im, new SKRect(0, 0, 1920, 1080), SKRect.Create(i % cols * W, i / cols * H, W, H), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear)); }
                    using var o = sheet.Snapshot(); using var d = o.Encode(SKEncodedImageFormat.Png, 90); File.WriteAllBytes(a[2], d.ToArray()); Console.WriteLine("gpu=" + r.Gpu); return 0;
                }
        }
        return 2;
    }
}
