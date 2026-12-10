using Avalonia;

namespace HIMAGINE.Editor;

internal static class Program
{
    public static string ProjectName { get; private set; } = "HIMAGINE Studio";
    public static int CompWidth { get; private set; } = 1920;
    public static int CompHeight { get; private set; } = 1080;
    public static double CompFps { get; private set; } = 60.0;
    public static List<string> ImportPaths { get; } = new();
    public static string? ExportPath { get; private set; }
    public static string? SnapshotPath { get; private set; }

    [STAThread]
    public static void Main(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--name") ProjectName = args[i + 1];
            else if (args[i] == "--width" && int.TryParse(args[i + 1], out var w)) CompWidth = w;
            else if (args[i] == "--height" && int.TryParse(args[i + 1], out var h)) CompHeight = h;
            else if (args[i] == "--export") ExportPath = args[i + 1];
            else if (args[i] == "--snapshot") SnapshotPath = args[i + 1];
            else if (args[i] == "--import") ImportPaths.Add(args[i + 1]);
            else if (args[i] == "--fps" && double.TryParse(args[i + 1], out var f)) CompFps = f;
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
