using System.ComponentModel;
using System.Diagnostics;

namespace HIMAGINE.Hub;

public static class EditorLauncher
{
    /// <summary>Starts the editor: the one installed beside the Hub, or the one built in the source tree.</summary>
    public static bool Launch(params string[] args)
    {
        if (Find() is not { } editor) return false;
        var start = new ProcessStartInfo(editor) { UseShellExecute = false };
        // Tells the editor it was started the right way.
        start.Environment["HIMAGINE_FROM_HUB"] = "1";
        foreach (var a in args) start.ArgumentList.Add(a);
        try { return Process.Start(start) is not null; }
        catch (Win32Exception) { return false; }
    }

    public static string? Find()
    {
        var name = OperatingSystem.IsWindows() ? "HIMAGINE.exe" : "HIMAGINE";
        var here = AppContext.BaseDirectory;
        var candidates = new[]
        {
            Path.Combine(here, name),
            Path.GetFullPath(Path.Combine(here, "..", "..", "..", "..", "..", "..", "Editor", "app", "bin", "Debug", "net8.0", name)),
        };
        return candidates.FirstOrDefault(File.Exists);
    }
}
