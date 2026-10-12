namespace Tessa.RegressionTests.Support;

// Fixtures and snapshots are read from (and written back to) the source tree, not the
// build output, so that regenerating a snapshot updates the committed file.
internal static class RepoPaths
{
    public static string Root { get; } = FindRoot();

    public static string Fixtures => Path.Combine(Root, "tests", "Tessa.RegressionTests", "Fixtures");
    public static string Snapshots => Path.Combine(Root, "tests", "Tessa.RegressionTests", "Snapshots");

    public static string Fixture(params string[] parts) =>
        Path.Combine([Fixtures, .. parts]);

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "native", "cpp", "CMakeLists.txt")))
                return dir.FullName;
        }
        throw new InvalidOperationException("Repository root not found above " + AppContext.BaseDirectory);
    }
}
