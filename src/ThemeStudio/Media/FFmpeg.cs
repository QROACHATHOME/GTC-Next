using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;

namespace ThemeStudio.Media;

public record MediaInfo(double Duration, int W, int H, double Fps, bool HasVideo, bool HasAudio);

public static class FFmpeg
{
    public static string Exe = "";
    public static bool Ready => File.Exists(Exe);
    static readonly ConcurrentDictionary<string, MediaInfo> _info = new();
    static readonly string[] VideoExt = { ".mp4", ".mov", ".mkv", ".webm", ".avi", ".flv", ".m4v", ".mpg", ".wmv" };
    public static bool IsVideo(string p) => VideoExt.Contains(Path.GetExtension(p).ToLowerInvariant());

    /// <summary>Looks beside the app, where winget puts it, in a Tools\ffmpeg or ffmpeg folder on any drive, and on PATH.</summary>
    public static string Find()
    {
        var c = new List<string> { Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"), Path.Combine(AppContext.BaseDirectory, "ffmpeg", "ffmpeg.exe"), Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "WinGet", "Links", "ffmpeg.exe") };
        try { foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)) foreach (var f in new[] { @"Tools\ffmpeg", @"ffmpeg\bin", "ffmpeg" }) c.Add(Path.Combine(d.Name, f, "ffmpeg.exe")); } catch (IOException) { }
        c.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(';').Where(s => s != "").Select(d => { try { return Path.Combine(d.Trim('"'), "ffmpeg.exe"); } catch { return ""; } }));
        return c.FirstOrDefault(File.Exists) ?? "";
    }

    public static Process Start(IEnumerable<string> args, bool stdin = false, bool stdout = false, bool stderr = false)
    {
        var si = new ProcessStartInfo(Exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = stdin, RedirectStandardOutput = stdout, RedirectStandardError = stderr };
        foreach (var a in args) si.ArgumentList.Add(a);
        return Process.Start(si) ?? throw new InvalidOperationException("ffmpeg did not start.");
    }
    public static string N(double d) => d.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>Reads size, length and streams from ffmpeg itself, so ffprobe is not needed.</summary>
    public static MediaInfo Probe(string path)
    {
        if (!Ready || !File.Exists(path)) return new(0, 0, 0, 0, false, false);
        return _info.GetOrAdd(path + "|" + File.GetLastWriteTimeUtc(path).Ticks, _ =>
        {
            using var p = Start(new[] { "-hide_banner", "-nostdin", "-i", path }, stderr: true);
            var s = p.StandardError.ReadToEnd(); p.WaitForExit();
            double dur = 0; var d = Regex.Match(s, @"Duration: (\d+):(\d+):([\d.]+)");
            if (d.Success) dur = int.Parse(d.Groups[1].Value) * 3600 + int.Parse(d.Groups[2].Value) * 60 + double.Parse(d.Groups[3].Value, CultureInfo.InvariantCulture);
            var v = Regex.Match(s, @"Stream #.*Video:.*?(\d{2,5})x(\d{2,5})(.*)");
            var f = Regex.Match(v.Success ? v.Groups[3].Value : "", @"([\d.]+) fps");
            return new MediaInfo(dur, v.Success ? int.Parse(v.Groups[1].Value) : 0, v.Success ? int.Parse(v.Groups[2].Value) : 0,
                f.Success ? double.Parse(f.Groups[1].Value, CultureInfo.InvariantCulture) : 30, v.Success, Regex.IsMatch(s, @"Stream #.*Audio:"));
        });
    }
    public static void Kill(Process? p) { try { if (p is { HasExited: false }) p.Kill(true); } catch { } p?.Dispose(); }
}

/// <summary>Sequential BGRA frames from one clip at a fixed rate; starts again at the trim point when it runs out.</summary>
public sealed class FrameReader : IDisposable
{
    readonly string _path; readonly double _fps, _trim; readonly bool _loop; Process? _p; Stream? _s; bool _any, _disposed; readonly object _gate = new();
    public int W { get; }
    public int H { get; }
    public FrameReader(string path, double start, double trim, double fps, int maxW, int maxH, bool loop)
    {
        _path = path; _fps = fps; _trim = trim; _loop = loop;
        var i = FFmpeg.Probe(path); double k = i.W == 0 ? 1 : Math.Min(1, Math.Min((double)maxW / i.W, (double)maxH / i.H));
        W = Math.Max(2, (int)(i.W * k) / 2 * 2); H = Math.Max(2, (int)(i.H * k) / 2 * 2);
        Open(start);
    }
    void Open(double at)
    {
        lock (_gate)
        {
            FFmpeg.Kill(_p); _p = null; _s = null; if (_disposed) return;
            _p = FFmpeg.Start(new[] { "-v", "error", "-nostdin", "-ss", FFmpeg.N(at), "-i", _path, "-an", "-sn", "-vf", $"fps={FFmpeg.N(_fps)},scale={W}:{H}:flags=bicubic", "-f", "rawvideo", "-pix_fmt", "bgra", "pipe:1" }, stdout: true);
            _s = _p.StandardOutput.BaseStream; _any = false;
        }
    }
    public bool Read(byte[] buf)
    {
        for (int tries = 0; tries < 2; tries++)
        {
            int n = 0, need = W * H * 4;
            try { while (n < need) { int r = _s?.Read(buf, n, need - n) ?? 0; if (r == 0) break; n += r; } } catch (Exception) when (_disposed) { return false; }
            if (n == need) { _any = true; return true; }
            if (_disposed || !_loop || (!_any && tries > 0)) return false;
            Open(_trim);
        }
        return false;
    }
    public void Dispose() { lock (_gate) { _disposed = true; FFmpeg.Kill(_p); _p = null; } }
}
