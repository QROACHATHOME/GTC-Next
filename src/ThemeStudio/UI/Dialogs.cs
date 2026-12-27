using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using Microsoft.Win32;
using ThemeStudio.Services;

namespace ThemeStudio.UI;

static class Dialogs
{
    [StructLayout(LayoutKind.Sequential)] struct CC { public int size; public IntPtr owner, inst; public int rgb; public IntPtr cust; public int flags; public IntPtr data, hook, tmpl; }
    [DllImport("comdlg32", EntryPoint = "ChooseColorW")] static extern bool ChooseColor(ref CC c);
    static readonly IntPtr Custom = Marshal.AllocHGlobal(64);
    public static string? PickColor(Window w, string cur)
    {
        Color c; try { c = (Color)ColorConverter.ConvertFromString(cur); } catch { c = Colors.White; }
        var cc = new CC { size = Marshal.SizeOf<CC>(), owner = new WindowInteropHelper(w).Handle, rgb = c.R | c.G << 8 | c.B << 16, cust = Custom, flags = 3 };
        return ChooseColor(ref cc) ? $"#{cc.rgb & 255:X2}{cc.rgb >> 8 & 255:X2}{cc.rgb >> 16 & 255:X2}" : null;
    }
    public const string Images = "Pictures|*.png;*.jpg;*.jpeg;*.webp;*.gif;*.bmp", Videos = "Videos|*.mp4;*.mov;*.mkv;*.webm;*.avi;*.flv;*.m4v;*.wmv", Sounds = "Sounds|*.mp3;*.wav;*.ogg;*.flac;*.m4a;*.aac;*.wma;*.mp4";
    public static string[] Files(Window w, string filter, bool multi = false, string? dir = null) { var d = new OpenFileDialog { Filter = filter + "|All files|*.*", Multiselect = multi, InitialDirectory = dir ?? "" }; return d.ShowDialog(w) == true ? d.FileNames : Array.Empty<string>(); }
    public static string? Folder(Window w, string start) { var d = new OpenFolderDialog { InitialDirectory = System.IO.Directory.Exists(start) ? start : "" }; return d.ShowDialog(w) == true ? d.FolderName : null; }

