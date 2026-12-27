using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using ThemeStudio.Engine;

namespace ThemeStudio.Media;

public class ExportSettings
{
    public double Duration = 40;                // used when a theme has no length of its own; 0 = length of its video
    public double Fps = 60;
    public int W = 1920, H = 1080;
    public string Encoder = "Auto";             // Auto | NVIDIA H.264 | NVIDIA HEVC | CPU H.264
    public int Quality = 18;                    // lower = better
    public string BackgroundFx = "None";
    public bool EvenLoudness;
    public ExportSettings Clone() => (ExportSettings)MemberwiseClone();
    public static readonly string[] Encoders = { "Auto", "NVIDIA H.264", "NVIDIA HEVC", "CPU H.264" };
}

public static class Exporter
{
    static bool? _nv; static readonly object _nvGate = new();
    /// <summary>Tries a real one-frame encode: the encoder being listed does not mean the driver accepts it.</summary>
    static bool NvencWorks()
    {
        lock (_nvGate) return _nv ??= Test();
        static bool Test()
        {
            try { using var p = FFmpeg.Start(new[] { "-v", "error", "-nostdin", "-f", "lavfi", "-i", "color=s=640x360:d=0.1", "-c:v", "h264_nvenc", "-f", "null", "-" }, stderr: true); p.StandardError.ReadToEnd(); p.WaitForExit(); return p.ExitCode == 0; }
            catch { return false; }
        }
    }
    public static double DurationOf(Project p, ExportSettings s)
    {
        if (p.Duration > 0) return p.Duration;
        if (s.Duration > 0) return s.Duration;
        var v = p.Layers.FirstOrDefault(l => l.Kind == LayerKind.Video && l.Source != "");
        double d = v == null ? 0 : FFmpeg.Probe(v.Source).Duration - v.TrimIn;
        return d > .5 ? d : 15;
    }
    /// <summary>Applies the export panel's defaults to anything the theme leaves unset.</summary>
    public static Project Resolve(Project p, ExportSettings s)
    {
        var c = p.Clone(); if (c.BackgroundFx == "") c.BackgroundFx = s.BackgroundFx;
        if (c.BackgroundFx == "Random") { int h = 0; foreach (var ch in p.Name) h = h * 31 + ch; c.BackgroundFx = Renderer.BgFxNames[2 + (int)((uint)h % (Renderer.BgFxNames.Length - 2))]; }
        return c;
    }

