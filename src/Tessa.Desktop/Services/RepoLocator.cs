namespace Tessa.Desktop.Services;

// Where the example configuration comes from: the repository when running from a checkout,
// otherwise the copy bundled in Tessa.app (Contents/Resources/Example).
public static class RepoLocator
{
    private const string ExampleConfigPath = "examples/tiny/config.json";

    public static string? FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Tessa.slnx")))
                return dir.FullName;
        }
        return null;
    }

    // Contents/MacOS/../Resources/Example inside the app bundle.
    public static string BundledExample =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "Example"));

    // README.md and docs/ inside the app bundle.
    public static string BundledDocs =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "Docs"));

    // The example config to start with. The bundled example is first copied to
    // <dataDirectory>/Example: runs write their results next to the config, and the app
    // bundle must stay unchanged (it is signed).
    public static string? ExampleConfig(string dataDirectory)
    {
        if (FindRepoRoot() is { } root && File.Exists(Path.Combine(root, ExampleConfigPath)))
            return Path.Combine(root, ExampleConfigPath);

        if (!File.Exists(Path.Combine(BundledExample, ExampleConfigPath)))
            return null;
        var copy = Path.Combine(dataDirectory, "Example");
        try
        {
            if (!File.Exists(Path.Combine(copy, ExampleConfigPath)))
                CopyDirectory(BundledExample, copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return Path.Combine(copy, ExampleConfigPath);
    }

    private static void CopyDirectory(string source, string target)
    {
        foreach (var dir in Directory.EnumerateDirectories(source, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(target, Path.GetRelativePath(source, dir)));
        Directory.CreateDirectory(target);
        foreach (var file in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
            File.Copy(file, Path.Combine(target, Path.GetRelativePath(source, file)), overwrite: false);
    }
}
