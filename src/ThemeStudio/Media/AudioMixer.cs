using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using ThemeStudio.Engine;

namespace ThemeStudio.Media;

/// <summary>Decoded stereo 48 kHz sound, shared between preview, timeline waveforms and export.</summary>
public static class AudioCache
{
    public const int Rate = 48000; const int MaxSeconds = 600;
    static readonly ConcurrentDictionary<string, Lazy<Task<short[]>>> _c = new();
    static string Id(string p) => p + "|" + (File.Exists(p) ? File.GetLastWriteTimeUtc(p).Ticks : 0);
    public static Task<short[]> Load(string path) => _c.GetOrAdd(Id(path), _ => new(() => Task.Run(() => Decode(path)))).Value;
    public static short[]? Peek(string path) { var t = Load(path); return t.IsCompletedSuccessfully ? t.Result : null; }
    public static void Trim(IEnumerable<string> keep)
    {
        var k = keep.Select(Id).ToHashSet();
        foreach (var x in _c.Keys) if (!k.Contains(x)) _c.TryRemove(x, out _);
    }
    static short[] Decode(string path)
    {
        if (!FFmpeg.Probe(path).HasAudio) return Array.Empty<short>();
        using var p = FFmpeg.Start(new[] { "-v", "error", "-nostdin", "-t", MaxSeconds.ToString(), "-i", path, "-vn", "-f", "s16le", "-ac", "2", "-ar", Rate.ToString(), "pipe:1" }, stdout: true);
        using var ms = new MemoryStream(); p.StandardOutput.BaseStream.CopyTo(ms); p.WaitForExit();
        return MemoryMarshal.Cast<byte, short>(ms.GetBuffer().AsSpan(0, (int)(ms.Length / 4 * 4))).ToArray();
    }
}

/// <summary>Mixes a project's sound at any position. Pure function of time, so preview and export match.</summary>
public sealed class AudioMixer
{
    sealed record Track(string Path, double Start, double Trim, double End, double Vol, double FadeIn, double FadeOut, bool Loop, double Duck, short[] Pcm);
    readonly Track[] _t; readonly double _master, _fade, _dur;
    AudioMixer(Track[] t, Project p, double dur) { _t = t; _master = p.MasterVolume; _fade = p.FadeOut; _dur = dur; }

    public static IEnumerable<string> Sources(Project p) =>
        p.Layers.Where(l => l.Visible && !l.Muted && l.Kind is LayerKind.Video or LayerKind.Background && FFmpeg.IsVideo(l.Source)).Select(l => l.Source).Concat(p.Audio.Where(a => !a.Muted).Select(a => a.Path)).Distinct();

    /// <summary>wait=false skips sounds that are still being decoded (they join in as soon as they are ready).</summary>
    public static AudioMixer Create(Project p, double dur, bool wait)
    {
        var l = new List<Track>();
        short[] Pcm(string s) => wait ? AudioCache.Load(s).GetAwaiter().GetResult() : AudioCache.Peek(s) ?? Array.Empty<short>();
        foreach (var v in p.Layers.Where(v => v.Visible && !v.Muted && v.Volume > 0 && v.Kind == LayerKind.Video && v.Source != ""))
            l.Add(new(v.Source, v.MediaStart, v.TrimIn, v.Exit != "none" ? Math.Min(dur, v.ExitAt + v.ExitTime) : dur, v.Volume, 0, v.FadeOut > 0 ? v.FadeOut : v.Exit != "none" ? v.ExitTime : 0, v.Loop, 0, Pcm(v.Source)));
        foreach (var a in p.Audio.Where(a => !a.Muted && a.Path != ""))
        {
            var pcm = Pcm(a.Path); double full = Math.Max(0, pcm.Length / 2.0 / AudioCache.Rate - a.TrimIn);
            double len = a.Length > 0 ? a.Length : a.Loop ? dur : full;
            l.Add(new(a.Path, a.Start, a.TrimIn, Math.Min(dur, a.Start + len), a.Volume, a.FadeIn, a.FadeOut, a.Loop, a.Duck, pcm));
        }
        return new(l.ToArray(), p, dur);
    }
    public void Read(float[] buf, int offset, long pos, int frames)
    {
        Array.Clear(buf, offset, frames * 2);
        for (int i = 0; i < frames; i++)
        {
            double t = (pos + i) / (double)AudioCache.Rate; if (t >= _dur) break;
            double duck = 1; foreach (var k in _t) if (k.Duck > 0 && t > k.Start - .15 && t < k.End + .3) duck = Math.Min(duck, 1 - k.Duck * Math.Clamp(Math.Min((t - k.Start + .15) / .15, (k.End + .3 - t) / .3), 0, 1));
            double L = 0, R = 0;
            foreach (var k in _t)
            {
                if (t < k.Start || t >= k.End) continue;
                int n = k.Pcm.Length / 2, trim = (int)(k.Trim * AudioCache.Rate); if (n - trim <= 0) continue;
                long s = (long)((t - k.Start) * AudioCache.Rate + .5); if (k.Loop) s %= n - trim; s += trim; if (s >= n) continue;
                double g = k.Vol * (k.Duck > 0 ? 1 : duck);
                if (k.FadeIn > 0) g *= Math.Min(1, (t - k.Start) / k.FadeIn); if (k.FadeOut > 0) g *= Math.Min(1, (k.End - t) / k.FadeOut);
                L += k.Pcm[s * 2] * g; R += k.Pcm[s * 2 + 1] * g;
            }
            double m = _master / 32768 * (_fade > 0 ? Math.Clamp((_dur - t) / _fade, 0, 1) : 1);
            buf[offset + i * 2] = Soft(L * m); buf[offset + i * 2 + 1] = Soft(R * m);
        }
    }
    static float Soft(double v) { double a = Math.Abs(v); return (float)(a <= .9 ? v : Math.Sign(v) * (.9 + .1 * Math.Tanh((a - .9) / .1))); } // gentle limiter instead of hard clipping
    public void WriteWav(string path, CancellationToken ct)
    {
        long total = (long)(_dur * AudioCache.Rate); using var w = new BinaryWriter(File.Create(path)); int bytes = (int)(total * 4);
        w.Write("RIFF"u8); w.Write(36 + bytes); w.Write("WAVEfmt "u8); w.Write(16); w.Write((short)1); w.Write((short)2); w.Write(AudioCache.Rate); w.Write(AudioCache.Rate * 4); w.Write((short)4); w.Write((short)16); w.Write("data"u8); w.Write(bytes);
        var f = new float[8192 * 2]; var s = new short[8192 * 2];
        for (long p = 0; p < total; p += 8192)
        {
            ct.ThrowIfCancellationRequested(); int n = (int)Math.Min(8192, total - p); Read(f, 0, p, n);
            for (int i = 0; i < n * 2; i++) s[i] = (short)Math.Clamp(f[i] * 32767, -32768, 32767);
            w.Write(MemoryMarshal.AsBytes(s.AsSpan(0, n * 2)));
        }
    }
}
