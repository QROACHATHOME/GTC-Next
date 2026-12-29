using System.IO;
using System.IO.Pipes;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using SkiaSharp;
using ThemeStudio.Engine;
using ThemeStudio.Media;

namespace ThemeStudio.Services;

/// <summary>
/// Lets another program on this PC (Claude, a script) drive everything the window can do. One JSON object per line over a named pipe that only
/// the current Windows user can open. See docs/CONTROL.md.
/// </summary>
public sealed class ControlServer : IDisposable
{
    public const string Pipe = "GTC-Next"; readonly Studio _s; readonly Dispatcher _d; readonly CancellationTokenSource _ct = new();
    public ControlServer(Studio s, Dispatcher d) { _s = s; _d = d; }
    public void Start() { for (int i = 0; i < 2; i++) _ = Task.Run(Listen); }
    public void Dispose() => _ct.Cancel();
    static System.Security.Principal.SecurityIdentifier Me => System.Security.Principal.WindowsIdentity.GetCurrent().User!;
    /// <summary>Only this Windows account. The owner is set explicitly because a program run as administrator would otherwise belong to the Administrators group, and a normal one could not talk to it.</summary>
    static PipeSecurity OnlyMe() { var s = new PipeSecurity(); s.SetOwner(Me); s.SetAccessRuleProtection(true, false); s.AddAccessRule(new(Me, PipeAccessRights.FullControl, System.Security.AccessControl.AccessControlType.Allow)); return s; }
    async Task Listen()
    {
        while (!_ct.IsCancellationRequested)
            try
            {
                using var p = NamedPipeServerStreamAcl.Create(Pipe, PipeDirection.InOut, 8, PipeTransmissionMode.Byte, PipeOptions.Asynchronous, 0, 0, OnlyMe()); await p.WaitForConnectionAsync(_ct.Token);
                using var r = new StreamReader(p, new UTF8Encoding(false), false, 65536, true); using var w = new StreamWriter(p, new UTF8Encoding(false), 65536, true) { AutoFlush = true };
                while (await r.ReadLineAsync(_ct.Token) is { } line) await w.WriteLineAsync(await Handle(line));
            }
            catch (OperationCanceledException) { return; }
            catch (IOException) { await Task.Delay(100); }
    }
    async Task<string> Handle(string line)
    {
        try { var o = JsonNode.Parse(line)!.AsObject(); var res = await _d.InvokeAsync(() => Run(o)); return new JsonObject { ["ok"] = true, ["result"] = res }.ToJsonString(); }
        catch (Exception e) { return new JsonObject { ["ok"] = false, ["error"] = (e is TargetInvocationException t ? t.InnerException! : e).Message }.ToJsonString(); }
    }
    static readonly JsonSerializerOptions J = Project.Json;
    static JsonNode N(object? o) => JsonSerializer.SerializeToNode(o, J)!;
    static string S(JsonObject o, string k, string d = "") => o[k]?.ToString() ?? d; static double D(JsonObject o, string k, double d = 0) => o[k] is { } v ? double.Parse(v.ToString(), System.Globalization.CultureInfo.InvariantCulture) : d;

    ThemeEntry Theme(string n) => _s.Themes.FirstOrDefault(t => t.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) ?? throw new Exception($"No theme called \"{n}\". Use library to list them.");
    Layer Lay(string n) => _s.Project.Layers.FirstOrDefault(l => l.Id == n) ?? _s.Project.Layers.FirstOrDefault(l => l.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) ?? throw new Exception($"No element \"{n}\". Elements: {string.Join(", ", _s.Project.Layers.Select(l => l.Name))}");
    AudioClip Aud(string n) => _s.Project.Audio.FirstOrDefault(l => l.Id == n) ?? _s.Project.Audio.FirstOrDefault(l => l.Name.Equals(n, StringComparison.OrdinalIgnoreCase)) ?? throw new Exception($"No sound \"{n}\".");
    void NeedDoc() { if (_s.Doc == null) throw new Exception("Open or create a theme first."); }

