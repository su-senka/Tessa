namespace Tessa.Infra;

public sealed class NeperTessellationProvider : ITessellationProvider
{
    private readonly string _neperExecutable;

    public NeperTessellationProvider(string neperExecutable)
    {
        _neperExecutable = neperExecutable;
    }

    // Factory: discovers Neper and throws clearly if not found.
    public static NeperTessellationProvider Create(IReadOnlyDictionary<string, string>? env = null)
    {
        var exe = DiscoverNeperExecutable(env)
            ?? throw new FileNotFoundException("neper executable not found (PATH or TESSA_NEPER)");
        return new NeperTessellationProvider(exe);
    }

    // Discovery order: TESSA_NEPER env var → PATH.
    public static string? DiscoverNeperExecutable(IReadOnlyDictionary<string, string>? env = null)
    {
        var environment = env ?? EnvironmentSnapshot();

        if (environment.TryGetValue("TESSA_NEPER", out var envValue) && envValue.Length > 0)
        {
            if (File.Exists(envValue))
                return envValue;
        }

        var pathVar = environment.TryGetValue("PATH", out var p) ? p : null;
        return Which("neper", pathVar);
    }

    // Generate tessellation and return path to the produced .tess artifact.
    // NOTE: Neper treats dots in any directory component of outputPrefix as file
    // extensions and will mangle the output path. Keep parent directory names
    // dot-free (e.g. use Guid.NewGuid().ToString("N") for temp dirs, not
    // Path.GetRandomFileName()).
    public string Generate(
        string outputPrefix,
        int cells,
        string domain = "cube(1,1,1)",
        string[]? extraArgs = null,
        string? workingDirectory = null,
        double? timeoutSeconds = null)
    {
        if (cells <= 0)
            throw new ArgumentOutOfRangeException(nameof(cells), "cells must be > 0");

        var command = BuildCommand(_neperExecutable, outputPrefix, cells, domain, extraArgs);
        ProcessRunner.RunCommand(command,
            workingDirectory: workingDirectory,
            timeoutSeconds: timeoutSeconds,
            check: true);

        return outputPrefix + ".tess";
    }

    // Delegate IO operations to the format-agnostic static utilities.
    public TessellationHeader ReadHeader(string artifactPath) =>
        TessellationIo.ReadHeader(artifactPath);

    public TessellationHeader AssertValid(string artifactPath, int minCells = 1) =>
        TessellationIo.AssertValid(artifactPath, minCells);

    public string CopyArtifact(string sourcePath, string destPath) =>
        TessellationIo.CopyArtifact(sourcePath, destPath);

    // Exposed internally for testing and for the doctor command (Phase 8).
    internal static string[] BuildCommand(
        string neperExecutable,
        string outputPrefix,
        int cells,
        string domain,
        string[]? extraArgs)
    {
        var args = new List<string>
        {
            neperExecutable,
            "-T",
            "-n", cells.ToString(),
            "-domain", domain,
            "-o", outputPrefix,
        };
        if (extraArgs is { Length: > 0 })
            args.AddRange(extraArgs);
        return [.. args];
    }

    private static string? Which(string name, string? pathOverride = null)
    {
        var pathEnv = pathOverride ?? Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }

    private static IReadOnlyDictionary<string, string> EnvironmentSnapshot()
    {
        var result = new Dictionary<string, string>();
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
            result[(string)entry.Key] = (string?)entry.Value ?? "";
        return result;
    }
}
