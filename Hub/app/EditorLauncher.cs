using System.ComponentModel;
using System.Diagnostics;

namespace HIMAGINE.Hub;

public static class EditorLauncher
{
    /// <summary>Starts the editor: the one installed beside the Hub, or the one built in the source tree.</summary>
    public static bool Launch(params string[] args)
    {
        var name = OperatingSystem.IsWindows() ? "HIMAGINE.exe" : "HIMAGINE";
        var here = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(here, name),
            Path.GetFullPath(Path.Combine(here, "..", "..", "..", "..", "..", "..", "Editor", "app", "bin", "Debug", "net8.0", name)),
        };
        if (candidates.FirstOrDefault(File.Exists) is not { } editor) return false;
        var start = new ProcessStartInfo(editor) { UseShellExecute = false };
        foreach (var a in args) start.ArgumentList.Add(a);
        try { return Process.Start(start) is not null; }
        catch (Win32Exception) { return false; }
    }
}
