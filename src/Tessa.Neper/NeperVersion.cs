using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Tessa.Infra;

namespace Tessa.Neper;

// Which Neper command-line and file conventions Tessa writes for.
//
// Neper 7.0 (Nov 2026) changed two things the two-scale export depends on:
//   - seed weights are the Laguerre weights w (power distance d² − w), no longer their
//     square roots, so the weight file must hold r² instead of r ("-morphooptiini
//     weight:file(…)" still runs with the old values, without a warning, but gives a
//     different tessellation);
//   - "-regularization" is renamed "-reg" (the old name is deprecated).
// Legacy is everything before Neper 7 and reproduces the original Python pipeline byte for
// byte; it is also what is written when Neper is not run.
public enum NeperSyntax
{
    Legacy,
    Neper7,
}

// A Neper version, as `neper --version` prints it ("4.10.2-22", "7.0.1"): the numeric
// major.minor.patch and the text as printed.
public sealed partial record NeperVersion(int Major, int Minor, int Patch, string Text)
{
    public NeperSyntax Syntax => Major >= 7 ? NeperSyntax.Neper7 : NeperSyntax.Legacy;

    public bool IsAtLeast7 => Syntax == NeperSyntax.Neper7;

    public override string ToString() => Text;

    // The version in `neper --version` output (a line holding only the version) or in the
    // banner Neper prints ("Info   : Version 4.10.2-22"); null when there is none.
    public static NeperVersion? Parse(string? output)
    {
        if (string.IsNullOrWhiteSpace(output)) return null;
        var match = BareVersion().Match(output);
        if (!match.Success) match = BannerVersion().Match(output);
        if (!match.Success) return null;
        int Group(int g) => match.Groups[g].Success
            ? int.Parse(match.Groups[g].Value, NumberStyles.None, CultureInfo.InvariantCulture)
            : 0;
        return new NeperVersion(Group(2), Group(3), Group(4), match.Groups[1].Value);
    }

    // Runs `<executable> --version` once per executable (and file modification time, so an
    // upgrade is noticed) and returns the version, or null when Neper can't be run or its
    // output has no version.
    public static NeperVersion? Detect(string executable, double timeoutSeconds = 15)
    {
        DateTime modified;
        try { modified = File.GetLastWriteTimeUtc(executable); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
        return Cache.GetOrAdd((Path.GetFullPath(executable), modified), key => Run(key.Path, timeoutSeconds));
    }

    private static readonly ConcurrentDictionary<(string Path, DateTime Modified), NeperVersion?> Cache = new();

    private static NeperVersion? Run(string executable, double timeoutSeconds)
    {
        try
        {
            var result = ProcessRunner.RunCommand([executable, "--version"], timeoutSeconds: timeoutSeconds, check: false);
            return Parse(result.Stdout) ?? Parse(result.Stderr);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or ProcessExecutionException
                                       or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return null;
        }
    }

    [GeneratedRegex(@"^\s*v?((\d+)\.(\d+)(?:\.(\d+))?[-+.\w]*)\s*$", RegexOptions.Multiline)]
    private static partial Regex BareVersion();

    [GeneratedRegex(@"Version\s+v?((\d+)\.(\d+)(?:\.(\d+))?[-+.\w]*)")]
    private static partial Regex BannerVersion();
}