    static Window Make(Window owner, string title, double width, UIElement body) => new() { Owner = owner, Title = title, Width = width, SizeToContent = SizeToContent.Height, WindowStartupLocation = WindowStartupLocation.CenterOwner, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, Background = T.Panel, Content = new Border { Padding = new(18), Child = body } };
    static StackPanel Buttons(Window w, string ok, Func<bool> accept)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new(0, 16, 0, 0) };
        var o = T.Btn(ok, () => { if (accept()) w.DialogResult = true; }, primary: true); o.IsDefault = true; var c = T.Btn("Cancel", () => { }); c.IsCancel = true; p.Children.Add(o); p.Children.Add(c); return p;
    }
    /// <summary>ffmpeg is not shipped with the app; this installs it with winget, or opens its download page.</summary>
    public static void GetFFmpeg(Window owner)
    {
        const string page = "https://ffmpeg.org/download.html"; static void Open(string f, params string[] a) { var i = new System.Diagnostics.ProcessStartInfo(f) { UseShellExecute = true }; foreach (var x in a) i.ArgumentList.Add(x); System.Diagnostics.Process.Start(i)?.Dispose(); }
        var s = new StackPanel(); var w = Make(owner, "ffmpeg is needed", 520, s); var note = new TextBlock { Foreground = T.Dim, TextWrapping = TextWrapping.Wrap, Margin = new(0, 10, 0, 0) };
        s.Children.Add(new TextBlock { Text = "GTC-Next uses ffmpeg, a free video tool, to play and export videos. It is installed separately.", TextWrapping = TextWrapping.Wrap }); s.Children.Add(note);
        var p = new WrapPanel { Margin = new(0, 14, 0, 0) }; s.Children.Add(p);
        p.Children.Add(T.Btn("Install with winget", () => { try { Open("winget", "install", "--id", "Gyan.FFmpeg", "-e"); note.Text = "Installing in the other window. When it has finished, press Check again."; } catch (System.ComponentModel.Win32Exception) { note.Text = "winget is not on this PC. Use the download page instead."; } }, primary: true));
        p.Children.Add(T.Btn("Download page", () => { Open(page); note.Text = "After unpacking it, choose ffmpeg.exe under Settings."; }));
        p.Children.Add(T.Btn("Check again", () => { var f = Media.FFmpeg.Find(); if (f == "") { note.Text = "Not found yet. If it is installed, choose ffmpeg.exe under Settings."; return; } Media.FFmpeg.Exe = f; w.DialogResult = true; }));
        var c = T.Btn("Later", () => { }); c.IsCancel = true; p.Children.Add(c); w.ShowDialog();
    }
    public static string? Ask(Window owner, string title, string label, string value = "")
    {
        var s = new StackPanel(); s.Children.Add(new TextBlock { Text = label, Foreground = T.Dim, Margin = new(0, 0, 0, 6) }); var b = new TextBox { Text = value }; s.Children.Add(b); var w = Make(owner, title, 420, s);
        s.Children.Add(Buttons(w, "OK", () => b.Text.Trim() != "")); w.Loaded += (_, _) => { b.Focus(); b.SelectAll(); }; return w.ShowDialog() == true ? b.Text.Trim() : null;
    }
    public static LbTarget? PickGame(Window owner, LaunchBox lb, string query)
    {
        var s = new StackPanel(); var q = new TextBox { Text = query, Margin = new(0, 0, 0, 8) }; var l = new ListView { Height = 340 }; s.Children.Add(new TextBlock { Text = "Search by title or ROM name", Foreground = T.Dim, Margin = new(0, 0, 0, 6) }); s.Children.Add(q); s.Children.Add(l); var w = Make(owner, "Choose the LaunchBox game", 560, s);
        void Fill()
        {
            var n = LaunchBox.Norm(q.Text); l.Items.Clear(); if (n.Length < 2) return;
            foreach (var g in lb.Games.Where(g => LaunchBox.Norm(g.Title).Contains(n) || LaunchBox.Norm(g.Rom).Contains(n)).OrderBy(g => g.Title.Length).ThenBy(g => g.Title).Take(300)) l.Items.Add(new ListViewItem { Tag = g, Content = $"{g.Title}   ·   {g.Platform}   ·   {g.Rom}" });
            if (l.Items.Count > 0) l.SelectedIndex = 0;
        }
        q.TextChanged += (_, _) => Fill(); Fill(); s.Children.Add(Buttons(w, "Use this game", () => l.SelectedItem != null)); l.MouseDoubleClick += (_, _) => { if (l.SelectedItem != null) w.DialogResult = true; }; w.Loaded += (_, _) => q.Focus();
        return w.ShowDialog() == true && l.SelectedItem is ListViewItem { Tag: LbGame x } ? new() { Platform = x.Platform, Title = x.Title, Rom = x.Rom } : null;
    }
    public static bool Settings(Window owner, AppSettings a, string intro = "")
    {
        var s = new StackPanel(); var w = Make(owner, "Settings", 620, s); var get = new List<Action>(); if (intro != "") s.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, Margin = new(0, 0, 0, 8) });
        void Path(string label, string v, Action<string> set, bool file = false)
        {
            s.Children.Add(new TextBlock { Text = label, Foreground = T.Dim, Margin = new(0, 6, 0, 4) }); var d = new DockPanel(); var b = new TextBox { Text = v }; var x = T.Btn("Browse…", () => { var r = file ? Files(w, "ffmpeg|ffmpeg.exe").FirstOrDefault() : Folder(w, b.Text); if (r != null) b.Text = r; }); x.Margin = new(6, 0, 0, 0);
            DockPanel.SetDock(x, Dock.Right); d.Children.Add(x); d.Children.Add(b); s.Children.Add(d); get.Add(() => set(b.Text.Trim().Trim('"')));
        }
        Path("Themes folder", a.ThemesRoot, v => a.ThemesRoot = v); Path("Export folder", a.OutputDir, v => a.OutputDir = v); Path("ffmpeg.exe", a.FFmpeg, v => a.FFmpeg = v, true); Path("LaunchBox folder (blank if not used)", a.LaunchBox, v => a.LaunchBox = v); Path("HyperSpin 2 folder that contains Media (blank if not used)", a.HyperSpin2, v => a.HyperSpin2 = v);
        s.Children.Add(new TextBlock { Text = "Export file name ending", Foreground = T.Dim, Margin = new(0, 6, 0, 4) }); var suf = new TextBox { Text = a.NameSuffix }; s.Children.Add(suf); get.Add(() => a.NameSuffix = suf.Text);
        s.Children.Add(Buttons(w, "Save", () => { foreach (var g in get) g(); a.Save(); return true; })); return w.ShowDialog() == true;
    }
}
