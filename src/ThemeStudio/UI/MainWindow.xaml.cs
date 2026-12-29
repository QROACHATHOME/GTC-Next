using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ThemeStudio.Engine;
using ThemeStudio.Services;
using WKey = System.Windows.Input.Key;

namespace ThemeStudio.UI;

public class LibItem { public ThemeEntry E = null!; public string Title { get; set; } = ""; public string Tags { get; set; } = ""; }

public record CatItem(string Name, int Count) { public override string ToString() => $"{(Name == "" ? "All categories" : Name)}  ({Count:N0})"; }
public partial class MainWindow : Window
{
    readonly Studio _s = new(); readonly Stage _stage; readonly Inspector _ins; readonly TextBlock _title = new() { FontSize = 15, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new(0, 0, 16, 0) }, _time = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 12, 0), FontFamily = new("Consolas"), FontSize = 14 };
    readonly Button _play, _undo, _redo, _save, _start, _pause; readonly Slider _vol = new() { Width = 120, Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center, IsMoveToPointEnabled = true, ToolTip = "Preview volume (does not change the export)" }; readonly CheckBox _mute = new() { Content = "Mute", MinWidth = 0, Margin = new(0, 0, 10, 0) }; bool _fill; readonly ControlServer _ctl; readonly bool _quitting = false; readonly Timeline _tl;

    public MainWindow()
    {
        InitializeComponent(); _stage = new(_s); StageHost.Child = _stage; _tl = new(_s); _tl.MenuAsked += TrackMenu; var tl = new DockPanel(); DockPanel.SetDock(_tl.Bar, Dock.Right); tl.Children.Add(_tl.Bar); tl.Children.Add(_tl); TlHost.Child = tl; _ins = new(_s, this); ElHost.Content = _ins.Element.Panel; ThHost.Content = _ins.Theme.Panel; ExHost.Content = _ins.Export.Panel;
        TopLeft.Children.Add(_title); _save = T.Btn("Save", Save, "Ctrl+S"); _undo = T.Btn("Undo", _s.Undo, "Ctrl+Z"); _redo = T.Btn("Redo", _s.Redo, "Ctrl+Y"); foreach (var b in new[] { _save, _undo, _redo }) TopLeft.Children.Add(b);
        TopRight.Children.Add(T.Btn("Open theme folder", () => { if (_s.Doc != null) Process.Start("explorer.exe", _s.Doc.Entry.Zip != "" ? $"/select,\"{_s.Doc.Entry.Zip}\"" : $"\"{_s.Doc.Entry.Folder}\""); })); TopRight.Children.Add(T.Btn("Settings", () => { if (Dialogs.Settings(this, _s.Set)) { _s.Rescan(); _ = _s.LoadLaunchBox(); } }));
        LibButtons.Children.Add(T.Btn("Add to queue", () => Queue(Lib.SelectedItems.Cast<LibItem>()), "Adds every selected theme. Shift-click or Ctrl-click to select several.", true)); LibButtons.Children.Add(T.Btn("New theme", NewTheme)); LibButtons.Children.Add(T.Btn("Clone theme", () => Clone(null), "Makes a copy of the open theme with all its files, so you can change it freely")); LibButtons.Children.Add(T.Btn("Rename", () => Rename(null), "F2 · Renames the open theme and its folder")); var lm = new ContextMenu(); var lc = new MenuItem { Header = "Clone theme…" }; lm.Items.Add(lc); lc.Click += (_, _) => Clone(_libHit); var lr = new MenuItem { Header = "Rename theme…", InputGestureText = "F2" }; lm.Items.Add(lr); lr.Click += (_, _) => Rename(_libHit); var lk = new MenuItem { Header = "Category" }; lm.Items.Add(lk); lk.Items.Add(new MenuItem()); lm.Opened += (_, _) => FillCatMenu(lk); Cat.SelectionChanged += (_, _) => { if (_fill || Cat.SelectedItem is not CatItem c) return; _s.Set.ShowCategory = c.Name; Lib.SelectedItems.Clear(); FillLib(); if (Lib.SelectedItem != null) Lib.ScrollIntoView(Lib.SelectedItem); else if (Lib.Items.Count > 0) Lib.ScrollIntoView(Lib.Items[0]); }; Lib.ContextMenu = lm; Lib.PreviewMouseRightButtonDown += (_, e) => { _libHit = (ItemsControl.ContainerFromElement(Lib, (DependencyObject)e.OriginalSource) as ListBoxItem)?.Content as LibItem; e.Handled = true; }; Lib.ContextMenuOpening += (_, e) => { if (_libHit == null) e.Handled = true; }; LibButtons.Children.Add(T.Btn("Refresh", _s.Rescan)); foreach (Button b in LibButtons.Children) b.Margin = new(0, 0, 6, 6);
        _play = T.Btn("▶  Play", Toggle, "Space", true); _play.Width = 92; PlayHost.Children.Add(_play); PlayHost.Children.Add(T.Btn("■  Stop", () => { _s.Player.Pause(); _s.Player.Seek(0); }, "Stop and go back to the start")); PlayHost.Children.Add(_time);
        var loop = new CheckBox { Content = "Loop", MinWidth = 0, IsChecked = true, Margin = new(0, 0, 12, 0) }; loop.Click += (_, _) => _s.Player.Loop = loop.IsChecked == true; PlayHost.Children.Add(loop); var hd = new CheckBox { Content = "Handles", MinWidth = 0, IsChecked = true }; hd.Click += (_, _) => { _stage.ShowHandles = hd.IsChecked == true; _s.Player.Refresh(); }; PlayHost.Children.Add(hd);
        var q = new ComboBox { ItemsSource = new[] { "Auto", "540p", "720p", "1080p" }, SelectedItem = _s.Set.PreviewQuality, Margin = new(0, 0, 14, 0), ToolTip = "Preview sharpness" }; q.SelectionChanged += (_, _) => { _s.Set.PreviewQuality = (string)q.SelectedItem; PreviewSize(); }; VolHost.Children.Add(q); VolHost.Children.Add(_mute); VolHost.Children.Add(_vol); _vol.Value = _s.Set.PreviewVolume; _mute.IsChecked = _s.Set.PreviewMuted; _vol.ValueChanged += (_, e) => { _s.Player.Volume = e.NewValue * e.NewValue; _s.Set.PreviewVolume = e.NewValue; }; _s.Player.Volume = _vol.Value * _vol.Value; _mute.Click += (_, _) => _s.Player.Muted = _s.Set.PreviewMuted = _mute.IsChecked == true;
        BuildTimelineBar(); _start = T.Btn("Start", () => { if (_s.Queue.Paused || !_s.Queue.Active) _s.Queue.Start(); }, primary: true); _pause = T.Btn("Pause", () => { if (_s.Queue.Paused) _s.Queue.Start(); else _s.Queue.Pause(); }); QBar.Children.Add(_start); QBar.Children.Add(_pause); QBar.Children.Add(T.Btn("Stop selected", () => { foreach (var j in Jobs()) _s.Queue.Stop(j); }, "Stops the selected videos part-way and moves on to the next")); QBar.Children.Add(T.Btn("Stop all", _s.Queue.StopAll)); QBar.Children.Add(T.Btn("Try again", () => { foreach (var j in Jobs()) _s.Queue.Retry(j); })); QBar.Children.Add(T.Btn("Remove", () => { foreach (var j in Jobs()) if (j.State != JobState.Running) _s.Queue.Jobs.Remove(j); QChanged(); })); QBar.Children.Add(T.Btn("Clear finished", () => { foreach (var j in _s.Queue.Jobs.Where(j => j.State is JobState.Done or JobState.Stopped).ToList()) _s.Queue.Jobs.Remove(j); QChanged(); })); QBar.Children.Add(T.Btn("Play video", () => { if (Jobs().FirstOrDefault(j => File.Exists(j.Output)) is { } j) Process.Start(new ProcessStartInfo(j.Output) { UseShellExecute = true }); })); QBar.Children.Add(T.Btn("Open export folder", () => { Directory.CreateDirectory(_s.Set.OutputDir); Process.Start("explorer.exe", $"\"{_s.Set.OutputDir}\""); }));
        QList.ItemsSource = _s.Queue.Jobs; _s.Queue.Changed += QChanged; _s.Queue.Finished += _ => FillLib();
        _s.LibraryChanged += FillLib; _s.Opened += () => { FillTitle(); SelectInLib(); }; _s.Edited += FillTitle; _s.Message += m => Dispatcher.BeginInvoke(() => Status.Text = m); _s.Logged += m => Dispatcher.BeginInvoke(() => { LogBox.AppendText(m + "\n"); LogBox.ScrollToEnd(); });
        Search.TextChanged += (_, _) => { SearchHint.Visibility = Search.Text == "" ? Visibility.Visible : Visibility.Collapsed; FillLib(); }; Lib.SelectionChanged += (_, _) => { if (_fill) return; LibCountText(); var pick = Lib.SelectedItem as LibItem; if (Lib.SelectedItems.Count == 1 && pick != null && pick.E.Key != _s.Doc?.Entry.Key) OpenTheme(pick.E); }; Lib.MouseDoubleClick += (_, _) => _s.Player.Play(); _stage.Browse += Step; _ins.Resized += PreviewSize; SizeChanged += (_, _) => PreviewSize();
        var tick = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Normal, (_, _) => Tick(), Dispatcher); PreviewKeyDown += Keys; AllowDrop = true; Drop += Dropped; Closing += OnClosing; Loaded += (_, _) => { PreviewSize(); _s.Rescan(); if (_s.Themes.Count > 0 && _s.Doc == null) OpenTheme(_s.Themes[0]); _ = _s.LoadLaunchBox(); FirstRun(); }; _ctl = new(_s, Dispatcher); _ctl.Start(); QChanged();
    }
    /// <summary>Shows Settings once on a new installation, and offers to install ffmpeg when it is missing.</summary>
    void FirstRun()
    {
        if (!AppSettings.Exists && Dialogs.Settings(this, _s.Set, "Welcome to GTC-Next. Check these folders; you can change them later under Settings.")) { try { Directory.CreateDirectory(_s.Set.ThemesRoot); Directory.CreateDirectory(_s.Set.OutputDir); AddSamples(_s.Set.ThemesRoot); } catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { _s.Say("A folder could not be made: " + e.Message); } _s.Rescan(); if (_s.Themes.Count > 0 && _s.Doc == null) OpenTheme(_s.Themes[0]); _ = _s.LoadLaunchBox(); }
        if (!Media.FFmpeg.Ready) { _s.Say("ffmpeg.exe was not found. Videos cannot be shown or exported until it is installed."); Dialogs.GetFFmpeg(this); if (Media.FFmpeg.Ready) _s.Say("ffmpeg is ready."); }
    }
    /// <summary>Copies the example theme into an empty themes folder, so there is something to try.</summary>
    static void AddSamples(string root)
    {
        var src = Path.Combine(AppContext.BaseDirectory, "Samples"); if (!Directory.Exists(src) || Directory.EnumerateFileSystemEntries(root).Any()) return;
        foreach (var d in Directory.GetDirectories(src)) { var to = Directory.CreateDirectory(Path.Combine(root, Path.GetFileName(d))).FullName; foreach (var f in Directory.GetFiles(d)) File.Copy(f, Path.Combine(to, Path.GetFileName(f))); }
    }
    IEnumerable<ExportJob> Jobs() => QList.SelectedItems.Count > 0 ? QList.SelectedItems.Cast<ExportJob>().ToList() : _s.Queue.Jobs.Where(j => j.State == JobState.Running).ToList();
    void OpenTheme(ThemeEntry e) { try { bool p = _s.Player.Playing; _s.Player.Pause(); _s.Open(e); if (p) _s.Player.Play(); } catch (Exception x) { _s.Say($"{e.Name} could not be opened: {x.Message}"); } }
    void Queue(IEnumerable<LibItem> l) { var a = l.ToList(); foreach (var i in a) _s.Enqueue(i.E); if (a.Count > 0) { Bottom.SelectedItem = QueueTab; if (!_s.Queue.Active) Status.Text = $"{a.Count} added. Press Start when you are ready."; } }
    void NewTheme() { if (Dialogs.Ask(this, "New theme", "Name (a folder with this name is made in your themes folder)") is { } n) try { var e = _s.NewTheme(n); string c = _s.Set.ShowCategory; if (c != "" && c != _s.CategoryOf(e)) { _s.SetCategory(new[] { e }, c); SelectInLib(); } } catch (Exception x) { _s.Say(x.Message); } }
    LibItem? _libHit;
    void FillCatMenu(MenuItem m)
    {
        var hit = _libHit; m.Items.Clear(); if (hit == null) return; var l = Lib.SelectedItems.Contains(hit) ? Lib.SelectedItems.Cast<LibItem>().Select(i => i.E).ToList() : new List<ThemeEntry> { hit.E }; m.Header = l.Count > 1 ? $"Category for {l.Count} themes" : "Category"; var now = l.Select(_s.CategoryOf).Distinct().ToList();
        void I(string n, Action a, bool on = false) { var i = new MenuItem { Header = n.Replace("_", "__"), IsChecked = on }; i.Click += (_, _) => { a(); SelectInLib(); }; m.Items.Add(i); }
        I("New category…", () => { if (Dialogs.Ask(this, "New category", l.Count > 1 ? $"Name of the category for these {l.Count} themes" : "Name of the category") is { } n) _s.SetCategory(l, n); }); I("Automatic (LaunchBox platform)", () => _s.SetCategory(l, "")); m.Items.Add(new Separator());
        foreach (var (n, _) in _s.Categories()) I(n, () => _s.SetCategory(l, n), now.Count == 1 && now[0] == n);
    }
    void FillCats()
    {
        var l = _s.Categories().Select(c => new CatItem(c.Name, c.Count)).ToList(); l.Insert(0, new("", _s.Themes.Count)); string show = _s.Set.ShowCategory;
        // the platforms are only known once LaunchBox has been read, so an unknown choice stays listed until then
        if (l.All(c => c.Name != show)) { if (_s.Lb == null && _s.Set.LaunchBox != "") l.Add(new(show, 0)); else _s.Set.ShowCategory = show = ""; }
        Cat.ItemsSource = l; Cat.SelectedItem = l.First(c => c.Name == show);
    }
    void Clone(LibItem? i)
    {
        var e = i?.E ?? _s.Doc?.Entry; if (e == null || Dialogs.Ask(this, "Clone " + e.Name, "Name for the copy (all files are copied to a new folder)", _s.CloneName(e.Name)) is not { } n) return;
        Mouse.OverrideCursor = Cursors.Wait; try { _s.Player.Pause(); _s.CloneTheme(e, n); } catch (Exception x) { _s.Say("Not cloned: " + x.Message); } finally { Mouse.OverrideCursor = null; }
    }
    void Rename(LibItem? i)
    {
        var e = i?.E ?? _s.Doc?.Entry; if (e == null || Dialogs.Ask(this, "Rename " + e.Name, "New name (the theme's folder is renamed too)", e.Name) is not { } n || n == e.Name) return;
        try { _s.RenameTheme(e, n); } catch (Exception x) { _s.Say("Not renamed: " + x.Message); MessageBox.Show(this, x.Message, "Rename theme", MessageBoxButton.OK, MessageBoxImage.Information); }
    }
    void ReplaceImage(string id)
    {
        if (_s.Project.Layers.FirstOrDefault(l => l.Id == id) is not { } l || Dialogs.Files(this, Dialogs.Images, false, _pictures ?? _s.Doc?.Entry.Folder).FirstOrDefault() is not { } f) return;
        _pictures = Path.GetDirectoryName(f); try { _s.ReplaceImage(id, f); } catch (Exception x) { _s.Say("Not replaced: " + x.Message); MessageBox.Show(this, x.Message, "Replace image", MessageBoxButton.OK, MessageBoxImage.Information); }
    }
    string? _pictures;
    void TrackMenu(Layer? l, AudioClip? a)
    {
        var m = new ContextMenu(); void I(string n, Action f, string key = "") { var i = new MenuItem { Header = n, InputGestureText = key }; i.Click += (_, _) => f(); m.Items.Add(i); }
        if (l?.Kind is LayerKind.Image or LayerKind.Background) { I("Replace image…", () => ReplaceImage(l.Id)); m.Items.Add(new Separator()); }
        I("Duplicate", Duplicate, "Ctrl+D"); if (l != null) { I("Bring forward", () => Move(1)); I("Send back", () => Move(-1)); I(l.Visible ? "Hide" : "Show", () => _s.Edit(p => { if (p.Layers.FirstOrDefault(x => x.Id == l.Id) is { } q) q.Visible = !q.Visible; })); } else if (a != null) I(a.Muted ? "Unmute" : "Mute", () => _s.Edit(p => { if (p.Audio.FirstOrDefault(x => x.Id == a.Id) is { } q) q.Muted = !q.Muted; }));
        I("Delete", Delete, "Delete"); m.PlacementTarget = _tl; m.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint; m.IsOpen = true;
    }
    /// <summary>Leaves a number field first, so a half-typed value is not put back afterwards.</summary>
    void UndoRedo(Action a) { if (Keyboard.FocusedElement is TextBox && !_tl.Focus()) Keyboard.ClearFocus(); a(); }
    void Save() { if (_s.Doc != null) try { _s.Save(_s.Doc); FillLib(); } catch (Exception e) { _s.Say("Not saved: " + e.Message); } }
    void Toggle() { if (_s.Player.Playing) _s.Player.Pause(); else _s.Player.Play(); }
    void Step(int d) { if (Lib.Items.Count == 0) return; int i = Lib.Items.Cast<LibItem>().ToList().FindIndex(x => x.E.Key == _s.Doc?.Entry.Key); i = Math.Clamp(i + d, 0, Lib.Items.Count - 1); if (((LibItem)Lib.Items[i]).E.Key != _s.Doc?.Entry.Key) OpenTheme(((LibItem)Lib.Items[i]).E); }
    void PreviewSize() { var x = _s.Set.Export; double asp = x.W / (double)x.H; _stage.Aspect = asp; _stage.InvalidateVisual(); double scale = PresentationSource.FromVisual(this)?.CompositionTarget?.TransformToDevice.M11 ?? 1; int h = _s.Set.PreviewQuality switch { "540p" => 540, "720p" => 720, "1080p" => 1080, _ => (int)Math.Clamp(Math.Min(_stage.ActualHeight, _stage.ActualWidth / asp) * scale, 360, 1080) }; h = h / 2 * 2; _s.Player.SetSize((int)(h * asp) / 2 * 2, h); }

    void BuildTimelineBar()
    {
        var add = T.Btn("Add track  ▾", () => { }, primary: true); var m = new ContextMenu(); void I(string n, Action a, MenuItem? p = null) { var i = new MenuItem { Header = n }; i.Click += (_, _) => a(); ((ItemsControl?)p ?? m).Items.Add(i); }
        I("Picture…", () => { foreach (var f in Dialogs.Files(this, Dialogs.Images, true, _s.Doc?.Entry.Folder)) _s.AddLayer(_s.MakeLayer(LayerKind.Image, f)); }); I("Video…", () => { foreach (var f in Dialogs.Files(this, Dialogs.Videos, true, _s.Doc?.Entry.Folder)) _s.AddLayer(_s.MakeLayer(LayerKind.Video, f)); }); I("Text", () => _s.AddLayer(_s.MakeLayer(LayerKind.Text))); I("Sound…", () => { foreach (var f in Dialogs.Files(this, Dialogs.Sounds, true, _s.Doc?.Entry.Folder)) AddSound(f); }); I("Background…", () => { if (Dialogs.Files(this, "Pictures and videos|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp;*.mp4;*.webm;*.mov").FirstOrDefault() is { } f) _s.AddLayer(_s.MakeLayer(LayerKind.Background, f)); });
        var pm = new MenuItem { Header = "Particles" }; m.Items.Add(pm); foreach (var n in Particles.Presets.Keys) I(n, () => { var l = _s.MakeLayer(LayerKind.Particles); l.Particles = Particles.Presets[n](); l.Name = n; l.Y = Particles.PresetY(n); _s.AddLayer(l); }, pm);
        add.Click += (_, _) => { m.PlacementTarget = add; m.IsOpen = true; }; TlBar.Children.Add(add); TlBar.Children.Add(T.Btn("Duplicate", Duplicate, "Ctrl+D")); TlBar.Children.Add(T.Btn("Bring forward", () => Move(1))); TlBar.Children.Add(T.Btn("Send back", () => Move(-1))); TlBar.Children.Add(T.Btn("Delete", Delete, "Delete")); TlBar.Children.Add(new TextBlock { Text = "Ctrl+wheel zooms · Shift+wheel scrolls · hold Shift while dragging for fine steps", Foreground = T.Dim, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new(8, 0, 0, 0) });
    }
    void AddSound(string f) { var a = new AudioClip { Path = f, Name = Path.GetFileNameWithoutExtension(f), Start = Math.Round(_s.Player.Time, 2) }; _s.Edit(p => p.Audio.Add(a)); _s.Select("", a.Id); }
    void Duplicate() { if (_s.Layer is { } l) { var p = new Project(); p.Layers.Add(l); var c = p.Clone().Layers[0]; c.Id = Guid.NewGuid().ToString("N")[..8]; c.Name += " copy"; _s.AddLayer(c); } else if (_s.Audio is { } a) { AddSound(a.Path); string id = _s.SelAudio; _s.Edit(p => { var n = p.Audio.First(x => x.Id == id); n.Volume = a.Volume; n.TrimIn = a.TrimIn; n.Length = a.Length; n.FadeIn = a.FadeIn; n.FadeOut = a.FadeOut; n.Duck = a.Duck; }); } }
    void Delete() { string l = _s.SelLayer, a = _s.SelAudio; if (a != "") _s.Edit(p => p.Audio.RemoveAll(x => x.Id == a)); else if (l != "") _s.Edit(p => p.Layers.RemoveAll(x => x.Id == l)); _s.Select(""); }
    void Move(int d) { string id = _s.SelLayer; _s.Edit(p => { int i = p.Layers.FindIndex(l => l.Id == id), j = i + d; if (i < 0 || j < 0 || j >= p.Layers.Count) return; (p.Layers[i], p.Layers[j]) = (p.Layers[j], p.Layers[i]); }); }
    void Dropped(object o, DragEventArgs e) { if (_s.Doc == null || e.Data.GetData(DataFormats.FileDrop) is not string[] f) return; foreach (var x in f) { if (Media.FFmpeg.IsVideo(x)) _s.AddLayer(_s.MakeLayer(LayerKind.Video, x)); else if (Path.GetExtension(x).ToLowerInvariant() is ".mp3" or ".wav" or ".ogg" or ".flac" or ".m4a" or ".aac" or ".wma") AddSound(x); else if (Path.GetExtension(x).ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp" or ".gif" or ".bmp") _s.AddLayer(_s.MakeLayer(LayerKind.Image, x)); } }

    void Keys(object o, KeyEventArgs e)
    {
        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control), typing = Keyboard.FocusedElement is TextBox { IsReadOnly: false }, own = Keyboard.FocusedElement is TextBox { IsReadOnly: false, IsUndoEnabled: true };
        if (ctrl) { switch (e.Key) { case WKey.S: Save(); break; case WKey.Z when !own: UndoRedo(_s.Undo); break; case WKey.Y when !own: UndoRedo(_s.Redo); break; case WKey.D: Duplicate(); break; default: return; } e.Handled = true; return; }
        if (e.Key == WKey.F2) { Rename(null); e.Handled = true; return; } if (typing) return; switch (e.Key) { case WKey.Space: Toggle(); break; case WKey.Home: _s.Player.Seek(0); break; case WKey.OemComma: _s.Player.Pause(); _s.Player.Seek(_s.Player.Time - 1 / _s.Set.Export.Fps); break; case WKey.OemPeriod: _s.Player.Pause(); _s.Player.Seek(_s.Player.Time + 1 / _s.Set.Export.Fps); break; case WKey.Delete when Keyboard.FocusedElement is Timeline or Stage: Delete(); break; default: return; } e.Handled = true;
    }
    double _shown = -1, _shownLength = -1;
    void Tick() { double t = _s.Player.Time, d = _s.Duration; _play.Content = _s.Player.Playing ? "❚❚  Pause" : "▶  Play"; if (t != _shown || d != _shownLength) { _shown = t; _shownLength = d; _time.Text = $"{t,6:0.00} / {d:0.00} s"; if (!_s.Player.Playing) _ins.Element.Refresh(); } Perf.Text = _s.Player.Error != "" ? _s.Player.Error : (_s.Player.Playing ? $"{_s.Player.Fps:0} fps · " : "") + (_s.Player.Gpu ? "GPU" : "CPU"); }
    void FillTitle() { _title.Text = _s.Doc == null ? "No theme open" : _s.Doc.Entry.Name + (_s.Doc.Dirty ? " •" : ""); _save.IsEnabled = _s.Doc?.Dirty == true; int u = _s.Doc?.Undo.Count ?? 0, r = _s.Doc?.Redo.Count ?? 0; _undo.IsEnabled = u > 0; _redo.IsEnabled = r > 0; _undo.ToolTip = $"Ctrl+Z · {u} {(u == 1 ? "step" : "steps")} can be undone"; _redo.ToolTip = $"Ctrl+Y · {r} {(r == 1 ? "step" : "steps")} can be redone"; }
    void FillLib()
    {
        _fill = true; FillCats(); string cat = _s.Set.ShowCategory; var keep = Lib.SelectedItems.Cast<LibItem>().Select(i => i.E.Key).ToHashSet(); string f = Search.Text.Trim(); Lib.ItemsSource = _s.Themes.Where(t => (cat == "" || _s.CategoryOf(t) == cat) && (f == "" || t.Name.Contains(f, StringComparison.OrdinalIgnoreCase))).Select(t => new LibItem { E = t, Title = t.Name + (_s.IsDirty(t) ? " •" : ""), Tags = string.Join("  ", new[] { File.Exists(t.ProjectFile) ? "edited" : "", File.Exists(_s.Set.OutputFor(t.Name)) ? "exported" : "" }.Where(s => s != "")) }).ToList();
        foreach (LibItem i in Lib.Items) if (keep.Contains(i.E.Key) || (keep.Count == 0 && i.E.Key == _s.Doc?.Entry.Key)) Lib.SelectedItems.Add(i); _fill = false; LibCountText();
    }
    void LibCountText() => LibCount.Text = Lib.SelectedItems.Count > 1 ? $"{Lib.SelectedItems.Count} selected" : Lib.Items.Count == 1 ? "1 theme" : $"{Lib.Items.Count} themes";
    void SelectInLib() { _fill = true; var i = Lib.Items.Cast<LibItem>().FirstOrDefault(x => x.E.Key == _s.Doc?.Entry.Key); if (i != null && !Lib.SelectedItems.Contains(i)) { Lib.SelectedItems.Clear(); Lib.SelectedItem = i; Lib.ScrollIntoView(i); } _fill = false; LibCountText(); }
    void QChanged() { var j = _s.Queue.Jobs; int w = j.Count(x => x.State is JobState.Waiting or JobState.Running); QueueTab.Header = w > 0 ? $"Export queue ({w})" : "Export queue"; _start.IsEnabled = !_s.Queue.Active && w > 0; _pause.IsEnabled = _s.Queue.Active; _pause.Content = _s.Queue.Paused ? "Resume" : "Pause"; if (j.FirstOrDefault(x => x.State == JobState.Running) is { } r) Status.Text = $"Exporting {r.Name}: {r.Info}" + (w > 1 ? $" · {w - 1} waiting" : ""); else if (j.Count > 0 && w == 0) Status.Text = $"Queue finished: {j.Count(x => x.State == JobState.Done)} done, {j.Count(x => x.State == JobState.Failed)} failed"; }
    void OnClosing(object? o, CancelEventArgs e)
    {
        if (_quitting) return; if (_s.Queue.Jobs.Any(j => j.State == JobState.Running) && MessageBox.Show(this, "A video is still exporting. Stop it and close?", Title, MessageBoxButton.OKCancel) != MessageBoxResult.OK) { e.Cancel = true; return; }
        var u = _s.Unsaved.ToList(); if (u.Count > 0) { var r = MessageBox.Show(this, $"Save changes to {string.Join(", ", u.Take(6).Select(d => d.Entry.Name))}{(u.Count > 6 ? "…" : "")}?", Title, MessageBoxButton.YesNoCancel); if (r == MessageBoxResult.Cancel) { e.Cancel = true; return; } if (r == MessageBoxResult.Yes) foreach (var d in u) _s.Save(d); }
        _s.Queue.StopAll(); _s.Player.Pause(); for (int i = 0; i < 30 && _s.Queue.Jobs.Any(j => j.State == JobState.Running); i++) { Dispatcher.Invoke(() => { }, DispatcherPriority.Background); Thread.Sleep(100); } _s.Set.Save(); _ctl.Dispose(); _s.Player.Dispose(); _s.Forget();
    }
}