    /// <summary>Merges only fields that exist, so a misspelt setting is an error rather than silently ignored.</summary>
    static T Merge<T>(T cur, JsonObject set, string what)
    {
        var n = JsonSerializer.SerializeToNode(cur, J)!.AsObject(); Into(n, set, what); var r = n.Deserialize<T>(J)!; if (r is Layer l) Validate(l); return r;
        static void Into(JsonObject t, JsonObject s, string at)
        {
            foreach (var (k, v) in s.ToList())
            {
                string? key = t.Select(x => x.Key).FirstOrDefault(x => x.Equals(k, StringComparison.OrdinalIgnoreCase)); if (key == null && !at.EndsWith("Keys")) throw new Exception($"{at} has no setting \"{k}\". Settings: {string.Join(", ", t.Select(x => x.Key))}"); key ??= k;
                if (v is JsonObject vo && t[key] is JsonObject to) Into(to, vo, at + "." + key); else if (v is JsonObject p && key == "Particles") { var d = N(new ParticleSettings()).AsObject(); Into(d, p, at + ".Particles"); t[key] = d; } else t[key] = v?.DeepClone();
            }
        }
    }
    static void Validate(Layer l)
    {
        void In(string v, string n, IEnumerable<string> a) { if (!a.Contains(v)) throw new Exception($"{n} \"{v}\" is not valid. Options: {string.Join(", ", a)}"); }
        In(l.Enter, "Enter", Animator.EnterTypes); In(l.Start, "Start", Animator.StartTypes); In(l.Rest, "Rest", Animator.RestTypes); In(l.Exit, "Exit", Animator.ExitTypes); In(l.Blend, "Blend", Renderer.BlendNames); foreach (var f in l.Filters) In(f.Type, "Filter", Filters.All.Select(x => x.Name)); foreach (var k in l.Keys.Keys) In(k, "Keyframe property", Animator.KeyProps); if (l.Particles != null) In(l.Particles.Sprite, "Sprite", Particles.Sprites);
        foreach (var f in l.Frames.Append(l.Source).Append(l.Overlay).Append(l.Mask).Concat(l.Particles?.Files ?? new())) if (f != "" && !File.Exists(f)) throw new Exception("File not found: " + f);
        if (l.EnterEase != "") Ez(l.EnterEase); foreach (var k in l.Keys.Values) foreach (var q in k) Ez(q.Ease);
        foreach (var k in l.Keys.Values) k.Sort((a, b) => a.T.CompareTo(b.T));
    }
    static void Ez(string e) { if (!Easing.Names.Contains(e) && !System.Text.RegularExpressions.Regex.IsMatch(e, @"^bezier\((-?[\d.]+,){3}-?[\d.]+\)$")) throw new Exception($"Easing \"{e}\" is not valid. Options: {string.Join(", ", Easing.Names)}, bezier(x1,y1,x2,y2)"); }
    void Swap(Layer n) => _s.Edit(p => p.Layers[p.Layers.FindIndex(l => l.Id == n.Id)] = n);

