using System.IO;
using ThemeStudio.Engine;

namespace ThemeStudio.Services;

/// <summary>One picture swapped on disk: the original is renamed as a backup and the new one takes its place. Can be taken back and done again.</summary>
public class FileSwap
{
    public string Original { get; private set; } public string Backup { get; private set; } public string Target { get; private set; } readonly string _parked; string _incoming, _projectFile;
    public FileSwap(string original, string target, string incoming, string projectFile)
    {
        Original = original; Target = target; _incoming = incoming; _projectFile = projectFile; Backup = ThemeFiles.Free(Path.Combine(Path.GetDirectoryName(original)!, Path.GetFileNameWithoutExtension(original) + ".backup" + Path.GetExtension(original)));
        _parked = Path.Combine(Path.GetTempPath(), "gtc-next_" + Guid.NewGuid().ToString("N") + Path.GetExtension(target));
    }
    /// <summary>The theme folder was renamed.</summary>
    public void Rebase(Func<string, string> f) { Original = f(Original); Backup = f(Backup); Target = f(Target); _projectFile = f(_projectFile); }
    public void Do()
    {
        Move(Original, Backup); try { Move(_incoming, Target); } catch { Move(Backup, Original); throw; }
        _incoming = _parked; Saved(Original, Target);
    }
    public void Undo()
    {
        Move(Target, _parked); try { Move(Backup, Original); } catch { Move(_parked, Target); throw; }
        Saved(Target, Original);
    }
    /// <summary>The picture taken away by an undo is only needed while it can be redone.</summary>
    public void Discard() { try { File.Delete(_parked); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } }
    /// <summary>The saved project must never name a file that is gone, even if the user does not save again.</summary>
    void Saved(string from, string to)
    {
        if (from.Equals(to, StringComparison.OrdinalIgnoreCase) || !File.Exists(_projectFile)) return;
        var p = Project.Load(_projectFile); p.MapPaths(x => x.Equals(from, StringComparison.OrdinalIgnoreCase) ? to : x); p.Save(_projectFile);
    }
    // the preview may be reading the picture at this moment
    static void Move(string a, string b) { for (int i = 0; ; i++) try { File.Move(a, b); return; } catch (IOException) when (i < 8 && File.Exists(a) && !File.Exists(b)) { Thread.Sleep(50); } }
}

public static class ThemeFiles
{
    public static string Free(string path)
    {
        string dir = Path.GetDirectoryName(path)!, stem = Path.GetFileNameWithoutExtension(path), ext = Path.GetExtension(path); var p = path; for (int i = 2; File.Exists(p); i++) p = Path.Combine(dir, stem + i + ext); return p;
    }
    public static bool Inside(string file, string folder) => Project.Tidy(file).StartsWith(Project.Tidy(folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>Copies a theme's files to a new folder and returns the project with its paths pointing at the copies.</summary>
    public static Project Copy(string from, string to, Project p)
    {
        // when the theme is the themes folder itself, its subfolders are other themes
        var files = Directory.GetFiles(from, "*", Inside(to, from) ? SearchOption.TopDirectoryOnly : SearchOption.AllDirectories);
        foreach (var f in files)
        {
            var rel = Path.GetRelativePath(from, f); if (rel.Equals("ThemeStudio.json", StringComparison.OrdinalIgnoreCase)) continue;
            var dst = Path.Combine(to, rel); Directory.CreateDirectory(Path.GetDirectoryName(dst)!); File.Copy(f, dst);
        }
        var c = p.Clone(); c.MapPaths(x => Inside(x, from) && File.Exists(Path.Combine(to, Path.GetRelativePath(from, x))) ? Path.Combine(to, Path.GetRelativePath(from, x)) : x); return c;
    }

    /// <summary>Keeps the new picture where the old one was: its visible part is centred on, and fits inside, the old visible part.
    /// A picture with the same pixel size is left alone, because it was made to fit.</summary>
    public static void FitLike(Layer old, Layer now)
    {
        if (now.Kind != LayerKind.Image || old.SheetCols * old.SheetRows > 1 || ImageInfo.Get(now.Source) is not { } b) return;
        var a = old.Frames.Count > 0 ? null : ImageInfo.Get(old.Source); if (a == null && old.Frames.Count == 0) return; if (a != null && a.W == b.W && a.H == b.H) return;
        var (w, h) = Geometry.Size(old); var o = Geometry.Opaque(old); var n = Geometry.Opaque(now); double k = Math.Min(o.Width * w / (n.Width * b.W), o.Height * h / (n.Height * b.H)); if (!(k > 0) || double.IsInfinity(k)) return;
        now.W = Math.Round(b.W * k, 2); now.H = Math.Round(b.H * k, 2);
        if (old.AnchorX != .5 || old.AnchorY != .5 || old.RotX != 0 || old.RotY != 0 || old.SkewX != 0 || old.SkewY != 0) return;
        double x = ((o.MidX - .5) * w - (n.MidX - .5) * now.W) * old.Scale * old.ScaleX, y = ((o.MidY - .5) * h - (n.MidY - .5) * now.H) * old.Scale * old.ScaleY, r = old.Rotation * Math.PI / 180, dx = Math.Round(x * Math.Cos(r) - y * Math.Sin(r), 2), dy = Math.Round(x * Math.Sin(r) + y * Math.Cos(r), 2);
        now.X += dx; now.Y += dy; if (now.Keys.TryGetValue("X", out var kx)) foreach (var q in kx) q.V += dx; if (now.Keys.TryGetValue("Y", out var ky)) foreach (var q in ky) q.V += dy;
    }
}
