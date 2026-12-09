using System.Diagnostics;

namespace HIMAGINE.Hub;

public static class EditorLauncher
{
    public static bool Launch(string? projectName = null, int width = 1920, int height = 1080, double fps = 60)
    {
        var baseDir = AppContext.BaseDirectory;
        var root = Path.GetFullPath(Path.Combine(baseDir, "..", "..", "..", "..", ".."));
        var editorProj = Path.Combine(root, "editor", "app", "HIMAGINE.csproj");
        var editorBin = Path.Combine(root, "editor", "app", "bin", "Debug", "net8.0", "HIMAGINE");
        if (OperatingSystem.IsWindows()) editorBin += ".exe";

        var args = $"--name \"{projectName ?? "Untitled Project"}\" --width {width} --height {height} --fps {fps}";
        try
        {
            if (File.Exists(editorBin))
            {
                Process.Start(new ProcessStartInfo(editorBin, args) { UseShellExecute = false });
                return true;
            }
            if (File.Exists(editorProj))
            {
                Process.Start(new ProcessStartInfo("dotnet", $"run --project \"{editorProj}\" -- {args}") { UseShellExecute = false });
                return true;
            }
        }
        catch { }
        return false;
    }
}
