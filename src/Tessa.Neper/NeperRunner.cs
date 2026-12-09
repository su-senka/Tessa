using Tessa.Infra;

namespace Tessa.Neper;

// Runs Neper with the given arguments in a working directory (seam for tests).
public interface INeperRunner
{
    void Run(IReadOnlyList<string> arguments, string workingDirectory);

    // The Neper version, which decides the input syntax (NeperSyntax); null when unknown,
    // in which case the Neper ≤ 6 syntax is used.
    NeperVersion? Version => null;
}

public sealed class NeperProcessRunner(string executable, double? timeoutSeconds = null) : INeperRunner
{
    public string Executable { get; } = executable;

    // Detected once per executable (`neper --version`).
    public NeperVersion? Version => NeperVersion.Detect(Executable);

    public void Run(IReadOnlyList<string> arguments, string workingDirectory) =>
        ProcessRunner.RunCommand([Executable, .. arguments], workingDirectory, timeoutSeconds, check: true);

    // Discovers Neper (TESSA_NEPER, then PATH) or throws with a clear message.
    public static NeperProcessRunner Create(
        IReadOnlyDictionary<string, string>? env = null, IReadOnlyList<string>? wellKnownDirectories = null) =>
        new(NeperExecutable.Discover(env, wellKnownDirectories)
            ?? throw new FileNotFoundException(
                "Neper was not found. Install it (https://neper.info), put it on PATH or set TESSA_NEPER."));
}

public static class NeperExecutable
{
    // Where Homebrew installs Neper. Apps started from Finder don't inherit the shell's PATH,
    // so these are tried after it.
    public static IReadOnlyList<string> WellKnownDirectories { get; } =
        OperatingSystem.IsMacOS() ? ["/opt/homebrew/bin", "/usr/local/bin"] : [];

    // Discovery order: TESSA_NEPER env var → PATH → WellKnownDirectories.
    public static string? Discover(
        IReadOnlyDictionary<string, string>? env = null, IReadOnlyList<string>? wellKnownDirectories = null)
    {
        string? Get(string name) => env is null
            ? Environment.GetEnvironmentVariable(name)
            : env.TryGetValue(name, out var v) ? v : null;

        var explicitPath = Get("TESSA_NEPER");
        if (!string.IsNullOrEmpty(explicitPath) && File.Exists(explicitPath))
            return explicitPath;

        var path = (Get("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        foreach (var dir in path.Concat(wellKnownDirectories ?? WellKnownDirectories))
        {
            var candidate = Path.Combine(dir, "neper");
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }
}
