using Tessa.Infra;

namespace Tessa.Neper;

// Runs Neper with the given arguments in a working directory (seam for tests).
public interface INeperRunner
{
    void Run(IReadOnlyList<string> arguments, string workingDirectory);
}

public sealed class NeperProcessRunner(string executable, double? timeoutSeconds = null) : INeperRunner
{
    public string Executable { get; } = executable;

    public void Run(IReadOnlyList<string> arguments, string workingDirectory) =>
        ProcessRunner.RunCommand([Executable, .. arguments], workingDirectory, timeoutSeconds, check: true);

    // Discovers Neper (TESSA_NEPER, then PATH) or throws with a clear message.
    public static NeperProcessRunner Create(IReadOnlyDictionary<string, string>? env = null) =>
        new(NeperExecutable.Discover(env)
            ?? throw new FileNotFoundException(
                "Neper was not found. Install it (https://neper.info), put it on PATH or set TESSA_NEPER."));
}

public static class NeperExecutable
{
    // Discovery order: TESSA_NEPER env var → PATH.
    public static string? Discover(IReadOnlyDictionary<string, string>? env = null)
    {
        string? Get(string name) => env is null
            ? Environment.GetEnvironmentVariable(name)
            : env.TryGetValue(name, out var v) ? v : null;

        var explicitPath = Get("TESSA_NEPER");
        if (!string.IsNullOrEmpty(explicitPath) && File.Exists(explicitPath))
            return explicitPath;

        foreach (var dir in (Get("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, "neper");
            if (File.Exists(candidate))
                return candidate;
        }
        return null;
    }
}
