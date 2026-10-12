using System.Diagnostics;

namespace Tessa.Infra;

public static class ProcessRunner
{
    public static ProcessResult RunCommand(
        string[] args,
        string? workingDirectory = null,
        double? timeoutSeconds = null,
        bool check = true)
    {
        if (args.Length == 0)
            throw new ArgumentException("args must not be empty", nameof(args));

        var psi = new ProcessStartInfo
        {
            FileName = args[0],
            WorkingDirectory = workingDirectory ?? "",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args.Skip(1))
            psi.ArgumentList.Add(arg);

        using var process = new Process { StartInfo = psi };
        process.Start();

        // Read both streams concurrently to avoid deadlocking on full pipe buffers.
        var stdoutTask = Task.Run(() => process.StandardOutput.ReadToEnd());
        var stderrTask = Task.Run(() => process.StandardError.ReadToEnd());

        if (timeoutSeconds.HasValue)
        {
            int ms = (int)Math.Clamp(timeoutSeconds.Value * 1000, 0, int.MaxValue);
            if (!process.WaitForExit(ms))
            {
                process.Kill(entireProcessTree: true);
                stdoutTask.GetAwaiter().GetResult();
                stderrTask.GetAwaiter().GetResult();
                throw new ProcessExecutionException(
                    $"Command timed out after {timeoutSeconds}s: {string.Join(" ", args)}");
            }
        }
        else
        {
            process.WaitForExit();
        }

        var result = new ProcessResult(
            Args: args,
            ExitCode: process.ExitCode,
            Stdout: stdoutTask.GetAwaiter().GetResult(),
            Stderr: stderrTask.GetAwaiter().GetResult());

        if (check && result.ExitCode != 0)
            throw new ProcessExecutionException(
                $"Command failed (exit={result.ExitCode}): {string.Join(" ", args)}\n" +
                $"stderr:\n{result.Stderr.Trim()}");

        return result;
    }
}
