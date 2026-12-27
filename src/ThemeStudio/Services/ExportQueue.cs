using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using ThemeStudio.Engine;
using ThemeStudio.Media;

namespace ThemeStudio.Services;

public enum JobState { Waiting, Running, Done, Failed, Stopped }
public class ExportJob : INotifyPropertyChanged
{
    public string Name { get; init; } = ""; public string Key = ""; public Func<Project> Load = null!; public ExportSettings Settings = new(); public string Output = "";
    public LbTarget? Target; public bool ToLaunchBox, ToHs2; public string RomName = "";
    public CancellationTokenSource? Cts;
    JobState _s; double _p; string _i = "Waiting";
    public JobState State { get => _s; set { _s = value; On(nameof(State)); } }
    public double Progress { get => _p; set { _p = value; On(nameof(Progress)); } }
    public string Info { get => _i; set { _i = value; On(nameof(Info)); } }
    public event PropertyChangedEventHandler? PropertyChanged; void On(string n) => PropertyChanged?.Invoke(this, new(n));
}

public class ExportQueue
{
    public ObservableCollection<ExportJob> Jobs { get; } = new();
    public event Action? Changed; public event Action<ExportJob>? Finished; public Action<string> Log = _ => { };
    readonly ManualResetEventSlim _gate = new(true); readonly AppSettings _set; readonly Func<LaunchBox?> _lb; int _running;
    public bool Active { get; private set; }
    public bool Paused => !_gate.IsSet;
    public ExportQueue(AppSettings s, Func<LaunchBox?> lb) { _set = s; _lb = lb; }

    public void Add(ExportJob j) { if (Jobs.Any(x => x.Key == j.Key && x.State == JobState.Waiting)) Jobs.Remove(Jobs.First(x => x.Key == j.Key && x.State == JobState.Waiting)); Jobs.Add(j); Pump(); Changed?.Invoke(); }
    public void Start() { Active = true; _gate.Set(); Pump(); Changed?.Invoke(); }
    public void Pause() { _gate.Reset(); Changed?.Invoke(); }
    /// <summary>Stops one video part-way. The unfinished file is deleted and the queue moves on.</summary>
    public void Stop(ExportJob j) { if (j.State == JobState.Running) j.Cts?.Cancel(); else if (j.State == JobState.Waiting) { j.State = JobState.Stopped; j.Info = "Stopped"; } Changed?.Invoke(); }
    public void StopAll() { Active = false; foreach (var j in Jobs.Where(j => j.State == JobState.Running)) j.Cts?.Cancel(); _gate.Set(); Changed?.Invoke(); }
    public void Retry(ExportJob j) { if (j.State is JobState.Running or JobState.Waiting) return; j.State = JobState.Waiting; j.Info = "Waiting"; j.Progress = 0; Pump(); Changed?.Invoke(); }

    void Pump()
    {
        while (Active && _running < Math.Clamp(_set.Parallel, 1, 3) && Jobs.FirstOrDefault(j => j.State == JobState.Waiting && Jobs.All(o => o.State != JobState.Running || o.Output != j.Output)) is { } j)
        {
            _running++; j.State = JobState.Running; j.Info = "Preparing"; j.Progress = 0; j.Cts = new(); var ct = j.Cts.Token; var started = DateTime.Now;
            var ui = Application.Current.Dispatcher;
            var prog = new Progress<(double p, double fps)>(x => { if (j.State != JobState.Running) return; j.Progress = x.p; double el = (DateTime.Now - started).TotalSeconds, left = x.p > .02 ? el / x.p * (1 - x.p) : 0; j.Info = Paused ? "Paused" : $"{x.p:P0} · {x.fps:0} fps" + (left > 0 ? $" · {TimeSpan.FromSeconds(left):m\\:ss} left" : ""); Changed?.Invoke(); });
            var th = new Thread(() =>
            {
                JobState st; string info;
                try
                {
                    Log("Export started: " + j.Name); Exporter.Run(j.Load(), j.Settings, j.Output, prog, ct, _gate, Log);
                    info = "Done in " + (DateTime.Now - started).ToString(@"m\:ss"); st = JobState.Done;
                    try { info += Deliver(j); } catch (Exception e) { info += " · copy failed: " + e.Message; st = JobState.Failed; }
                }
                catch (OperationCanceledException) { st = JobState.Stopped; info = "Stopped"; }
                catch (Exception e) { st = JobState.Failed; info = e.Message; }
                Log($"Export {st.ToString().ToLower()}: {j.Name} – {info}");
                ui.BeginInvoke(() => { j.State = st; j.Info = info; if (st == JobState.Done) j.Progress = 1; _running--; Finished?.Invoke(j); Pump(); if (_running == 0 && Jobs.All(x => x.State != JobState.Waiting)) Active = false; Changed?.Invoke(); });
            }) { IsBackground = true, Name = "export " + j.Name };
            th.Start();
        }
    }
    string Deliver(ExportJob j)
    {
        string s = "", backup = Path.Combine(_set.OutputDir, "Replaced videos");
        if (j.ToLaunchBox)
        {
            if (j.Target == null || _lb() is not { } lb) s += " · not sent: no LaunchBox game chosen";
            else { var d = lb.Send(j.Output, j.Target, _set.IfExists, Path.Combine(backup, "LaunchBox")); s += d == "" ? " · LaunchBox already has one, skipped" : " · sent to LaunchBox"; if (d != "") Log("LaunchBox: " + d); }
        }
        if (j.ToHs2 && _set.Hs2System != "")
        {
            var d = LaunchBox.Place(j.Output, Path.Combine(_set.HyperSpin2, "Media", _set.Hs2System, "Video Themes - Game"), j.RomName, "", _set.IfExists, Path.Combine(backup, "HyperSpin 2")); s += d == "" ? " · HyperSpin 2 already has one, skipped" : " · sent to HyperSpin 2";
        }
        return s;
    }
}
