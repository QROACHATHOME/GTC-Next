using System.IO;
using ThemeStudio.Engine;
using ThemeStudio.Media;

namespace ThemeStudio.Services;

public class Doc { public ThemeEntry Entry = null!; public Project Project = null!; public List<string> Undo = new(), Redo = new(); public bool Dirty; public List<string> Notes = new(); }

/// <summary>The application without its window. The UI and the control interface both work through this class.</summary>
public class Studio
{
    public readonly AppSettings Set = AppSettings.Load(); public readonly Player Player = new(); public readonly ExportQueue Queue; public LaunchBox? Lb { get; private set; }
    public List<ThemeEntry> Themes = new(); readonly Dictionary<string, Doc> _docs = new(StringComparer.OrdinalIgnoreCase);
    public Doc? Doc { get; private set; }
    public Project Project => Doc?.Project ?? _empty; readonly Project _empty = new();
    public string SelLayer = "", SelAudio = "";
    public event Action? LibraryChanged, Opened, Edited, SelectionChanged; public event Action<string>? Message; public readonly List<string> LogLines = new(); public event Action<string>? Logged;
    string _merge = ""; DateTime _mergeAt;

    public Studio()
    {
        Queue = new(Set, () => Lb) { Log = Log }; Player.Volume = Set.PreviewVolume; Player.Muted = Set.PreviewMuted;
    }
    public Layer? Layer => Project.Layers.FirstOrDefault(l => l.Id == SelLayer);
    public AudioClip? Audio => Project.Audio.FirstOrDefault(a => a.Id == SelAudio);
    public double Duration => Exporter.DurationOf(Project, Set.Export);
    public IEnumerable<Doc> Unsaved => _docs.Values.Where(d => d.Dirty);
    public bool IsDirty(ThemeEntry e) => _docs.TryGetValue(e.Key, out var d) && d.Dirty;
    public void Log(string s) { s = DateTime.Now.ToString("HH:mm:ss  ") + s; lock (LogLines) { LogLines.Add(s); if (LogLines.Count > 2000) LogLines.RemoveRange(0, 500); } Logged?.Invoke(s); }
    public void Say(string s) { Log(s); Message?.Invoke(s); }

    public void Rescan() { Themes = HyperSpin.Scan(Set.ThemesRoot); Log($"{Themes.Count} themes in {Set.ThemesRoot}"); LibraryChanged?.Invoke(); }
    public async Task LoadLaunchBox()
    {
        Lb = null; var root = Set.LaunchBox; if (root == "") return; var lb = await Task.Run(() => { try { return LaunchBox.Load(root); } catch (Exception e) { Log("LaunchBox could not be read: " + e.Message); return null; } });
        Lb = lb; Log(lb == null ? "LaunchBox was not found in " + root : $"LaunchBox: {lb.Games.Count:N0} games read"); LibraryChanged?.Invoke();
    }
    /// <summary>The user's own choice if there is one, otherwise the match only when it is unambiguous.</summary>
    public LbTarget? TargetFor(ThemeEntry e)
    {
        if (Set.Targets.TryGetValue(e.Key, out var t)) return t; if (Lb == null) return null;
        var m = Lb.Match(e.Name, Path.GetFileNameWithoutExtension(e.Video)); return m.Count == 1 ? new() { Platform = m[0].Platform, Title = m[0].Title, Rom = m[0].Rom } : null;
    }
    Doc GetDoc(ThemeEntry e)
    {
        if (_docs.TryGetValue(e.Key, out var d)) return d; d = new() { Entry = e };
        if (File.Exists(e.ProjectFile)) d.Project = Project.Load(e.ProjectFile); else d.Project = HyperSpin.Import(e, out d.Notes);
        return _docs[e.Key] = d;
    }
    public void Open(ThemeEntry e)
    {
        Doc = GetDoc(e); _merge = ""; SelAudio = ""; SelLayer = Project.Layers.LastOrDefault(l => l.Kind == LayerKind.Video)?.Id ?? Project.Layers.LastOrDefault()?.Id ?? "";
        foreach (var n in Doc.Notes) Log($"{e.Name}: {n}"); Push(); Player.Seek(0); Opened?.Invoke(); SelectionChanged?.Invoke();
    }
    public void Push() => Player.SetProject(Exporter.Resolve(Project, Set.Export), Duration);

