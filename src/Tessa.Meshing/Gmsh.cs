using Tessa.Infra;

namespace Tessa.Meshing;

// Runs Gmsh (https://gmsh.info) as an external program; it is GPL, so Tessa never links it.
public sealed class GmshRunner(string executable, double? timeoutSeconds = null)
{
    public string Executable { get; } = executable;

    // Meshes a .geo in 3D and writes the mesh; returns Gmsh's output (its log). Gmsh reports
    // some failures only as "Error" lines, so those fail the run too.
    public string Mesh(string geoPath, string mshPath)
    {
        // Full paths: Gmsh runs in the .geo's folder, so relative ones would point elsewhere.
        geoPath = Path.GetFullPath(geoPath);
        mshPath = Path.GetFullPath(mshPath);
        var result = ProcessRunner.RunCommand(
            [Executable, geoPath, "-3", "-nt", "1", "-o", mshPath],
            Path.GetDirectoryName(Path.GetFullPath(geoPath)), timeoutSeconds, check: true);
        var log = result.Stdout + result.Stderr;
        var errors = log.Split('\n').Where(l => l.StartsWith("Error", StringComparison.Ordinal)).ToList();
        if (errors.Count > 0 || !File.Exists(mshPath))
            throw new ProcessExecutionException(
                $"Gmsh failed to mesh {geoPath}:\n{string.Join('\n', errors.Take(10))}");
        return log;
    }

    public string Version() =>
        ProcessRunner.RunCommand([Executable, "--version"], check: true) is var r
            ? (r.Stdout + r.Stderr).Trim().Split('\n')[0]
            : "";

    // Discovers Gmsh (TESSA_GMSH, then PATH, then Homebrew's directories) or throws.
    public static GmshRunner Create(double? timeoutSeconds = null, IReadOnlyDictionary<string, string>? env = null) =>
        new(GmshExecutable.Discover(env)
            ?? throw new FileNotFoundException(
                "Gmsh was not found. Install it (https://gmsh.info, e.g. `brew install gmsh`), put it on PATH or set TESSA_GMSH."),
            timeoutSeconds);
}

public static class GmshExecutable
{
    public static IReadOnlyList<string> WellKnownDirectories { get; } =
        OperatingSystem.IsMacOS() ? ["/opt/homebrew/bin", "/usr/local/bin"] : [];

    // Discovery order: TESSA_GMSH env var → PATH → WellKnownDirectories.
    public static string? Discover(
        IReadOnlyDictionary<string, string>? env = null, IReadOnlyList<string>? wellKnownDirectories = null)
    {
        string? Get(string name) => env is null
            ? Environment.GetEnvironmentVariable(name)
            : env.TryGetValue(name, out var v) ? v : null;

        var explicitPath = Get("TESSA_GMSH");
        if (!string.IsNullOrEmpty(explicitPath) && File.Exists(explicitPath))
            return explicitPath;

        string name = OperatingSystem.IsWindows() ? "gmsh.exe" : "gmsh";
        var path = (Get("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var dir in path.Concat(wellKnownDirectories ?? WellKnownDirectories))
        {
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }
}
