using System.ComponentModel;
using System.Diagnostics;

namespace HIMAGINE.Editor;

/// <summary>The Hub is its own program: the editor only starts it.</summary>
internal static class HubLauncher
{
    /// <summary>Starts the Hub installed beside the editor, or the one built in the source tree. False if there is none.</summary>
    public static bool Show()
    {
        var name = OperatingSystem.IsWindows() ? "HIMAGINEHub.exe" : "HIMAGINEHub";
        var here = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
        var configuration = Path.GetFileName(Path.GetDirectoryName(here)) ?? "Debug";
        var candidates = new[]
        {
            Path.Combine(here, name),
            Path.GetFullPath(Path.Combine(here, "..", "..", "..", "..", "..", "Hub", "app", "bin", configuration, Path.GetFileName(here), name)),
        };
        if (candidates.FirstOrDefault(File.Exists) is not { } hub) return false;
        try { return Process.Start(new ProcessStartInfo(hub) { UseShellExecute = false }) is not null; }
        catch (Win32Exception) { return false; }
    }
}
