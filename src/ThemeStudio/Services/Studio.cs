using System.IO;
using ThemeStudio.Engine;
using ThemeStudio.Media;

namespace ThemeStudio.Services;

/// <summary>The project before a change, and the picture swapped on disk by that change if there was one.</summary>
public record UndoStep(string Json, FileSwap? Swap = null);
public class Doc { public ThemeEntry Entry = null!; public Project Project = null!; public List<UndoStep> Undo = new(), Redo = new(); public int SavedAt; public bool Dirty; public List<string> Notes = new(); }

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

    public void Rescan() { _cats.Clear(); Themes = HyperSpin.Scan(Set.ThemesRoot); Log($"{Themes.Count} themes in {Set.ThemesRoot}"); LibraryChanged?.Invoke(); }
    public async Task LoadLaunchBox()
    {
        Lb = null; var root = Set.LaunchBox; if (root == "") return; var lb = await Task.Run(() => { try { return LaunchBox.Load(root); } catch (Exception e) { Log("LaunchBox could not be read: " + e.Message); return null; } });
        Lb = lb; _cats.Clear(); Log(lb == null ? "LaunchBox was not found in " + root : $"LaunchBox: {lb.Games.Count:N0} games read"); LibraryChanged?.Invoke();
    }
    /// <summary>The user's own choice if there is one, otherwise the match only when it is unambiguous.</summary>
    public LbTarget? TargetFor(ThemeEntry e)
    {
        if (Set.Targets.TryGetValue(e.Key, out var t)) return t; if (Lb == null) return null;
        var m = Lb.Match(e.Name, Path.GetFileNameWithoutExtension(e.Video)); return m.Count == 1 ? new() { Platform = m[0].Platform, Title = m[0].Title, Rom = m[0].Rom } : null;
    }
    public const string NoCategory = "No category"; readonly Dictionary<string, string> _cats = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>The user's own category, otherwise the LaunchBox platform: from the chosen game, a name such as "Game (Arcade)", or an unambiguous match.</summary>
    public string CategoryOf(ThemeEntry e)
    {
        if (_cats.TryGetValue(e.Key, out var c)) return c;
        if (!Set.Categories.TryGetValue(e.Key, out c)) c = Set.Targets.TryGetValue(e.Key, out var t) ? t.Platform : Lb == null ? null : Lb.PlatformIn(e.Name) ?? TargetFor(e)?.Platform;
        return _cats[e.Key] = string.IsNullOrWhiteSpace(c) ? NoCategory : c;
    }
    public List<(string Name, int Count)> Categories() => Themes.GroupBy(CategoryOf, StringComparer.OrdinalIgnoreCase).Select(g => (g.Key, g.Count())).OrderBy(g => g.Key == NoCategory).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase).ToList();
    /// <summary>Only a label in this app: no folder is moved. An empty name goes back to the automatic category.</summary>
    public void SetCategory(IEnumerable<ThemeEntry> themes, string name)
    {
        name = name.Trim(); int n = 0; if (name.Equals(NoCategory, StringComparison.OrdinalIgnoreCase)) name = NoCategory; else name = Categories().FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).Name ?? name;
        foreach (var e in themes) { if (name == "") Set.Categories.Remove(e.Key); else Set.Categories[e.Key] = name; _cats.Remove(e.Key); n++; }
        Set.Save(); Say(name == "" ? $"{n} back to the automatic category" : $"{n} moved to {name}"); LibraryChanged?.Invoke();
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
        if (!join) Remember(Doc, new(before)); else ClearRedo(Doc);
        Doc.Dirty = true; Push(); Edited?.Invoke();
    }
    static void ClearRedo(Doc d) { foreach (var r in d.Redo) r.Swap?.Discard(); d.Redo.Clear(); }
    static void Remember(Doc d, UndoStep s) { if (d.SavedAt > d.Undo.Count) d.SavedAt = -1; ClearRedo(d); d.Undo.Add(s); if (d.Undo.Count > 200) { d.Undo.RemoveAt(0); if (d.SavedAt >= 0) d.SavedAt--; } }
    public void Undo() => Step(d => d.Undo, d => d.Redo); public void Redo() => Step(d => d.Redo, d => d.Undo);
    void Step(Func<Doc, List<UndoStep>> from, Func<Doc, List<UndoStep>> to)
    {
        if (Doc == null || from(Doc).Count == 0) return; var s = from(Doc)[^1];
        if (s.Swap != null) try { NotExporting(Doc.Entry); LetGo(s.Swap.Original, s.Swap.Target); if (from(Doc) == Doc.Undo) s.Swap.Undo(); else s.Swap.Do(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException) { Push(); Say("The picture could not be changed back: " + e.Message); return; }
        to(Doc).Add(new(Doc.Project.ToJson(), s.Swap)); from(Doc).RemoveAt(from(Doc).Count - 1); Doc.Project = Project.FromJson(s.Json); Doc.Dirty = true; _merge = ""; Push(); Edited?.Invoke(); SelectionChanged?.Invoke();
    }
    /// <summary>When changes are thrown away on closing, pictures swapped since the last save go back too.</summary>
    public void Forget()
    {
        foreach (var d in _docs.Values)
        {
            if (d.Dirty && d.SavedAt >= 0)
                try { for (int i = d.Undo.Count - 1; i >= d.SavedAt; i--) d.Undo[i].Swap?.Undo(); for (int i = 0; i < d.SavedAt - d.Undo.Count; i++) d.Redo[^(i + 1)].Swap?.Do(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log($"{d.Entry.Name}: a picture could not be changed back: {e.Message}"); }
            foreach (var s in d.Undo.Concat(d.Redo)) s.Swap?.Discard();
        }
    }
    /// <summary>A video background is held open by the preview; this closes it so the file can be renamed.</summary>
    void LetGo(params string[] files) { if (files.Any(FFmpeg.IsVideo)) Player.SetProject(new Project(), Duration); }
    void NotExporting(ThemeEntry e) { if (Queue.Jobs.Any(j => j.Key.Equals(e.Key, StringComparison.OrdinalIgnoreCase) && j.State is (JobState.Waiting or JobState.Running))) throw new InvalidOperationException("This theme is in the export queue. Wait until its video is finished, or stop it."); }

    /// <summary>Copies a picture into the theme folder and uses it for one element. The original file is renamed as a backup; it stays as it is
    /// when it is outside the theme folder or another element also uses it.</summary>
    public string ReplaceImage(string layer, string file)
    {
        if (Doc == null) return ""; var d = Doc; var l = d.Project.Layers.First(x => x.Id == layer); if (l.Kind is not (LayerKind.Image or LayerKind.Background)) throw new InvalidOperationException("Only picture and background tracks have a picture to replace.");
        if (d.Entry.Zip != "") throw new InvalidOperationException("This theme is a zip file, so its pictures cannot be replaced. Clone the theme first; the clone is a normal folder.");
        NotExporting(d.Entry); file = Path.GetFullPath(file); if (!File.Exists(file)) throw new FileNotFoundException("File not found: " + file); if (ImageInfo.Get(file) == null) throw new InvalidOperationException(Path.GetFileName(file) + " is not a picture that can be read.");
        string dir = d.Entry.Folder, old = l.Frames.Count > 0 ? "" : l.Source, before = d.Project.ToJson(); if (old != "") old = Path.GetFullPath(old); if (file.Equals(old, StringComparison.OrdinalIgnoreCase)) return "That picture is already used.";
        int uses = 0; d.Project.MapPaths(p => { if (p != "" && Path.GetFullPath(p).Equals(old, StringComparison.OrdinalIgnoreCase)) uses++; return p; });
        bool own = old != "" && ThemeFiles.Inside(old, dir) && File.Exists(old), rename = own && uses == 1; FileSwap? swap = null; string target, said;
        var was = new Project(); was.Layers.Add(l); var prev = was.Clone().Layers[0]; var next = was.Clone().Layers[0]; next.Frames.Clear();
        if (rename)
        {
            target = Path.ChangeExtension(old, Path.GetExtension(file)); if (!target.Equals(old, StringComparison.OrdinalIgnoreCase)) target = ThemeFiles.Free(target); var tmp = Path.Combine(dir, Guid.NewGuid().ToString("N") + ".tmp"); File.Copy(file, tmp);
            // sizes are read before the old file moves
            next.Source = file; ThemeFiles.FitLike(prev, next); File.SetLastWriteTimeUtc(tmp, DateTime.UtcNow); swap = new(old, target, tmp, d.Entry.ProjectFile);
            LetGo(old); try { swap.Do(); } catch { File.Delete(tmp); Push(); throw; }
            said = $"Picture replaced. The original is kept as {Path.GetFileName(swap.Backup)}";
        }
        else
        {
            next.Source = file; ThemeFiles.FitLike(prev, next); if (ThemeFiles.Inside(file, dir)) target = file; else { target = ThemeFiles.Free(Path.Combine(dir, Path.GetFileName(file))); File.Copy(file, target); }
            said = "Picture replaced." + (own ? " The original keeps its name because another track also uses it" : old != "" && File.Exists(old) ? " The original is outside the theme folder and was not touched" : "");
        }
        next.Source = target; d.Project.Layers[d.Project.Layers.FindIndex(x => x.Id == layer)] = next; _merge = "";
        Remember(d, new(before, swap)); d.Dirty = true; Push(); Edited?.Invoke(); Say(said); return said;
    }
    public void Save(Doc d) { d.Project.Save(d.Entry.ProjectFile); d.Dirty = false; d.SavedAt = d.Undo.Count; _merge = ""; Say($"Saved {d.Entry.Name}"); Edited?.Invoke(); }
    /// <summary>Forgets the Studio project and reads Theme.xml again. Undo brings the edits back.</summary>
    public void ReloadXml() { if (Doc == null || !(Doc.Entry.Zip != "" || File.Exists(Path.Combine(Doc.Entry.Folder, "Theme.xml")))) return; var p = HyperSpin.Import(Doc.Entry, out Doc.Notes); Edit(q => { Doc.Project = p; }); SelLayer = Project.Layers.LastOrDefault()?.Id ?? ""; SelectionChanged?.Invoke(); }
    public void Select(string layer, string audio = "") { if (SelLayer == layer && SelAudio == audio) return; SelLayer = layer; SelAudio = audio; SelectionChanged?.Invoke(); }

    static string CleanName(string name) { var bad = Path.GetInvalidFileNameChars(); name = new string(name.Where(c => !bad.Contains(c)).ToArray()).Trim().TrimEnd('.', ' '); return name != "" ? name : throw new ArgumentException("The theme needs a name."); }
    string NewFolder(string name)
    {
        name = CleanName(name);
        var dir = Path.GetFullPath(Path.Combine(Set.ThemesRoot, name)); if (Directory.Exists(dir)) throw new InvalidOperationException($"A folder called \"{name}\" already exists."); return dir;
    }
    /// <summary>Renames a theme and its folder. Unsaved changes, undo steps, picture backups and the chosen LaunchBox game move along.</summary>
    public ThemeEntry RenameTheme(ThemeEntry e, string name)
    {
        name = CleanName(name); if (name == e.Name) return e; if (e.Zip != "") throw new InvalidOperationException("This theme is a zip file, so it has no folder to rename. Clone it under the new name instead.");
        string from = Path.GetFullPath(e.Folder).TrimEnd('\\'), root = Path.GetFullPath(Set.ThemesRoot).TrimEnd('\\'), to = Path.Combine(Path.GetDirectoryName(from) ?? "", name), oldKey = e.Key, oldName = e.Name; if (from.Equals(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("This theme is the themes folder itself and cannot be renamed here.");
        if (!from.Equals(to, StringComparison.OrdinalIgnoreCase) && (Directory.Exists(to) || File.Exists(to))) throw new InvalidOperationException($"A folder called \"{name}\" already exists."); NotExporting(e);
        string Moved(string p) => ThemeFiles.Inside(p, from) ? Path.Combine(to, Project.Tidy(p)[(from.Length + 1)..]) : p; _docs.TryGetValue(oldKey, out var d); bool open = Doc != null && Doc == d; var target = TargetFor(e); string video = Moved(e.Video); var first = d == null && !File.Exists(e.ProjectFile) ? HyperSpin.Open(e) : null;
        if (open) Player.SetProject(new Project(), Duration);   // lets go of the files the preview is showing
        try { for (int i = 0; ; i++) try { Directory.Move(from, to); break; } catch (IOException) when (i < 20 && Directory.Exists(from)) { Thread.Sleep(50); } }
        catch (Exception x) when (x is IOException or UnauthorizedAccessException) { if (open) Push(); throw new IOException("A file in the folder is in use by another program, or the folder is protected. Nothing was changed. (" + x.Message + ")"); }
        _docs.Remove(oldKey); _docs.Remove(to); foreach (var t in new[] { e, d?.Entry }) if (t != null) { t.Name = name; t.Folder = to; t.Video = video; }
        if (d != null)
        {
            string Json(string s) { var p = Project.FromJson(s); p.MapPaths(Moved); p.Name = name; return p.ToJson(); }
            d.Project = Project.FromJson(Json(d.Project.ToJson())); foreach (var l in new[] { d.Undo, d.Redo }) for (int i = 0; i < l.Count; i++) { l[i].Swap?.Rebase(Moved); l[i] = l[i] with { Json = Json(l[i].Json) }; }
            _docs[e.Key] = d; _merge = "";
        }
        if (File.Exists(e.ProjectFile)) { var p = Project.Load(e.ProjectFile); p.MapPaths(Moved); p.Name = name; p.Save(e.ProjectFile); }
        if (Set.Targets.Remove(oldKey, out var chosen)) Set.Targets[e.Key] = chosen; if (Set.Categories.Remove(oldKey, out var cat)) Set.Categories[e.Key] = cat;
        foreach (var j in Queue.Jobs.Where(j => j.Key.Equals(oldKey, StringComparison.OrdinalIgnoreCase))) { j.Key = e.Key; j.Load = () => HyperSpin.Open(e); }
        Rescan(); var now = Themes.First(t => t.Folder.Equals(to, StringComparison.OrdinalIgnoreCase));
        // without a saved project the game video is found by name, which may now pick another one
        if (first != null && !now.Video.Equals(video, StringComparison.OrdinalIgnoreCase)) { first.MapPaths(Moved); first.Name = name; first.Save(now.ProjectFile); }
        if (target != null && TargetFor(now) == null) Set.Targets[now.Key] = target; Set.Save();
        if (open) { Push(); Opened?.Invoke(); SelectionChanged?.Invoke(); } Say($"Renamed {oldName} to {name}"); LibraryChanged?.Invoke(); return now;
    }
    /// <summary>Copies a theme with all its files, including changes that are not saved yet, and opens the copy. A zipped theme becomes a normal folder.</summary>
    public ThemeEntry CloneTheme(ThemeEntry src, string name)
    {
        var dir = NewFolder(name); name = Path.GetFileName(dir); var p = _docs.TryGetValue(src.Key, out var d) ? d.Project : HyperSpin.Open(src); var from = src.Zip != "" ? HyperSpin.Unzip(src.Zip) : src.Folder;
        _docs.Remove(dir); Directory.CreateDirectory(dir); try { var c = ThemeFiles.Copy(from, dir, p); c.Name = name; c.Save(Path.Combine(dir, "ThemeStudio.json")); } catch { Directory.Delete(dir, true); throw; }
        Rescan(); var e = Themes.First(t => t.Folder.Equals(dir, StringComparison.OrdinalIgnoreCase)); if (CategoryOf(src) is var cat && cat != NoCategory && cat != CategoryOf(e)) { Set.Categories[e.Key] = cat; _cats.Clear(); Set.Save(); LibraryChanged?.Invoke(); } Open(e); Say($"Cloned {src.Name} as {name}"); return e;
    }
    public string CloneName(string name) { var n = name + " copy"; for (int i = 2; Directory.Exists(Path.Combine(Set.ThemesRoot, n)); i++) n = $"{name} copy {i}"; return n; }
    public ThemeEntry NewTheme(string name)
    {
        var dir = NewFolder(name); name = Path.GetFileName(dir); _docs.Remove(dir); Directory.CreateDirectory(dir); new Project { Name = name }.Save(Path.Combine(dir, "ThemeStudio.json")); Rescan(); var e = Themes.First(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); Open(e); return e;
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
