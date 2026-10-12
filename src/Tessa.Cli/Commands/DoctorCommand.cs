using Tessa.CppIntegration;
using Tessa.Infra;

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

        var projectRoot = ArgParser.GetString(flags, "--project-root")
            ?? Environment.CurrentDirectory;
        bool build = ArgParser.HasFlag(flags, "--build");

        var checks = RunChecks(projectRoot);
        bool feretMissing = false;

        int errorCount = 0;
        int warnCount  = 0;
        foreach (var check in checks)
        {
            Console.WriteLine($"[{check.Status.ToUpperInvariant(),-5}] {check.Name}: {check.Detail}");
            if (check.Status == "error") errorCount++;
            else if (check.Status == "warn") warnCount++;

            if (check.Name.StartsWith("cpp:binary:") && check.Status == "warn")
                feretMissing = true;
        }

        if (feretMissing && build)
        {
            Console.WriteLine();
            Console.WriteLine("Feret binaries not found — attempting build...");
            try
            {
                FeretBuilder.BuildFeretTools(projectRoot);
                Console.WriteLine("[OK   ] cpp:build: Feret binaries built successfully.");
            }
            catch (CppBuildException ex)
            {
                Console.Error.WriteLine($"[ERROR] cpp:build: {ex.Message}");
                errorCount++;
            }
        }
        else if (feretMissing)
        {
            Console.WriteLine();
            Console.WriteLine("Feret binaries not found. Run 'tessa doctor --build' to build them.");
        }

        Console.WriteLine();
        Console.WriteLine($"Doctor summary: {errorCount} error(s), {warnCount} warning(s)");

        return errorCount > 0 ? 1 : 0;
    }

    // Returns all environment and toolchain checks. Exposed internally for testing.
    internal static IReadOnlyList<DoctorCheck> RunChecks(string projectRoot)
    {
        var checks = new List<DoctorCheck>();

        // .NET runtime version (replaces Python version check from Python source).
        var dotnetVersion = Environment.Version;
        checks.Add(new("dotnet", "ok", $"{dotnetVersion.Major}.{dotnetVersion.Minor}.{dotnetVersion.Build}"));

        if (dotnetVersion.Major < 10)
            checks.Add(new("dotnet-compat", "error", "requires .NET >= 10"));
        else
            checks.Add(new("dotnet-compat", "ok", "meets minimum version >= 10"));

        // Neper.
        var neperPath = NeperTessellationProvider.DiscoverNeperExecutable();
        checks.Add(neperPath is not null
            ? new("tool:neper", "ok",   $"found at {neperPath}")
            : new("tool:neper", "warn", "not found in PATH or TESSA_NEPER"));

        // Compilers (voro++ itself is vendored and compiled into the Feret tools).
        foreach (var tool in new[] { "clang++", "g++" })
            checks.Add(ToolCheck(tool));

        // Feret build readiness (CMakeLists, sources, binaries, cmake, compiler).
        foreach (var c in FeretBuilder.CheckFeretBuildReadiness(projectRoot))
            checks.Add(new(c.Name, c.Status, c.Detail));

        return checks;
    }

    private static DoctorCheck ToolCheck(string name)
    {
        var path = Which(name);
        return path is not null
            ? new($"tool:{name}", "ok",   $"found at {path}")
            : new($"tool:{name}", "warn", "not found in PATH");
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
        Console.WriteLine("Usage: tessa doctor [options]");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --project-root <path>  Root of the Tessa project (default: current directory).");
        Console.WriteLine("  --build                Attempt to build missing Feret binaries via CMake.");
    }
}

internal sealed record DoctorCheck(string Name, string Status, string Detail);
