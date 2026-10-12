namespace Tessa.Desktop.Services;

// When running from a checkout, the repository provides the example config and docs.
public static class RepoLocator
{
    public static string? FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Tessa.slnx")))
                return dir.FullName;
        }
        return null;
    }

    public static string? ExampleConfig =>
        FindRepoRoot() is { } root && File.Exists(Path.Combine(root, "examples", "tiny", "config.json"))
            ? Path.Combine(root, "examples", "tiny", "config.json")
            : null;
}