    /// <summary>All changes go through here: undo, live preview and screen refresh. Changes with the same merge key close together undo as one.</summary>
    public void Edit(Action<Project> change, string merge = "")
    {
        if (Doc == null) return; var before = Doc.Project.ToJson(); change(Doc.Project); if (before == Doc.Project.ToJson()) return;
        bool join = merge != "" && merge == _merge && (DateTime.Now - _mergeAt).TotalSeconds < 1.2; _merge = merge; _mergeAt = DateTime.Now;
        if (!join) { Doc.Undo.Add(before); if (Doc.Undo.Count > 200) Doc.Undo.RemoveAt(0); }
        Doc.Redo.Clear(); Doc.Dirty = true; Push(); Edited?.Invoke();
    }
    public void Undo() => Step(d => d.Undo, d => d.Redo); public void Redo() => Step(d => d.Redo, d => d.Undo);
    void Step(Func<Doc, List<string>> from, Func<Doc, List<string>> to)
    {
        if (Doc == null || from(Doc).Count == 0) return; to(Doc).Add(Doc.Project.ToJson()); var s = from(Doc)[^1]; from(Doc).RemoveAt(from(Doc).Count - 1); Doc.Project = Project.FromJson(s); Doc.Dirty = true; _merge = ""; Push(); Edited?.Invoke(); SelectionChanged?.Invoke();
    }
    public void Save(Doc d) { d.Project.Save(d.Entry.ProjectFile); d.Dirty = false; Say($"Saved {d.Entry.Name}"); Edited?.Invoke(); }
    /// <summary>Forgets the Studio project and reads Theme.xml again. Undo brings the edits back.</summary>
    public void ReloadXml() { if (Doc == null || !(Doc.Entry.Zip != "" || File.Exists(Path.Combine(Doc.Entry.Folder, "Theme.xml")))) return; var p = HyperSpin.Import(Doc.Entry, out Doc.Notes); Edit(q => { Doc.Project = p; }); SelLayer = Project.Layers.LastOrDefault()?.Id ?? ""; SelectionChanged?.Invoke(); }
    public void Select(string layer, string audio = "") { if (SelLayer == layer && SelAudio == audio) return; SelLayer = layer; SelAudio = audio; SelectionChanged?.Invoke(); }

    public ThemeEntry NewTheme(string name)
    {
        var bad = Path.GetInvalidFileNameChars(); name = new string(name.Where(c => !bad.Contains(c)).ToArray()).Trim().TrimEnd('.'); if (name == "") throw new ArgumentException("The theme needs a name.");
        var dir = Path.Combine(Set.ThemesRoot, name); if (Directory.Exists(dir)) throw new InvalidOperationException($"A folder called \"{name}\" already exists.");
        Directory.CreateDirectory(dir); new Project { Name = name }.Save(Path.Combine(dir, "ThemeStudio.json")); Rescan(); var e = Themes.First(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); Open(e); return e;
    }
    public Layer MakeLayer(LayerKind k, string source = "")
    {
        var l = new Layer { Kind = k, Source = source, Name = source != "" ? Path.GetFileNameWithoutExtension(source) : k.ToString(), Enter = k == LayerKind.Background ? "none" : "fade", Delay = k == LayerKind.Background ? 0 : .5 };
        if (k == LayerKind.Video) { l.W = 400; l.H = 300; l.Fit = FitMode.Cover; }
        if (k == LayerKind.Particles) { l.Particles = Particles.Presets["Snow"](); l.Name = "Snow"; l.Y = 0; l.Delay = 0; l.Enter = "none"; }
        return l;
    }
    /// <summary>Adds above the selected element (backgrounds always go to the bottom) and selects it.</summary>
    public void AddLayer(Layer l, int index = -1)
    {
        Edit(p => { int i = index >= 0 ? Math.Min(index, p.Layers.Count) : l.Kind == LayerKind.Background ? 0 : p.Layers.FindIndex(x => x.Id == SelLayer) is var s and >= 0 ? s + 1 : p.Layers.Count; p.Layers.Insert(i, l); });
        Select(l.Id);
    }
    public ExportJob Enqueue(ThemeEntry e)
    {
        bool open = _docs.TryGetValue(e.Key, out var d); var snap = open ? d!.Project.Clone() : null; var t = TargetFor(e);
        var j = new ExportJob { Name = e.Name, Key = e.Key, Load = () => snap ?? HyperSpin.Open(e), Settings = Set.Export.Clone(), Output = Set.OutputFor(e.Name), Target = t, ToLaunchBox = Set.SendToLaunchBox, ToHs2 = Set.SendToHs2, RomName = t?.Rom is { Length: > 0 } r ? r : e.Name };
        Queue.Add(j); return j;
    }
    public void SetKey(Layer l, string prop, double t, double v, string? ease = null)
    {
        t = Math.Round(t, 3); if (!l.Keys.TryGetValue(prop, out var k)) l.Keys[prop] = k = new(); var x = k.FirstOrDefault(q => Math.Abs(q.T - t) < .02); if (x == null) k.Add(x = new() { T = t }); x.V = v; if (ease != null) x.Ease = ease; k.Sort((a, b) => a.T.CompareTo(b.T));
    }
}
