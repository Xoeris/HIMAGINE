using System.Text.Json;

namespace HIMAGINE.Shared;

public sealed record ProjectTemplate(
    string Id,
    string Name,
    string Category,
    int Width,
    int Height,
    double Fps,
    string Description);

public sealed record ImagineProjectInfo(
    string Name,
    string Path,
    int Width,
    int Height,
    double Fps,
    DateTime LastOpenedUtc,
    string TemplateId);

public static class ProjectStore
{
    public static readonly ProjectTemplate[] Templates =
    {
        new("ae-motion-1080", "Motion Graphics 1080p", "After Effects", 1920, 1080, 60, "Keyframe animation, speed ramps, 3D layers & glow effects"),
        new("resolve-grade-4k", "Cinema Grade 4K UHD", "DaVinci Resolve", 3840, 2160, 24, "Lift/Gamma/Gain color wheels, scopes, LUTs & film grain"),
        new("capcut-reel-916", "Vertical Reel 9:16", "CapCut Mobile", 1080, 1920, 60, "Fast cut timeline, auto captions, overlays & instant export"),
        new("hybrid-studio-2k", "Studio Master 1440p", "All-in-One", 2560, 1440, 60, "Full edit, motion graphics, audio mix & color finishing"),
    };

    private static string StorePath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HIMAGINE", "projects.json");

    public static List<ImagineProjectInfo> LoadRecent()
    {
        try
        {
            if (File.Exists(StorePath))
            {
                var json = File.ReadAllText(StorePath);
                var list = JsonSerializer.Deserialize<List<ImagineProjectInfo>>(json);
                if (list is { Count: > 0 }) return list;
            }
        }
        catch { }

        return new List<ImagineProjectInfo>
        {
            new("Voltrix Launch Trailer", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "HIMAGINE", "VoltrixLaunch.himagine"), 1920, 1080, 60, DateTime.UtcNow.AddHours(-2), "ae-motion-1080"),
            new("Cinema Color Study", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "HIMAGINE", "CinemaGrade.himagine"), 3840, 2160, 24, DateTime.UtcNow.AddDays(-1), "resolve-grade-4k"),
            new("Social Reel Cut", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "HIMAGINE", "SocialReel.himagine"), 1080, 1920, 60, DateTime.UtcNow.AddDays(-3), "capcut-reel-916"),
        };
    }

    public static void SaveRecent(IEnumerable<ImagineProjectInfo> projects)
    {
        try
        {
            var dir = Path.GetDirectoryName(StorePath);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var json = JsonSerializer.Serialize(projects.Take(20).ToList(), new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(StorePath, json);
        }
        catch { }
    }
}
