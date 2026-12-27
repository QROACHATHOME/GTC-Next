using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using ThemeStudio.Engine;

namespace ThemeStudio.Media;

/// <summary>Real-time preview: its own render thread, with sound mixed live from the same project.</summary>
public sealed class Player : IDisposable
{
    [DllImport("winmm")] static extern uint timeBeginPeriod(uint ms);
    readonly object _g = new(); readonly AutoResetEvent _wake = new(false); readonly Thread _th; volatile bool _quit;
    Project _p = new(); double _dur = 10; AudioMixer? _mix; bool _mixPending; long _changed; int _w = 1280, _h = 720;
    readonly Stopwatch _sw = Stopwatch.StartNew(); double _t0, _c0; bool _playing;
    public bool Loop = true; public double Volume = .7; public bool Muted;
    public double Fps { get; private set; }
    public bool Gpu { get; private set; }
    public string Error { get; private set; } = "";
    /// <summary>Called on the render thread with a BGRA frame; must not keep the buffer.</summary>
    public Action<byte[], int, int>? Frame; public event Action? Stopped;
    WasapiOut? _out; long _pos;

    public Player() { timeBeginPeriod(1); _th = new Thread(Run) { IsBackground = true, Name = "preview render" }; _th.Start(); }
    public double Duration => _dur;
    public bool Playing => _playing;
    public double Time { get { lock (_g) return Now(); } }
    double Now()
    {
        double t = _t0 + (_playing ? _sw.Elapsed.TotalSeconds - _c0 : 0); if (!_playing || t < _dur) return Math.Clamp(t, 0, _dur);
        return Loop ? t % _dur : _dur;
    }
    public void SetProject(Project clone, double dur)
    {
        lock (_g) { double t = Now(); _p = clone; _dur = Math.Max(.1, dur); _t0 = Math.Min(t, _dur); _c0 = _sw.Elapsed.TotalSeconds; _changed++; _mixPending = true; }
        AudioCache.Trim(AudioMixer.Sources(clone)); _wake.Set();
    }
    public void SetSize(int w, int h) { lock (_g) { if (_w == w && _h == h) return; _w = w; _h = h; _changed++; } _wake.Set(); }
    public void Refresh() { lock (_g) _changed++; _wake.Set(); }
    public void Seek(double t) { lock (_g) { _t0 = Math.Clamp(t, 0, _dur); _c0 = _sw.Elapsed.TotalSeconds; _pos = (long)(_t0 * AudioCache.Rate); _changed++; } _wake.Set(); }
    public void Play()
    {
        lock (_g) { if (_playing) return; if (_t0 >= _dur - .02) _t0 = 0; _c0 = _sw.Elapsed.TotalSeconds + .06; _pos = (long)(_t0 * AudioCache.Rate); _playing = true; }
        try { if (_out == null) { _out = new WasapiOut(AudioClientShareMode.Shared, true, 60); _out.Init(new Src(this)); } _out.Play(); }
        catch (Exception e) { Error = "No sound output: " + e.Message; _out = null; }
        _wake.Set();
    }
    public void Pause() { lock (_g) { if (!_playing) return; _t0 = Now(); _playing = false; _changed++; } try { _out?.Pause(); } catch { } _wake.Set(); }

    sealed class Src : IWaveProvider
    {
        readonly Player _o; float[] _f = Array.Empty<float>(); double _g; public Src(Player o) => _o = o;
        public WaveFormat WaveFormat { get; } = WaveFormat.CreateIeeeFloatWaveFormat(AudioCache.Rate, 2);
        public int Read(byte[] b, int off, int count)
        {
            int n = count / 8; if (_f.Length < n * 2) _f = new float[n * 2];
            lock (_o._g)
            {
                long end = (long)(_o._dur * AudioCache.Rate); int done = 0;
                while (done < n)
                {
                    if (_o._pos >= end) { if (!_o.Loop || end < 100) { Array.Clear(_f, done * 2, (n - done) * 2); break; } _o._pos = 0; }
                    int k = (int)Math.Min(n - done, end - _o._pos);
                    if (_o._mix != null && _o._playing) _o._mix.Read(_f, done * 2, _o._pos, k); else Array.Clear(_f, done * 2, k * 2);
                    _o._pos += k; done += k;
                }
            }
            double target = _o.Muted ? 0 : _o.Volume;
            for (int i = 0; i < n; i++) { _g += (target - _g) * .002; _f[i * 2] *= (float)_g; _f[i * 2 + 1] *= (float)_g; } // glide, so the slider never clicks
            Buffer.BlockCopy(_f, 0, b, off, n * 8); return n * 8;
        }
    }

    void Run()
    {
        using var r = new Renderer(); Gpu = r.Gpu; using var v = new PreviewVideo(960, 960); byte[] buf = Array.Empty<byte>(); long seen = -1; double settle = 0, fpsT = 0; int fpsN = 0;
        while (!_quit)
        {
            Project p; double t, dur, now = _sw.Elapsed.TotalSeconds; int w, h; bool play, ended = false;
            lock (_g)
            {
                p = _p; dur = _dur; t = Now(); w = _w; h = _h; play = _playing;
                if (_changed != seen) { seen = _changed; settle = now + 2.5; }
                if (play && !Loop && t >= dur) { _playing = false; _t0 = dur; ended = true; }
                if (_mixPending) { bool ready = AudioMixer.Sources(p).All(s => AudioCache.Load(s).IsCompleted); _mix = AudioMixer.Create(p, dur, false); if (ready) _mixPending = false; }
            }
            if (ended) { try { _out?.Pause(); } catch { } Stopped?.Invoke(); }
            if (!play && now > settle && !_mixPending) { Fps = 0; _wake.WaitOne(250); continue; }
            try
            {
                v.Prune(p); if (buf.Length != w * h * 4) buf = new byte[w * h * 4];
                unsafe { fixed (byte* b = buf) r.Render(p, t, dur, w, h, v, (IntPtr)b, w * 4); }
                Frame?.Invoke(buf, w, h); Error = "";
            }
            catch (Exception e) { Error = e.Message; Thread.Sleep(200); }
            fpsN++; if (now - fpsT > .5) { Fps = fpsN / (now - fpsT); fpsT = now; fpsN = 0; }
            double spent = _sw.Elapsed.TotalSeconds - now, budget = play ? 1 / 60.0 : 1 / 30.0; if (spent < budget) { if (play) Thread.Sleep(Math.Max(0, (int)((budget - spent) * 1000))); else _wake.WaitOne((int)((budget - spent) * 1000)); }
        }
    }
    public void Dispose() { _quit = true; _wake.Set(); _th.Join(1500); try { _out?.Dispose(); } catch { } }
}
