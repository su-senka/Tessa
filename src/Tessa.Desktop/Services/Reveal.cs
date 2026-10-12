using System.Diagnostics;

namespace Tessa.Desktop.Services;

internal static class Reveal
{
    public static void InFileManager(string path)
    {
        if (!Directory.Exists(path) && !File.Exists(path)) return;

        var opener = OperatingSystem.IsMacOS() ? "open"
            : OperatingSystem.IsWindows() ? "explorer"
            : "xdg-open";

        Process.Start(new ProcessStartInfo(opener, path) { UseShellExecute = false });
    }
}
