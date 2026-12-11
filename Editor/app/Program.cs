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
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new X11PlatformOptions { WmClass = "HIMAGINE", EnableDrawnDecorations = true })
            .WithInterFont()
            .LogToTrace();
}
