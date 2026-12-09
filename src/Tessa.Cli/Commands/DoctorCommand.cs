using Tessa.Meshing;
using Tessa.Neper;
using Tessa.Voronoi;

namespace Tessa.Cli.Commands;

internal static class DoctorCommand
{
    internal static int Handle(string[] args)
    {
        var flags = ArgParser.Parse(args);

        if (ArgParser.HasFlag(flags, "--help"))
        {
            PrintHelp();
            return 0;
        }

        int errorCount = 0;
        int warnCount = 0;
        foreach (var check in RunChecks())
        {
            Console.WriteLine($"[{check.Status.ToUpperInvariant(),-5}] {check.Name}: {check.Detail}");
            if (check.Status == "error") errorCount++;
            else if (check.Status == "warn") warnCount++;
        }

        Console.WriteLine();
        Console.WriteLine($"Doctor summary: {errorCount} error(s), {warnCount} warning(s)");

        return errorCount > 0 ? 1 : 0;
    }

    // Returns all environment checks. Exposed internally for testing.
    internal static IReadOnlyList<DoctorCheck> RunChecks()
    {
        var checks = new List<DoctorCheck>();

        var dotnetVersion = Environment.Version;
        checks.Add(new("dotnet", "ok", $"{dotnetVersion.Major}.{dotnetVersion.Minor}.{dotnetVersion.Build}"));
        checks.Add(dotnetVersion.Major < 10
            ? new("dotnet-compat", "error", "requires .NET >= 10")
            : new("dotnet-compat", "ok", "meets minimum version >= 10"));

        checks.Add(NativeLibraryCheck());

        checks.Add(NeperCheck(NeperExecutable.Discover(), path => NeperVersion.Detect(path)));

        var gmshPath = GmshExecutable.Discover();
        checks.Add(gmshPath is not null
            ? new("tool:gmsh", "ok", $"found at {gmshPath}")
            : new("tool:gmsh", "warn", "not found in PATH or TESSA_GMSH (needed by `tessa mesh`)"));

        var cmake = Which("cmake");
        checks.Add(cmake is not null
            ? new("tool:cmake", "ok", $"found at {cmake}")
            : new("tool:cmake", "warn", "not found in PATH; needed to build the native library from source"));

        return checks;
    }

    // Neper's location and version: Neper 7 reads seed weights as the Laguerre weight
    // w = r² and renames -regularization to -reg, so the inputs depend on it.
    internal static DoctorCheck NeperCheck(string? path, Func<string, NeperVersion?> detect)
    {
        if (path is null) return new("tool:neper", "warn", "not found in PATH or TESSA_NEPER");
        return detect(path) switch
        {
            { IsAtLeast7: true } v => new("tool:neper", "ok",
                $"found at {path}, version {v.Text} (>= 7: seed weights written as w = r², -reg)"),
            { } v => new("tool:neper", "ok",
                $"found at {path}, version {v.Text} (< 7: seed weights written as radii, -regularization)"),
            null => new("tool:neper", "warn",
                $"found at {path}, but `neper --version` printed no version; inputs are written for Neper <= 6"),
        };
    }

    private static DoctorCheck NativeLibraryCheck()
    {
        try
        {
            int version = FeretGeometry.EnsureNativeLibrary();
            return new("native:tessa_voro", "ok", $"loaded (ABI version {version})");
        }
        catch (GeometryException ex)
        {
            return new("native:tessa_voro", "error", ex.Message);
        }
    }

    private static string? Which(string name)
    {
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: tessa doctor");
        Console.WriteLine();
        Console.WriteLine("Checks the .NET runtime, the Tessa native library (voro++), Neper, Gmsh and CMake.");
    }
}

internal sealed record DoctorCheck(string Name, string Status, string Detail);