    public static void Run(Project src, ExportSettings s, string output, IProgress<(double p, double fps)>? prog, CancellationToken ct, ManualResetEventSlim? gate = null, Action<string>? log = null)
    {
        if (!FFmpeg.Ready) throw new InvalidOperationException("ffmpeg.exe was not found. Set its location in Settings.");
        var prj = Resolve(src, s); double dur = DurationOf(prj, s); int total = Math.Max(1, (int)Math.Round(dur * s.Fps));
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        string partial = Path.Combine(Path.GetDirectoryName(output)!, "~" + Path.GetFileNameWithoutExtension(output) + ".partial.mp4");
        string wav = Path.Combine(Path.GetTempPath(), "GTC-Next_" + Guid.NewGuid().ToString("N") + ".wav");
        Process? ff = null; BlockingCollection<byte[]>? full = null; Exception? pipeError = null; var err = new StringBuilder();
        try
        {
            AudioMixer.Create(prj, dur, true).WriteWav(wav, ct);
            bool nv = s.Encoder.StartsWith("NVIDIA") || (s.Encoder == "Auto" && NvencWorks()); bool hevc = s.Encoder == "NVIDIA HEVC";
            var a = new List<string> { "-y", "-hide_banner", "-loglevel", "warning", "-nostats", "-f", "rawvideo", "-pix_fmt", "bgra", "-s", $"{s.W}x{s.H}", "-r", FFmpeg.N(s.Fps), "-i", "pipe:0", "-i", wav, "-map", "0:v", "-map", "1:a",
                "-vf", "scale=out_color_matrix=bt709:out_range=tv,format=yuv420p" };
            if (s.EvenLoudness) a.AddRange(new[] { "-af", "loudnorm=I=-16:TP=-1.5:LRA=11,aresample=48000" });
            if (nv) a.AddRange(new[] { "-c:v", hevc ? "hevc_nvenc" : "h264_nvenc", "-preset", "p5", "-tune", "hq", "-rc", "vbr", "-cq", (s.Quality + 7).ToString(), "-b:v", "0", "-spatial-aq", "1", "-bf", "2" });
            else a.AddRange(new[] { "-c:v", "libx264", "-preset", "medium", "-crf", s.Quality.ToString() });
            if (!hevc) a.AddRange(new[] { "-profile:v", "high" }); else a.AddRange(new[] { "-tag:v", "hvc1" });
            a.AddRange(new[] { "-g", ((int)(s.Fps * 2)).ToString(), "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-c:a", "aac", "-b:a", "192k", "-t", FFmpeg.N(total / s.Fps), "-movflags", "+faststart", partial });
            log?.Invoke("ffmpeg " + string.Join(" ", a.Select(x => x.Contains(' ') ? $"\"{x}\"" : x)));
            ff = FFmpeg.Start(a, stdin: true, stderr: true);
            ff.ErrorDataReceived += (_, e) => { if (e.Data != null) lock (err) { if (err.Length < 20000) err.AppendLine(e.Data); } }; ff.BeginErrorReadLine();

            int stride = s.W * 4, size = stride * s.H; full = new(4); var free = new ConcurrentBag<byte[]>(); var stdin = ff.StandardInput.BaseStream; var q = full;
            var writer = new Thread(() =>
            {
                try { foreach (var b in q.GetConsumingEnumerable()) { if (pipeError == null) stdin.Write(b, 0, size); free.Add(b); } if (pipeError == null) stdin.Close(); }
                catch (Exception e) { pipeError = e; foreach (var _ in q.GetConsumingEnumerable()) { } }
            }) { IsBackground = true, Name = "export writer" };
            writer.Start();
            var clock = Stopwatch.StartNew(); double lastT = 0; int lastN = 0; double rate = 0;
            using (var r = new Renderer()) using (var v = new ExportVideo(s.Fps, s.W, s.H))
            {
                log?.Invoke(r.Gpu ? "Rendering on the GPU" : "No GPU drawing available; rendering on the CPU");
                for (int n = 0; n < total; n++)
                {
                    gate?.Wait(ct); ct.ThrowIfCancellationRequested(); if (pipeError != null) break;
                    if (!free.TryTake(out var b)) b = new byte[size];
                    var h = GCHandle.Alloc(b, GCHandleType.Pinned);
                    try { r.Render(prj, n / s.Fps, dur, s.W, s.H, v, h.AddrOfPinnedObject(), stride); } finally { h.Free(); }
                    full.Add(b, ct);
                    double now = clock.Elapsed.TotalSeconds; if (now - lastT > .25) { rate = (n - lastN) / (now - lastT); lastT = now; lastN = n; prog?.Report(((n + 1.0) / total, rate)); }
                }
            }
            full.CompleteAdding(); writer.Join();
            while (!ff.WaitForExit(200)) ct.ThrowIfCancellationRequested();
            ff.WaitForExit();
            if (pipeError != null || ff.ExitCode != 0) { string m; lock (err) m = err.ToString().Trim(); throw new InvalidOperationException("ffmpeg stopped: " + (m != "" ? m : pipeError?.Message ?? "exit code " + ff.ExitCode)); }
            File.Move(partial, output, true); prog?.Report((1, rate));
        }
        finally
        {
            if (full is { IsAddingCompleted: false }) full.CompleteAdding();
            FFmpeg.Kill(ff);
            try { File.Delete(wav); } catch { }
            for (int i = 0; i < 10 && File.Exists(partial); i++) try { File.Delete(partial); } catch { Thread.Sleep(100); }
        }
    }
}