    JsonNode Run(JsonObject o)
    {
        string c = S(o, "cmd"); var pl = _s.Player;
        switch (c)
        {
            case "help": return N(Commands.Select(x => new { cmd = x.Key, use = x.Value }));
            case "state": return N(new { theme = _s.Doc?.Entry.Name, folder = _s.Doc?.Entry.Folder, unsaved = _s.Doc?.Dirty, time = Math.Round(pl.Time, 3), playing = pl.Playing, duration = _s.Duration, volume = Math.Round(Math.Sqrt(pl.Volume), 2), muted = pl.Muted, previewFps = Math.Round(pl.Fps), gpu = pl.Gpu, error = pl.Error, selected = _s.Layer?.Name ?? _s.Audio?.Name, themesFolder = _s.Set.ThemesRoot, exportFolder = _s.Set.OutputDir, launchBoxGames = _s.Lb?.Games.Count ?? 0, queue = _s.Queue.Jobs.Count(j => j.State is JobState.Waiting or JobState.Running) });
            case "options": return N(new { enter = Animator.EnterTypes, start = Animator.StartTypes, rest = Animator.RestTypes, exit = Animator.ExitTypes, easing = Easing.Names.Append("bezier(x1,y1,x2,y2)"), keyframes = Animator.KeyProps, blend = Renderer.BlendNames, filters = Filters.All.Select(f => new { f.Name, f.Hint, f.Min, f.Max, f.Default, f.B, f.C, f.Color }), particlePresets = Particles.Presets.Keys, sprites = Particles.Sprites, backgroundFx = Renderer.BgFxNames, fit = Enum.GetNames<FitMode>(), kinds = Enum.GetNames<LayerKind>(), layerDefaults = N(new Layer { Particles = new() }), space = "X/Y are the centre in a 1024 x 768 space that is stretched to the screen; layers are listed bottom first" });
            case "library": return N(_s.Themes.Where(t => t.Name.Contains(S(o, "filter"), StringComparison.OrdinalIgnoreCase) && (o["category"] == null || _s.CategoryOf(t).Equals(S(o, "category"), StringComparison.OrdinalIgnoreCase))).Select(t => new { t.Name, category = _s.CategoryOf(t), t.Folder, video = t.Video, edited = File.Exists(t.ProjectFile), exported = File.Exists(_s.Set.OutputFor(t.Name)) }));
            case "categories": return N(_s.Categories().Select(c => new { c.Name, c.Count }));
            case "set_category": { if (o["category"] == null) throw new Exception("category is missing"); var l = o["themes"] is JsonArray a ? a.Select(x => Theme(x!.ToString())).ToList() : new() { _s.Doc?.Entry ?? throw new Exception("themes is missing") }; _s.SetCategory(l, S(o, "category")); return N(_s.Categories().Select(c => new { c.Name, c.Count })); }
            case "rescan": _s.Rescan(); return N(_s.Themes.Count);
            case "open": _s.Open(Theme(S(o, "name"))); return Summary();
            case "new_theme": _s.NewTheme(S(o, "name")); return Summary();
            case "clone_theme": _s.CloneTheme(o["name"] != null ? Theme(S(o, "name")) : _s.Doc?.Entry ?? throw new Exception("name is missing"), S(o, "new_name")); return Summary();
            case "rename_theme": _s.RenameTheme(o["name"] != null ? Theme(S(o, "name")) : _s.Themes.FirstOrDefault(t => t.Key == _s.Doc?.Entry.Key) ?? _s.Doc?.Entry ?? throw new Exception("name is missing"), S(o, "new_name")); return N(_s.Doc?.Entry.Folder);
            case "replace_image": NeedDoc(); { var l = Lay(S(o, "element")); var said = _s.ReplaceImage(l.Id, S(o, "path")); return N(new { said, element = Describe(Lay(l.Id), pl.Time), file = Lay(l.Id).Source }); }
            case "project": NeedDoc(); return N(_s.Project);
            case "set_project": NeedDoc(); { var body = o["project"]?.AsObject() ?? throw new Exception("project is missing"); var n = Project.FromJson(body.ToJsonString()); foreach (var l in n.Layers) Validate(l); _s.Edit(p => { p.Layers = n.Layers; p.Audio = n.Audio; p.Duration = n.Duration; p.LayoutMode = n.LayoutMode; p.BackgroundFx = n.BackgroundFx; p.MotionSpeed = n.MotionSpeed; p.FadeLength = n.FadeLength; p.MasterVolume = n.MasterVolume; p.FadeOut = n.FadeOut; }); return Summary(); }
            case "theme_settings": NeedDoc(); { var set = o["set"]!.AsObject(); if (set.Any(k => k.Key is "Layers" or "Audio")) throw new Exception("Use the element and sound commands for those."); var n = Merge(_s.Project, set, "theme"); _s.Edit(p => { p.Duration = n.Duration; p.LayoutMode = n.LayoutMode; p.BackgroundFx = n.BackgroundFx; p.MotionSpeed = n.MotionSpeed; p.FadeLength = n.FadeLength; p.MasterVolume = n.MasterVolume; p.FadeOut = n.FadeOut; }); return N(_s.Duration); }
            case "add":
                NeedDoc(); { if (!Enum.TryParse<LayerKind>(S(o, "kind"), true, out var k)) throw new Exception("kind must be one of " + string.Join(", ", Enum.GetNames<LayerKind>())); var l = _s.MakeLayer(k); if (S(o, "preset") is { Length: > 0 } ps) { if (!Particles.Presets.TryGetValue(ps, out var f)) throw new Exception("No such preset. Options: " + string.Join(", ", Particles.Presets.Keys)); l.Particles = f(); l.Name = ps; l.Y = Particles.PresetY(ps); } if (o["set"] is JsonObject set) l = Merge(l, set, "element"); else Validate(l); if (k is LayerKind.Image or LayerKind.Video && l.Source == "" && l.Frames.Count == 0) throw new Exception("Source is missing."); if (l.Source != "" && o["set"]?["Name"] == null) l.Name = Path.GetFileNameWithoutExtension(l.Source); _s.AddLayer(l, (int)D(o, "index", -1)); return Describe(l, pl.Time); }
            case "update": NeedDoc(); { var l = Lay(S(o, "element")); var n = Merge(l, o["set"]!.AsObject(), "element"); n.Id = l.Id; Swap(n); return Describe(Lay(n.Id), pl.Time); }
            case "remove": NeedDoc(); { var l = Lay(S(o, "element")); _s.Edit(p => p.Layers.RemoveAll(x => x.Id == l.Id)); _s.Select(""); return Summary(); }
            case "move": NeedDoc(); { var l = Lay(S(o, "element")); _s.Edit(p => { p.Layers.Remove(p.Layers.First(x => x.Id == l.Id)); p.Layers.Insert(Math.Clamp((int)D(o, "index"), 0, p.Layers.Count), l); }); return Summary(); }
            case "key": NeedDoc(); { var l = Lay(S(o, "element")); string pr = Animator.KeyProps.FirstOrDefault(k => k.Equals(S(o, "property"), StringComparison.OrdinalIgnoreCase)) ?? throw new Exception("property must be one of " + string.Join(", ", Animator.KeyProps)); double t = D(o, "time"); if (o["ease"] is { } ez) Ez(ez.ToString()); _s.Edit(p => { var x = p.Layers.First(q => q.Id == l.Id); if (S(o, "remove") == "true") { if (x.Keys.TryGetValue(pr, out var ks)) { ks.RemoveAll(q => Math.Abs(q.T - t) < .02); if (ks.Count == 0) x.Keys.Remove(pr); } } else _s.SetKey(x, pr, t, D(o, "value"), o["ease"]?.ToString()); }); return N(Lay(l.Id).Keys); }
            case "add_sound": NeedDoc(); { var a = Merge(new AudioClip(), o["set"]!.AsObject(), "sound"); if (!File.Exists(a.Path)) throw new Exception("File not found: " + a.Path); if (o["set"]?["Name"] == null) a.Name = Path.GetFileNameWithoutExtension(a.Path); _s.Edit(p => p.Audio.Add(a)); return N(a); }
            case "update_sound": NeedDoc(); { var a = Aud(S(o, "sound")); var n = Merge(a, o["set"]!.AsObject(), "sound"); n.Id = a.Id; _s.Edit(p => p.Audio[p.Audio.FindIndex(x => x.Id == n.Id)] = n); return N(n); }
            case "remove_sound": NeedDoc(); { var a = Aud(S(o, "sound")); _s.Edit(p => p.Audio.RemoveAll(x => x.Id == a.Id)); return N(_s.Project.Audio.Count); }
            case "select": NeedDoc(); if (o["sound"] != null) _s.Select("", Aud(S(o, "sound")).Id); else _s.Select(Lay(S(o, "element")).Id); return N(true);
            case "inspect": NeedDoc(); { double t = D(o, "time", pl.Time); if (o["times"] is JsonArray ts) return N(ts.Select(q => { double z = double.Parse(q!.ToString(), System.Globalization.CultureInfo.InvariantCulture); return new { time = z, elements = _s.Project.Layers.Select(l => Describe(l, z)) }; })); return N(new { time = t, screen = $"{_s.Set.Export.W}x{_s.Set.Export.H}", elements = _s.Project.Layers.Select(l => Describe(l, t)), sounds = _s.Project.Audio.Select(a => new { a.Name, a.Start, playing = !a.Muted && t >= a.Start && t < a.Start + (a.Length > 0 ? a.Length : a.Loop ? 1e9 : FFmpeg.Probe(a.Path).Duration - a.TrimIn) }) }); }
            case "media": return Media(S(o, "path"));
            case "import": NeedDoc(); { var src = S(o, "path"); if (!File.Exists(src)) throw new Exception("File not found: " + src); if (_s.Doc!.Entry.Zip != "") throw new Exception("This theme is a zip file; files cannot be copied into it."); var dst = Path.Combine(_s.Doc.Entry.Folder, S(o, "name", Path.GetFileName(src))); if (Path.GetDirectoryName(Path.GetFullPath(dst))?.Equals(Path.GetFullPath(_s.Doc.Entry.Folder), StringComparison.OrdinalIgnoreCase) != true) throw new Exception("name must be a plain file name."); if (File.Exists(dst)) throw new Exception("Already in the theme folder: " + dst); File.Copy(src, dst); return N(dst); }
            case "play": pl.Play(); return N(true); case "pause": pl.Pause(); return N(pl.Time); case "stop": pl.Pause(); pl.Seek(0); return N(true); case "seek": pl.Seek(D(o, "time")); return N(pl.Time);
            case "volume": if (o["level"] != null) { double v = Math.Clamp(D(o, "level"), 0, 1); pl.Volume = v * v; _s.Set.PreviewVolume = v; } if (o["muted"] != null) pl.Muted = S(o, "muted") == "true"; return N(true);
            case "undo": _s.Undo(); return Summary(); case "redo": _s.Redo(); return Summary();
            case "save": NeedDoc(); _s.Save(_s.Doc!); return N(_s.Doc!.Entry.ProjectFile);
            case "write_xml": NeedDoc(); return N(new { notInFormat = HyperSpin.WriteXml(_s.Doc!.Entry, _s.Project) });
            case "snapshot": NeedDoc(); return Snapshot(D(o, "time", pl.Time), S(o, "path"));
            case "window": { var m = System.Windows.Application.Current.MainWindow; var v = (System.Windows.FrameworkElement)m.Content; var path = S(o, "path", Path.Combine(Path.GetTempPath(), "themestudio_window.png")); foreach (var (tabs, k) in new[] { ("Right", "side"), ("Bottom", "bottom") }) if (o[k] != null && m.FindName(tabs) is System.Windows.Controls.TabControl tc) tc.SelectedIndex = (int)D(o, k); m.UpdateLayout(); if (o["side_scroll"] != null) { foreach (var sv in new[] { "ElHost", "ThHost", "ExHost" }) ((System.Windows.Controls.ScrollViewer)m.FindName(sv)).ScrollToVerticalOffset(D(o, "side_scroll")); m.UpdateLayout(); } var b = new System.Windows.Media.Imaging.RenderTargetBitmap((int)v.ActualWidth, (int)v.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32); var dv = new System.Windows.Media.DrawingVisual(); using (var dc = dv.RenderOpen()) { dc.DrawRectangle(m.Background, null, new(0, 0, v.ActualWidth, v.ActualHeight)); dc.DrawRectangle(new System.Windows.Media.VisualBrush(v), null, new(0, 0, v.ActualWidth, v.ActualHeight)); } b.Render(dv); var en = new System.Windows.Media.Imaging.PngBitmapEncoder(); en.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(b)); using var fs = File.Create(path); en.Save(fs); return N(path); }
            case "export_settings": { var a = _s.Set; if (o["set"] is JsonObject set) { var top = new[] { "SendToLaunchBox", "SendToHs2", "Hs2System", "IfExists", "Parallel" }; var rest = new JsonObject(); foreach (var (k, v) in set) { var f = typeof(AppSettings).GetField(top.FirstOrDefault(x => x.Equals(k, StringComparison.OrdinalIgnoreCase)) ?? "-"); if (f != null) f.SetValue(a, v.Deserialize(f.FieldType, J)); else rest[k] = v?.DeepClone(); } a.Export = Merge(a.Export, rest, "export settings"); a.Save(); if (_s.Doc != null) _s.Push(); } return N(new { a.Export, a.SendToLaunchBox, a.SendToHs2, a.Hs2System, a.IfExists, a.Parallel, ifExistsOptions = AppSettings.ExistsModes, encoders = ExportSettings.Encoders }); }
            case "launchbox_search": { var lb = _s.Lb ?? throw new Exception("The LaunchBox library is not loaded."); var q = LaunchBox.Norm(S(o, "query")); return N(lb.Games.Where(g => LaunchBox.Norm(g.Title).Contains(q) || LaunchBox.Norm(g.Rom).Contains(q)).OrderBy(g => g.Title.Length).Take(40).Select(g => new { g.Title, g.Platform, g.Rom, themeVideos = LaunchBox.Existing(lb.ThemeDir(g.Platform), g.Title) })); }
            case "launchbox_target": NeedDoc(); { if (o["title"] != null) { var g = _s.Lb?.Games.FirstOrDefault(g => g.Title.Equals(S(o, "title"), StringComparison.OrdinalIgnoreCase) && g.Platform.Equals(S(o, "platform"), StringComparison.OrdinalIgnoreCase)) ?? throw new Exception("That title and platform are not in LaunchBox."); _s.Set.Targets[_s.Doc!.Entry.Key] = new() { Title = g.Title, Platform = g.Platform, Rom = g.Rom }; _s.Set.Save(); } return N(_s.TargetFor(_s.Doc!.Entry)); }
            case "queue": { var names = o["themes"] is JsonArray a ? a.Select(x => x!.ToString()).ToList() : new() { _s.Doc?.Entry.Name ?? throw new Exception("themes is missing") }; foreach (var e in names.Select(Theme).ToList()) _s.Enqueue(e); if (S(o, "start", "true") == "true") _s.Queue.Start(); return QueueState(); }
            case "queue_status": return QueueState(); case "queue_pause": _s.Queue.Pause(); return QueueState(); case "queue_start": _s.Queue.Start(); return QueueState();
            case "queue_stop": { var n = S(o, "theme"); if (n == "") _s.Queue.StopAll(); else foreach (var j in _s.Queue.Jobs.Where(j => j.Name.Equals(n, StringComparison.OrdinalIgnoreCase)).ToList()) _s.Queue.Stop(j); return QueueState(); }
            case "log": lock (_s.LogLines) return N(_s.LogLines.TakeLast((int)D(o, "lines", 40)));
        }
        throw new Exception($"Unknown cmd \"{c}\". Commands: {string.Join(", ", Commands.Keys)}");
    }
    JsonNode QueueState() => N(_s.Queue.Jobs.Select(j => new { j.Name, state = j.State.ToString(), progress = Math.Round(j.Progress, 3), j.Info, j.Output }));
    JsonNode Summary() => N(new { theme = _s.Doc?.Entry.Name, folder = _s.Doc?.Entry.Folder, duration = _s.Duration, notes = _s.Doc?.Notes, elementsBottomFirst = _s.Project.Layers.Select(l => new { l.Id, l.Name, kind = l.Kind.ToString(), l.Enter, l.Delay, l.Time, l.Rest, l.X, l.Y, file = Path.GetFileName(l.Source) }), sounds = _s.Project.Audio.Select(a => new { a.Id, a.Name, a.Start, a.Volume }) });

    /// <summary>What a viewer would see of this element at time t, as numbers.</summary>
    JsonNode Describe(Layer l, double t)
    {
        var x = _s.Set.Export; var (p, s) = Geometry.Corners(_s.Project, l, t, _s.Duration, x.W, x.H); double x0 = p.Min(q => q.X), x1 = p.Max(q => q.X), y0 = p.Min(q => q.Y), y1 = p.Max(q => q.Y), area = Math.Max(1, (x1 - x0) * (y1 - y0)); double on = Math.Max(0, Math.Min(x1, x.W) - Math.Max(x0, 0)) * Math.Max(0, Math.Min(y1, x.H) - Math.Max(y0, 0)) / area; bool vis = s.Visible && s.Opacity > .01 && (l.Kind == LayerKind.Particles || on > 0); double settle = l.Kind == LayerKind.Particles ? l.Delay : Animator.SettleTime(_s.Project, l); if (l.FadeIn > 0) settle = Math.Max(settle, l.Delay + l.FadeIn);
        string phase = !l.Visible ? "hidden" : l.Kind == LayerKind.Background ? "showing" : t < l.Delay ? "not started" : t < settle ? "entering" : l.Exit != "none" && t >= l.ExitAt + l.ExitTime ? "gone" : l.Exit != "none" && t >= l.ExitAt ? "leaving" : "resting";
        if (l.Kind == LayerKind.Particles)
        {
            var seen = new List<(double X, double Y, double Size, double Alpha, int Sprite)>(); double sx = x.W / Animator.DW, sy = x.H / Animator.DH, ox = 0, oy = 0; if (_s.Project.LayoutMode == "fit") { double k = Math.Min(sx, sy); ox = (x.W - Animator.DW * k) / 2; oy = (x.H - Animator.DH * k) / 2; sx = sy = k; }
            if (s.Visible) Particles.Draw(null!, l.Particles!, Array.Empty<SKImage>(), s, t - l.Delay, sx, sy, ox, oy, SKBlendMode.SrcOver, seen);
            var wid = l.Particles!.Files.Count > 0 ? l.Particles.Files.Select(f => ImageInfo.Get(f)?.W ?? 64).ToList() : new() { 64 }; var inside = seen.Where(q => q.X > 0 && q.X < x.W && q.Y > 0 && q.Y < x.H && q.Alpha > .05).Select(q => (q.X, q.Y, W: q.Size * wid[q.Sprite], q.Alpha)).OrderBy(q => q.W).ToList();
            return N(new { l.Id, l.Name, kind = "Particles", visible = inside.Count > 0, phase, opacity = Math.Round(s.Opacity, 3), alive = seen.Count, onScreenNow = inside.Count, sizeInPixels = inside.Count == 0 ? null : new { smallest = Math.Round(inside[0].W), typical = Math.Round(inside[inside.Count / 2].W), largest = Math.Round(inside[^1].W) }, averageOpacity = inside.Count == 0 ? 0 : Math.Round(inside.Average(q => q.Alpha), 2), spread = inside.Count == 0 ? null : new[] { Math.Round(inside.Min(q => q.X)), Math.Round(inside.Min(q => q.Y)), Math.Round(inside.Max(q => q.X)), Math.Round(inside.Max(q => q.Y)) } });
        }
        return N(new { l.Id, l.Name, kind = l.Kind.ToString(), visible = vis, phase, opacity = Math.Round(s.Opacity, 3), screenBox = new[] { Math.Round(x0), Math.Round(y0), Math.Round(x1 - x0), Math.Round(y1 - y0) }, onScreen = Math.Round(on, 3), rotation = Math.Round(s.Rot, 1), scale = new[] { Math.Round(s.SX, 3), Math.Round(s.SY, 3) }, centre = new[] { Math.Round(s.X, 1), Math.Round(s.Y, 1) }, settledAt = Math.Round(settle, 2) });
    }
    static JsonNode Media(string path)
    {
        if (Directory.Exists(path)) return N(Directory.GetFiles(path).Take(300).Select(f => Media(f)));
        if (!File.Exists(path)) throw new Exception("File not found: " + path); if (ImageInfo.Get(path) is { } i) return N(new { path, type = "picture", i.W, i.H, frames = i.Frames, seconds = Math.Round(i.Length, 2), visiblePixels = new[] { Math.Round(i.Opaque.Left), Math.Round(i.Opaque.Top), Math.Round(i.Opaque.Width), Math.Round(i.Opaque.Height) }, coverage = Math.Round(i.Coverage, 3), i.MainColor });
        var ext = Path.GetExtension(path).ToLowerInvariant(); if (!FFmpeg.IsVideo(path) && ext is not (".mp3" or ".wav" or ".ogg" or ".flac" or ".m4a" or ".aac" or ".wma")) return N(new { path, type = "other" }); var v = FFmpeg.Probe(path); return N(new { path, type = v.HasVideo ? "video" : "sound", v.W, v.H, v.Fps, v.Duration, v.HasAudio });
    }
    JsonNode Snapshot(double t, string path)
    {
        if (path == "") path = Path.Combine(Path.GetTempPath(), "gtc-next_snapshot.png"); if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) throw new Exception("path must end in .png"); var x = _s.Set.Export; var p = Exporter.Resolve(_s.Project, x); double dur = _s.Duration; Exception? err = null;
        var th = new Thread(() => { try { using var r = new Renderer(); using var v = new ExportVideo(10, 960, 960); using var b = new SKBitmap(x.W, x.H, SKColorType.Bgra8888, SKAlphaType.Opaque); r.Render(p, t, dur, x.W, x.H, v, b.GetPixels(), b.RowBytes); using var im = SKImage.FromBitmap(b); using var d = im.Encode(SKEncodedImageFormat.Png, 90); File.WriteAllBytes(path, d.ToArray()); } catch (Exception e) { err = e; } }); th.Start(); th.Join(); if (err != null) throw err; return N(path);
    }

    public static readonly Dictionary<string, string> Commands = new()
    {
        ["help"] = "list commands", ["state"] = "what is open, playhead, playback and queue", ["options"] = "every valid animation, filter, preset, easing and all element settings with defaults",
        ["library"] = "{filter?,category?} list themes", ["categories"] = "every category and how many themes it holds", ["set_category"] = "{themes?:[...],category} put themes in a category; an empty category goes back to the automatic one (the LaunchBox platform)", ["rescan"] = "read the themes folder again", ["open"] = "{name}", ["new_theme"] = "{name} create an empty theme folder and open it", ["clone_theme"] = "{name?,new_name} copy a theme with all its files and open the copy", ["rename_theme"] = "{name?,new_name} rename a theme and its folder", ["replace_image"] = "{element,path} copy a picture into the theme folder and use it; the original is renamed as a backup",
        ["project"] = "the complete open theme as JSON", ["set_project"] = "{project} replace everything", ["theme_settings"] = "{set:{Duration,MasterVolume,FadeOut,BackgroundFx,LayoutMode,MotionSpeed,FadeLength}}",
        ["add"] = "{kind:Background|Image|Video|Text|Particles, preset?, index?, set:{...}} add an element", ["update"] = "{element, set:{...}} change any settings (see options.layerDefaults)", ["remove"] = "{element}", ["move"] = "{element,index} 0 = bottom", ["key"] = "{element,property,time,value,ease?} set a keyframe, or remove:true",
        ["add_sound"] = "{set:{Path,Start,Volume,TrimIn,Length,FadeIn,FadeOut,Duck,Loop}}", ["update_sound"] = "{sound,set}", ["remove_sound"] = "{sound}", ["select"] = "{element|sound}",
        ["inspect"] = "{time? | times:[...]} position, size, opacity, visibility and phase of every element in output pixels", ["media"] = "{path} size, visible area, main colour or length of a file or every file in a folder", ["import"] = "{path,name?} copy a file into the theme folder",
        ["play"] = "", ["pause"] = "", ["stop"] = "", ["seek"] = "{time}", ["volume"] = "{level 0..1, muted?} preview volume", ["undo"] = "", ["redo"] = "", ["save"] = "save the Studio project", ["write_xml"] = "write back to HyperSpin 1 Theme.xml (keeps a .bak)", ["snapshot"] = "{time?,path?} render one frame to a PNG",
        ["window"] = "{path?, side:0..2?, bottom:0..2?, side_scroll?} picture of the app window itself",
        ["export_settings"] = "{set?} read or change export settings", ["launchbox_search"] = "{query}", ["launchbox_target"] = "{title,platform} choose the LaunchBox game for the open theme", ["queue"] = "{themes?:[...],start?} export themes", ["queue_status"] = "", ["queue_pause"] = "", ["queue_start"] = "", ["queue_stop"] = "{theme?} stop one or all", ["log"] = "{lines?}"
    };

    // ------------------------------------------------------------------ client side
    public static string Call(string json, bool launch)
    {
        for (int tries = 0; ; tries++)
        {
            using var p = new NamedPipeClientStream(".", Pipe, PipeDirection.InOut);
            try { p.Connect(tries == 0 ? 400 : 2000); }
            catch (Exception e) when (e is TimeoutException or IOException) { if (!launch || tries > 10) return "{\"ok\":false,\"error\":\"GTC-Next is not running.\"}"; if (tries == 0) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = true }); continue; }
            if (!Me.Equals(p.GetAccessControl().GetOwner(typeof(System.Security.Principal.SecurityIdentifier)))) return "{\"ok\":false,\"error\":\"The connection belongs to another Windows account.\"}";
            using var w = new StreamWriter(p, new UTF8Encoding(false), 65536, true) { AutoFlush = true }; using var r = new StreamReader(p, new UTF8Encoding(false), false, 65536, true); w.WriteLine(JsonNode.Parse(json)!.ToJsonString()); return r.ReadLine() ?? "{\"ok\":false,\"error\":\"No answer.\"}";
        }
    }
    /// <summary>Model Context Protocol over stdin/stdout, so Claude gets the app as a tool. Opens the app when needed.</summary>
    public static void Mcp()
    {
        using var i = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false)); using var w = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        while (i.ReadLine() is { } line)
        {
            JsonObject m; try { m = JsonNode.Parse(line)!.AsObject(); } catch { continue; } if (m["id"] is not { } id) continue; JsonNode? res = null; JsonObject? err = null;
            switch (m["method"]?.ToString())
            {
                case "initialize": res = new JsonObject { ["protocolVersion"] = m["params"]?["protocolVersion"]?.DeepClone() ?? "2025-06-18", ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() }, ["serverInfo"] = new JsonObject { ["name"] = "gtc-next", ["version"] = typeof(ControlServer).Assembly.GetName().Version!.ToString(3) }, ["instructions"] = "Builds and edits arcade theme videos in GTC-Next (Game Theme Creator). Start with state and options. Check work with inspect (numbers for every element at any time) rather than screenshots. Nothing is stored until save." }; break;
                case "ping": res = new JsonObject(); break;
                case "tools/list": res = new JsonObject { ["tools"] = new JsonArray(new JsonObject { ["name"] = "studio", ["description"] = "Run one GTC-Next command.\n" + string.Join("\n", Commands.Select(k => $"{k.Key}: {k.Value}")), ["inputSchema"] = new JsonObject { ["type"] = "object", ["properties"] = new JsonObject { ["cmd"] = new JsonObject { ["type"] = "string", ["enum"] = new JsonArray(Commands.Keys.Select(k => (JsonNode)k).ToArray()) } }, ["required"] = new JsonArray("cmd"), ["additionalProperties"] = true } }) }; break;
                case "tools/call": { string a; try { a = Call((m["params"]?["arguments"] ?? new JsonObject()).ToJsonString(), true); } catch (Exception e) { a = new JsonObject { ["ok"] = false, ["error"] = e.Message }.ToJsonString(); } res = new JsonObject { ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = a }), ["isError"] = a.StartsWith("{\"ok\":false") }; break; }
                default: err = new JsonObject { ["code"] = -32601, ["message"] = "Method not found" }; break;
            }
            var o = new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone() }; if (err != null) o["error"] = err; else o["result"] = res; w.WriteLine(o.ToJsonString());
        }
    }
}
