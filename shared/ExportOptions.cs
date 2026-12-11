using System.Text.Json;
using HLIB.Imaging;

namespace HIMAGINE.Shared;

/// <summary>What to export: a step on each of HLIB's scales, kept between projects.</summary>
public sealed record ExportOptions(int ResolutionStep = 2, int FrameRateStep = 2, int ChosenMbpsStep = -1, bool OpticalFlow = false)
{
    public int ShortSide => Editing.Resolution(ResolutionStep);
    public int FrameRate => Editing.FrameRate(FrameRateStep);
    /// <summary>A <see cref="ChosenMbpsStep"/> of -1 follows what suits the resolution and frame rate.</summary>
    public int RecommendedMbpsStep => Editing.RecommendedMbpsStep(ShortSide, FrameRate);
    public int MbpsStep => ChosenMbpsStep < 0 ? RecommendedMbpsStep : ChosenMbpsStep;
    public int Mbps => Editing.Mbps(MbpsStep);

    public static string ResolutionName(int step) => Editing.Resolution(step) switch
    {
        1440 => "2k",
        2160 => "4k",
        var side => $"{side}p",
    };

    private static string Store => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "HIMAGINE", "export.json");

    public static ExportOptions Load()
    {
        try { return File.Exists(Store) ? JsonSerializer.Deserialize<ExportOptions>(File.ReadAllText(Store)) ?? new() : new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Store)!);
            File.WriteAllText(Store, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine(e.Message); }
    }
}
