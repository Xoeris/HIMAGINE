using Avalonia;

namespace HIMAGINE.Editor;

/// <summary>
/// HIMAGINE [--project id | --new] [--import file]... Development aids: --export out.mp4 and --snapshot window.png
/// do that once the project is open, then quit.
/// </summary>
internal static class Program
{
    public static string? ProjectId { get; private set; }
    public static bool IsNew { get; private set; }
    /// <summary>The shape a template asked for; null takes it from the first video.</summary>
    public static bool? Portrait { get; private set; }
    public static List<string> ImportPaths { get; } = new();
    /// <summary>What a development aid wants done once the window is open.</summary>
    public static Func<EditorWindow, Task>? Run { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        string? export = null, snapshot = null;
        for (var i = 0; i < args.Length; i++)
        {
            var value = i + 1 < args.Length ? args[i + 1] : null;
            if (args[i] == "--new") IsNew = true;
            else if (args[i] == "--portrait") Portrait = true;
            else if (args[i] == "--landscape") Portrait = false;
            else if (value is null) continue;
            else if (args[i] == "--project") ProjectId = value;
            else if (args[i] == "--import") ImportPaths.Add(value);
            else if (args[i] == "--export") export = value;
            else if (args[i] == "--snapshot") snapshot = value;
        }
        if (export is not null || snapshot is not null)
            Run = async window =>
            {
                if (export is not null) await window.ExportTo(export);
                if (snapshot is not null)
                {
                    await Task.Delay(3000);
                    window.Snapshot(snapshot);
                }
                window.Close();
            };
        // As with HENGINE, the editor starts from the Hub. Run on its own, it opens the Hub instead.
        if (Run is null && Environment.GetEnvironmentVariable("HIMAGINE_FROM_HUB") != "1"
            && Environment.GetEnvironmentVariable("HIMAGINE_ALLOW_DIRECT") != "1" && HubLauncher.Show())
            return;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new X11PlatformOptions { WmClass = "HIMAGINE", EnableDrawnDecorations = true })
            .WithInterFont()
            .LogToTrace();
}
