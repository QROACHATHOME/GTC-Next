using ThemeStudio.Engine;

namespace ThemeStudio.Media;

static class ClipTime
{
    /// <summary>Position inside the source file for a time since the clip started, honouring trim and loop. -1 = finished.</summary>
    public static double Map(Layer l, double t)
    {
        double d = FFmpeg.Probe(l.Source).Duration; if (d <= 0) return Math.Max(0, t);
        double span = Math.Max(.1, d - l.TrimIn);
        return l.Loop ? l.TrimIn + t % span : Math.Min(l.TrimIn + t, d - .05);
    }
}

/// <summary>Frame-exact and blocking, for export.</summary>
public sealed class ExportVideo : IVideoProvider, IDisposable
{
    sealed class S { public FrameReader R = null!; public VideoFrame F = new(); public long N = -1; public bool End; }
    readonly Dictionary<string, S> _s = new(); readonly double _fps; readonly int _mw, _mh;
    public ExportVideo(double fps, int maxW, int maxH) { _fps = fps; _mw = maxW; _mh = maxH; }
    public VideoFrame? Get(Layer l, double t)
    {
        if (!_s.TryGetValue(l.Id, out var s))
        {
            if (!FFmpeg.Probe(l.Source).HasVideo) return null;
            s = _s[l.Id] = new S { R = new FrameReader(l.Source, ClipTime.Map(l, t), l.TrimIn, _fps, _mw, _mh, l.Loop) };
            s.F = new VideoFrame { W = s.R.W, H = s.R.H, Data = new byte[s.R.W * s.R.H * 4] }; s.N = (long)Math.Round(t * _fps) - 1;
        }
        long want = (long)Math.Round(t * _fps);
        while (s.N < want && !s.End) { if (s.R.Read(s.F.Data)) { s.F.Version++; s.N++; } else s.End = true; }
        return s.F.Version == 0 ? null : s.F;
    }
    public void Dispose() { foreach (var s in _s.Values) s.R.Dispose(); }
}

/// <summary>Never blocks: returns the closest decoded frame and re-seeks in the background when you scrub.</summary>
public sealed class PreviewVideo : IVideoProvider, IDisposable
{
    sealed class S : IDisposable
    {
        readonly string _path; readonly double _trim, _fps; readonly bool _loop; readonly int _mw, _mh;
        readonly object _g = new(); readonly LinkedList<(double t, byte[] d)> _q = new(); readonly Stack<byte[]> _pool = new();
        FrameReader? _r; int _gen; bool _waiting, _dead; double _start; long _ver;
        public VideoFrame? Current; double _curT = -1;
        public readonly string Sig;
        public S(Layer l, string sig, int mw, int mh)
        {
            Sig = sig; _path = l.Source; _trim = l.TrimIn; _loop = l.Loop; _mw = mw; _mh = mh; _fps = Math.Clamp(FFmpeg.Probe(l.Source).Fps, 10, 60);
        }
        public VideoFrame? Get(Layer l, double t)
        {
            lock (_g)
            {
                double head = _q.Last?.Value.t ?? _start, tail = _q.First?.Value.t ?? _curT;
                bool outside = _r == null || t < Math.Min(tail, _curT < 0 ? tail : _curT) - .5 / _fps || t > head + 1.0;
                if (outside && !_waiting) Seek(l, t);
                while (_q.First != null && _q.First.Value.t <= t + .25 / _fps)
                {
                    var (ft, d) = _q.First.Value; _q.RemoveFirst();
                    if (Current != null) _pool.Push(Current.Data);
                    Current = new VideoFrame { W = _r!.W, H = _r.H, Data = d, Version = ++_ver }; _curT = ft; Monitor.PulseAll(_g);
                }
                if (Current == null && _q.First != null) Current = new VideoFrame { W = _r!.W, H = _r.H, Data = (byte[])_q.First.Value.d.Clone(), Version = ++_ver };
                return Current;
            }
        }
        void Seek(Layer l, double t)
        {
            _waiting = true; _start = t; int gen = ++_gen; _q.Clear(); _curT = -1; Monitor.PulseAll(_g); var old = _r; double at = ClipTime.Map(l, t);
            new Thread(() =>
            {
                old?.Dispose(); FrameReader r;
                try { r = new FrameReader(_path, at, _trim, _fps, _mw, _mh, _loop); } catch { lock (_g) _waiting = false; return; }
                lock (_g) { if (_dead || gen != _gen) { r.Dispose(); return; } _r = r; _pool.Clear(); }
                for (long n = 0; ; n++)
                {
                    byte[] buf;
                    lock (_g) { while (_q.Count >= 10 && gen == _gen && !_dead) Monitor.Wait(_g); if (gen != _gen || _dead) return; buf = _pool.Count > 0 && _pool.Peek().Length == r.W * r.H * 4 ? _pool.Pop() : new byte[r.W * r.H * 4]; }
                    bool ok = r.Read(buf);
                    lock (_g) { if (gen != _gen || _dead) return; _waiting = false; if (!ok) { _start = double.MaxValue / 4; return; } _q.AddLast((t + n / _fps, buf)); }
                }
            }) { IsBackground = true, Name = "preview decode" }.Start();
        }
        public void Dispose() { lock (_g) { _dead = true; _gen++; Monitor.PulseAll(_g); } _r?.Dispose(); }
    }
    readonly Dictionary<string, S> _s = new(); readonly int _mw, _mh;
    public PreviewVideo(int maxW, int maxH) { _mw = maxW; _mh = maxH; }
    public VideoFrame? Get(Layer l, double t)
    {
        string sig = $"{l.Source}|{l.TrimIn}|{l.Loop}";
        if (_s.TryGetValue(l.Id, out var s) && s.Sig != sig) { s.Dispose(); _s.Remove(l.Id); s = null; }
        if (s == null) { if (!FFmpeg.Probe(l.Source).HasVideo) return null; _s[l.Id] = s = new S(l, sig, _mw, _mh); }
        return s.Get(l, t);
    }
    public void Prune(Project p) { foreach (var k in _s.Keys.Where(k => p.Layers.All(l => l.Id != k)).ToList()) { _s[k].Dispose(); _s.Remove(k); } }
    public void Dispose() { foreach (var s in _s.Values) s.Dispose(); _s.Clear(); }
}
