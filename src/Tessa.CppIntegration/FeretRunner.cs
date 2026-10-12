using Tessa.Infra;

namespace Tessa.CppIntegration;

public static class FeretRunner
{
    // Binary search order for name resolution when no project root is given.
    private static readonly string[] BinarySearchDirs = ["native/cpp/bin"];

    public static ProcessResult RunFeret(
        string binary,
        string[] args,
        string? workingDirectory = null,
        double? timeoutSeconds = null,
        string? projectRoot = null)
    {
        var executable = ResolveExecutable(binary, projectRoot);
        return ProcessRunner.RunCommand(
            [executable, .. args],
            workingDirectory: workingDirectory,
            timeoutSeconds: timeoutSeconds,
            check: true);
    }

    // Resolution order:
    //   1. If binary exists as a path (absolute or relative to CWD), use it.
    //   2. Check projectRoot/native/cpp/bin/{binary}.
    //   3. Check PATH.
    internal static string ResolveExecutable(string binary, string? projectRoot)
    {
        if (File.Exists(binary))
            return binary;

        if (projectRoot is not null)
        {
            foreach (var relDir in BinarySearchDirs)
            {
                var candidate = Path.Combine(projectRoot, relDir, binary);
                if (File.Exists(candidate))
                    return candidate;
            }
        }

        var fromPath = FeretBuilder.Which(binary);
        if (fromPath is not null)
            return fromPath;

        throw new FileNotFoundException(
            $"Feret executable '{binary}' not found.\n" +
            "Build with: cmake -S native/cpp -B native/cpp/build && " +
            "cmake --build native/cpp/build --target install");
    }
}
