using Tessa.Infra;

namespace Tessa.CppIntegration;

public static class FeretBuilder
{
    // Discovery order: TESSA_FERET/TESSA_FERET_TINY env override → native/cpp/bin → PATH.
    public static FeretDiscovery DiscoverFeretTools(
        string projectRoot,
        IReadOnlyDictionary<string, string>? env = null)
    {
        var srcDir = Path.Combine(projectRoot, "native", "cpp");
        var binDir = Path.Combine(srcDir, "bin");

        return new FeretDiscovery
        {
            Feret = DiscoverBinary("Feret", "TESSA_FERET",
                localPath: Path.Combine(binDir, "Feret"), env: env),
            FeretTiny = DiscoverBinary("Feret_tiny", "TESSA_FERET_TINY",
                localPath: Path.Combine(binDir, "Feret_tiny"), env: env),
            CppSrcDir = srcDir,
            CmakeLists = Path.Combine(srcDir, "CMakeLists.txt"),
            FeretSource = Path.Combine(srcDir, "feret_full.cpp"),
            FeretTinySource = Path.Combine(srcDir, "feret_bounded.cpp"),
            FeretCommonHeader = Path.Combine(srcDir, "feret_common.hpp"),
        };
    }

    public static IReadOnlyList<BuildCheck> CheckFeretBuildReadiness(
        string projectRoot,
        IReadOnlyDictionary<string, string>? env = null)
    {
        var checks = new List<BuildCheck>();
        var disc = DiscoverFeretTools(projectRoot, env);

        // CMakeLists.txt
        checks.Add(File.Exists(disc.CmakeLists)
            ? new("cpp:cmake_lists", "ok", $"found at {disc.CmakeLists}")
            : new("cpp:cmake_lists", "error", $"missing: {disc.CmakeLists}"));

        // Source files
        foreach (var (name, path) in new[]
        {
            ("cpp:source:feret_full.cpp",   disc.FeretSource),
            ("cpp:source:feret_bounded.cpp", disc.FeretTinySource),
            ("cpp:source:feret_common.hpp",  disc.FeretCommonHeader),
        })
        {
            checks.Add(File.Exists(path)
                ? new(name, "ok", $"found at {path}")
                : new(name, "error", $"missing: {path}"));
        }

        // Executables
        const string buildHint =
            "not found; run: cmake -S native/cpp -B native/cpp/build && " +
            "cmake --build native/cpp/build --target install";

        foreach (var (name, path) in new[]
        {
            ("cpp:binary:Feret",      disc.Feret),
            ("cpp:binary:Feret_tiny", disc.FeretTiny),
        })
        {
            if (path is null)
                checks.Add(new(name, "warn", buildHint));
            else if (IsExecutable(path))
                checks.Add(new(name, "ok", $"executable at {path}"));
            else
                checks.Add(new(name, "warn", $"not executable: {path}"));
        }

        // cmake itself
        var cmakeExe = Which("cmake");
        checks.Add(cmakeExe is not null
            ? new("cpp:cmake", "ok", $"found at {cmakeExe}")
            : new("cpp:cmake", "warn", "cmake not found in PATH"));

        // C++ compiler
        var compiler = Which("clang++") ?? Which("g++");
        checks.Add(compiler is not null
            ? new("cpp:compiler", "ok", $"available: {compiler}")
            : new("cpp:compiler", "warn", "missing clang++ and g++"));

        return checks;
    }

    public static FeretDiscovery BuildFeretTools(
        string projectRoot,
        string buildType = "Release",
        bool verbose = false)
    {
        var cmakeExe = Which("cmake")
            ?? throw new CppBuildException("cmake not found in PATH; install CMake >= 3.14");

        var srcDir = Path.Combine(projectRoot, "native", "cpp");
        var buildDir = Path.Combine(srcDir, "build");

        if (!File.Exists(Path.Combine(srcDir, "CMakeLists.txt")))
            throw new CppBuildException($"CMakeLists.txt not found at {srcDir}");

        RunCmakeStep(cmakeExe, ["-S", srcDir, "-B", buildDir, $"-DCMAKE_BUILD_TYPE={buildType}"],
            workingDirectory: srcDir, verbose: verbose);
        RunCmakeStep(cmakeExe, ["--build", buildDir, "--parallel"],
            workingDirectory: srcDir, verbose: verbose);
        RunCmakeStep(cmakeExe, ["--install", buildDir],
            workingDirectory: srcDir, verbose: verbose);

        return DiscoverFeretTools(projectRoot);
    }

    // ---- private helpers ----

    private static void RunCmakeStep(string cmake, string[] args, string workingDirectory, bool verbose)
    {
        var allArgs = new[] { cmake }.Concat(args).ToArray();
        Infra.ProcessResult result;
        try
        {
            result = ProcessRunner.RunCommand(allArgs, workingDirectory: workingDirectory);
        }
        catch (ProcessExecutionException ex)
        {
            throw new CppBuildException(ex.Message, ex);
        }

        if (verbose)
        {
            if (result.Stdout.Length > 0) Console.Write(result.Stdout);
            if (result.Stderr.Length > 0) Console.Error.Write(result.Stderr);
        }
    }

    private static string? DiscoverBinary(
        string name,
        string envKey,
        string localPath,
        IReadOnlyDictionary<string, string>? env)
    {
        var environment = env ?? EnvironmentSnapshot();

        if (environment.TryGetValue(envKey, out var envValue) && envValue.Length > 0)
        {
            var envCandidate = Path.IsPathRooted(envValue)
                ? envValue
                : Path.GetFullPath(envValue);
            if (File.Exists(envCandidate))
                return envCandidate;
        }

        if (File.Exists(localPath))
            return localPath;

        return Which(name);
    }

    private static Dictionary<string, string> EnvironmentSnapshot()
    {
        var result = new Dictionary<string, string>();
        foreach (System.Collections.DictionaryEntry entry in Environment.GetEnvironmentVariables())
            result[(string)entry.Key] = (string?)entry.Value ?? "";
        return result;
    }

    internal static string? Which(string name)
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

    private static bool IsExecutable(string path)
    {
        try
        {
            // Windows C++ build is out of scope; unix mode check is intentionally non-Windows.
#pragma warning disable CA1416
            var mode = File.GetUnixFileMode(path);
#pragma warning restore CA1416
            return (mode & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) != 0;
        }
        catch
        {
            return File.Exists(path);
        }
    }
}
