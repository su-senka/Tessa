namespace Tessa.Desktop.Services;

public sealed record RecentRun(string RunId, string Path, DateTime Modified)
{
    public string ModifiedText => Modified.ToLocalTime().ToString("MMM d, HH:mm");
}

internal static class RunHistory
{
    // Covers both run_workdir_policy layouts: <target>/runs/<id>/ and <target>/<id>/.
    public static IEnumerable<RecentRun> Discover(string targetPath, int limit = 8)
    {
        if (!Directory.Exists(targetPath)) return [];

        var roots = new List<string> { targetPath };
        var runsDir = Path.Combine(targetPath, "runs");
        if (Directory.Exists(runsDir)) roots.Add(runsDir);

        return roots
            .SelectMany(root => Directory.EnumerateDirectories(root))
            .Where(IsRunWorkspace)
            .Select(dir => new DirectoryInfo(dir))
            .Select(dir => new RecentRun(dir.Name, dir.FullName, dir.LastWriteTimeUtc))
            .OrderByDescending(run => run.Modified)
            .Take(limit)
            .ToList();
    }

    private static bool IsRunWorkspace(string dir) =>
        Directory.Exists(Path.Combine(dir, "artifacts")) ||
        Directory.Exists(Path.Combine(dir, "logs"));
}
