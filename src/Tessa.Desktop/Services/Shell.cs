using System.Diagnostics;

namespace Tessa.Desktop.Services;

// Finder / file-manager integration.
public static class Shell
{
    // Reveal a file or folder: selects it in Finder on macOS.
    public static void Reveal(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path)) return;
        if (OperatingSystem.IsMacOS())
            Start("open", File.Exists(path) ? ["-R", path] : [path]);
        else if (OperatingSystem.IsWindows())
            Start("explorer", [File.Exists(path) ? $"/select,{path}" : path]);
        else
            Start("xdg-open", [Directory.Exists(path) ? path : Path.GetDirectoryName(path)!]);
    }

    // Open with the default application.
    public static void Open(string path)
    {
        if (!File.Exists(path) && !Directory.Exists(path) && !path.StartsWith("http", StringComparison.Ordinal)) return;
        if (OperatingSystem.IsMacOS()) Start("open", [path]);
        else if (OperatingSystem.IsWindows()) Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        else Start("xdg-open", [path]);
    }

    private static void Start(string file, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(file) { UseShellExecute = false };
        foreach (var a in args) psi.ArgumentList.Add(a);
        Process.Start(psi);
    }
}
