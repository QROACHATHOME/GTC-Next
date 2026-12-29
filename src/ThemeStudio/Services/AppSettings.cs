using System.IO;
using System.Text.Json;
using ThemeStudio.Media;

namespace ThemeStudio.Services;

public class LbTarget { public string Platform = "", Title = "", Rom = ""; }

public class AppSettings
{
    /// <summary>A UserData folder beside the app makes it portable; otherwise settings go to the Windows user profile.</summary>
    public static readonly string Dir = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "UserData")) ? Path.Combine(AppContext.BaseDirectory, "UserData") : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "GTC-Next");
    static string Home(Environment.SpecialFolder f, params string[] sub) => Path.Combine(new[] { Environment.GetFolderPath(f) }.Concat(sub).ToArray());
    /// <summary>LaunchBox in its usual places: the user folder, or the top of any fixed drive.</summary>
    static string FindLaunchBox()
    {
        var c = new List<string> { Home(Environment.SpecialFolder.UserProfile, "LaunchBox") };
        try { c.AddRange(DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => Path.Combine(d.Name, "LaunchBox"))); } catch (IOException) { }
        return c.FirstOrDefault(d => File.Exists(Path.Combine(d, "LaunchBox.exe"))) ?? "";
    }
    static string FilePath => Path.Combine(Dir, "settings.json");
    public static bool Exists => File.Exists(FilePath);
    public string ThemesRoot = Home(Environment.SpecialFolder.MyDocuments, "GTC-Next", "Themes"), OutputDir = Home(Environment.SpecialFolder.MyVideos, "GTC-Next"), FFmpeg = "", LaunchBox = "", HyperSpin2 = "";
    public string Hs2System = "";
    public string NameSuffix = "_FULL";
    public ExportSettings Export = new();
    public double PreviewVolume = .7; public bool PreviewMuted; public string PreviewQuality = "Auto";
    public bool SendToLaunchBox, SendToHs2; public string IfExists = "Replace (keep a backup)";
    public static readonly string[] ExistsModes = { "Replace (keep a backup)", "Keep both (next number)", "Skip" };
    public int Parallel = 1;
    public Dictionary<string, LbTarget> Targets = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Categories the user chose, by theme. Themes without one are sorted by LaunchBox platform.</summary>
    public Dictionary<string, string> Categories = new(StringComparer.OrdinalIgnoreCase); public string ShowCategory = "";

    public static AppSettings Load()
    {
        AppSettings s; try { s = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath), Engine.Project.Json) ?? new(); } catch { s = new() { LaunchBox = FindLaunchBox() }; }
        s.Targets = new(s.Targets, StringComparer.OrdinalIgnoreCase); s.Categories = new(s.Categories ?? new(), StringComparer.OrdinalIgnoreCase); s.ShowCategory ??= "";
        if (!File.Exists(s.FFmpeg)) s.FFmpeg = Media.FFmpeg.Find();
        Media.FFmpeg.Exe = s.FFmpeg; return s;
    }
    public void Save()
    {
        Directory.CreateDirectory(Dir); File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(this, Engine.Project.Json)); File.Move(FilePath + ".tmp", FilePath, true); Media.FFmpeg.Exe = FFmpeg;
    }
    public string OutputFor(string name) => Path.Combine(OutputDir, name + NameSuffix + ".mp4");
}
