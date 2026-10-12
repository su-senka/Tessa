using System.ComponentModel;
using System.Diagnostics;

namespace Tessa.RegressionTests.Support;

// The Feret tools are platform-specific native executables. Tests that need them are
// skipped (not failed) on machines where they are missing or built for another platform.
internal static class NativeTools
{
    public static string RequireFeret(string name = "Feret")
    {
        var path = Path.Combine(RepoPaths.Root, "native", "cpp", "bin", name);
        Skip.IfNot(File.Exists(path), $"{name} not built; run `tessa doctor --build`.");
        Skip.IfNot(CanExecute(path), $"{name} at {path} cannot run on this platform; rebuild it.");
        return path;
    }

    private static bool CanExecute(string path)
    {
        try
        {
            using var process = Process.Start(new ProcessStartInfo(path)
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
            })!;
            process.WaitForExit(10_000);
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
