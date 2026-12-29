using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ThemeStudio.Services;

public record LbGame(string Title, string Platform, string Rom);

/// <summary>Reads LaunchBox's library (never writes to its data files) and copies finished videos into its Theme Video folders.</summary>
public class LaunchBox
{
    readonly string _root; readonly Dictionary<string, string> _themeDirs = new(StringComparer.OrdinalIgnoreCase);
    public List<LbGame> Games { get; } = new();
    public IEnumerable<string> Platforms => Games.Select(g => g.Platform).Distinct().OrderBy(s => s);
    readonly Dictionary<string, List<LbGame>> _byKey = new();
    LaunchBox(string root) => _root = root;

    public static LaunchBox? Load(string root)
    {
        string data = Path.Combine(root, "Data", "Platforms"); if (!Directory.Exists(data)) return null;
        var lb = new LaunchBox(root); var gate = new object();
        try
        {
            foreach (var f in XDocument.Load(Path.Combine(root, "Data", "Platforms.xml")).Descendants("PlatformFolder").Where(f => (string?)f.Element("MediaType") == "Theme Video"))
                lb._themeDirs[(string?)f.Element("Platform") ?? ""] = (string?)f.Element("FolderPath") ?? "";
        }
        catch (Exception) { }
        Parallel.ForEach(Directory.GetFiles(data, "*.xml"), f =>
        {
            var l = new List<LbGame>();
            try
            {
                using var r = XmlReader.Create(new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), new XmlReaderSettings { CheckCharacters = false });
                string title = "", app = ""; bool game = false; r.MoveToContent(); r.Read();
                while (!r.EOF)
                {
                    if (r.NodeType == XmlNodeType.Element && r.Depth == 1) { game = r.Name == "Game"; if (!game) { r.Skip(); continue; } title = app = ""; }
                    else if (game && r.NodeType == XmlNodeType.Element && r.Depth == 2 && r.Name is "Title" or "ApplicationPath") { bool ti = r.Name == "Title"; var v = r.ReadElementContentAsString(); if (ti) title = v; else app = v; continue; }
                    else if (game && r.NodeType == XmlNodeType.EndElement && r.Depth == 1) { if (title != "") l.Add(new(title, Path.GetFileNameWithoutExtension(f), Stem(app))); }
                    r.Read();
                }
            }
            catch (Exception) { }
            lock (gate) lb.Games.AddRange(l);
        });
        foreach (var g in lb.Games) foreach (var k in new[] { Norm(g.Title), Norm(g.Rom) }.Distinct().Where(k => k.Length > 1)) { if (!lb._byKey.TryGetValue(k, out var q)) lb._byKey[k] = q = new(); q.Add(g); }
        return lb;
    }
    static string Stem(string p) { int i = p.LastIndexOfAny(new[] { '\\', '/' }); p = p[(i + 1)..]; int d = p.LastIndexOf('.'); return d > 0 ? p[..d] : p; }
    public static string Norm(string s)
    {
        s = Regex.Replace(s.ToLowerInvariant(), @"[\(\[].*?[\)\]]", ""); s = Regex.Replace(s, @"\b(the|and)\b", "");
        var b = new StringBuilder(); foreach (var c in s) if (char.IsLetterOrDigit(c)) b.Append(c); return b.ToString();
    }
    HashSet<string>? _platforms;
    /// <summary>The platform in brackets at the end of a theme name, such as "Hexa (Arcade)".</summary>
    public string? PlatformIn(string name) => Regex.Match(name, @"\(([^()]+)\)$") is { Success: true } m && (_platforms ??= new(Platforms, StringComparer.OrdinalIgnoreCase)).TryGetValue(m.Groups[1].Value, out var p) ? p : null;
    /// <summary>Exact title or ROM-name matches only. A guess that could overwrite the wrong game's video is worse than none.</summary>
    public List<LbGame> Match(params string[] names) => names.Select(Norm).Where(n => n != "").SelectMany(n => _byKey.TryGetValue(n, out var l) ? l : new()).Distinct().ToList();

    public static string FileTitle(string t) => Regex.Replace(t, @"[<>:""/\\|?*']", "_").Trim().TrimEnd('.');
    public string ThemeDir(string platform)
    {
        var d = _themeDirs.TryGetValue(platform, out var x) && x != "" ? x : Path.Combine("Videos", FileTitle(platform), "Theme");
        return Path.IsPathRooted(d) ? d : Path.Combine(_root, d);
    }
    public static IEnumerable<string> Existing(string dir, string title)
    {
        if (!Directory.Exists(dir)) return Array.Empty<string>();
        var rx = new Regex("^" + Regex.Escape(FileTitle(title)) + @"(-\d{2})?$", RegexOptions.IgnoreCase);
        return Directory.GetFiles(dir).Where(f => Media.FFmpeg.IsVideo(f) && rx.IsMatch(Path.GetFileNameWithoutExtension(f))).OrderBy(f => f);
    }
    public string Send(string video, LbTarget t, string mode, string backupDir) => Place(video, ThemeDir(t.Platform), FileTitle(t.Title), "-01", mode, Path.Combine(backupDir, FileTitle(t.Platform)));

    /// <summary>Copies to a front-end folder. An existing video is never destroyed: it is moved to the backup folder first.</summary>
    public static string Place(string video, string dir, string title, string suffix, string mode, string backup)
    {
        Directory.CreateDirectory(dir); var old = Existing(dir, title).ToList(); string dst = Path.Combine(dir, title + suffix + ".mp4");
        if (old.Count > 0)
        {
            if (mode == "Skip") return "";
            if (mode.StartsWith("Keep")) { for (int i = 2; File.Exists(dst); i++) dst = Path.Combine(dir, $"{title}-{i:00}.mp4"); }
            else dst = Path.ChangeExtension(old[0], ".mp4");
        }
        string tmp = dst + ".copying"; File.Copy(video, tmp, true);
        if (old.Count > 0 && mode.StartsWith("Replace"))
        {
            Directory.CreateDirectory(backup);
            string b = Path.Combine(backup, Path.GetFileNameWithoutExtension(old[0]) + DateTime.Now.ToString(" yyyy-MM-dd HHmmss") + Path.GetExtension(old[0])); File.Move(old[0], b);
        }
        File.Move(tmp, dst); return dst;
    }
}
