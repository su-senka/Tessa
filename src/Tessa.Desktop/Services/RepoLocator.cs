namespace Tessa.Desktop.Services;

internal static class RepoLocator
{
    // SimulationRunner resolves relative config paths against a project root; the CLI
    // passes its CWD, which for a bundled desktop app is not the repository.
    public static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Tessa.slnx")))
                return dir.FullName;
        }

        return Directory.GetCurrentDirectory();
    }
}
