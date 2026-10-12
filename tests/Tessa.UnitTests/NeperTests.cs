using System.IO;
using Tessa.Infra;
using Xunit;

namespace Tessa.UnitTests;

// Mirrors tests/integration/test_tess_io.py plus discovery and command-building
// tests that don't require Neper to be installed.
public class NeperTests : IDisposable
{
    private readonly string _tmpDir;

    public NeperTests()
    {
        // Neper mangles paths when a directory component contains a dot, so use
        // a guid (32 hex chars, no dots) rather than Path.GetRandomFileName().
        _tmpDir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose() => Directory.Delete(_tmpDir, recursive: true);

    // ---- TessellationIo.ReadHeader ----

    [Fact]
    public void ReadHeaderParsesValidTessFile()
    {
        var path = WriteTess("***tess\n**format\n3.5\n**cell\n5\n");
        var header = TessellationIo.ReadHeader(path);

        Assert.Equal("3.5", header.FormatVersion);
        Assert.Equal("neper", header.GeneralFormat);
        Assert.Equal(5, header.CellCount);
    }

    [Fact]
    public void ReadHeaderAcceptsMissingVersionLine()
    {
        // cell count present but no **format block
        var path = WriteTess("***tess\n**cell\n3\n");
        var header = TessellationIo.ReadHeader(path);
        Assert.Equal("tess", header.FormatVersion);
        Assert.Equal(3, header.CellCount);
    }

    [Fact]
    public void ReadHeaderMissingFileThrows()
    {
        Assert.Throws<FileNotFoundException>(
            () => TessellationIo.ReadHeader(Path.Combine(_tmpDir, "nonexistent.tess")));
    }

    [Fact]
    public void ReadHeaderInvalidFileThrows()
    {
        var path = WriteTess("this is not a tess file");
        Assert.Throws<TessellationParseException>(() => TessellationIo.ReadHeader(path));
    }

    [Fact]
    public void ReadHeaderIgnoresLinesAfter100()
    {
        // Cell count buried past line 100 should not be found.
        var lines = Enumerable.Repeat("some line", 100).Append("***tess\n**cell\n7");
        var path = WriteTess(string.Join("\n", lines));
        // No ***tess in first 100 lines → parse error
        Assert.Throws<TessellationParseException>(() => TessellationIo.ReadHeader(path));
    }

    // ---- TessellationIo.AssertValid ----

    [Fact]
    public void AssertValidPassesWhenCellCountMeetsMinimum()
    {
        var path = WriteTess("***tess\n**cell\n5\n");
        var header = TessellationIo.AssertValid(path, minCells: 1);
        Assert.Equal(5, header.CellCount);
    }

    [Fact]
    public void AssertValidThrowsWhenCellCountBelowMinimum()
    {
        var path = WriteTess("***tess\n**cell\n2\n");
        Assert.Throws<TessellationParseException>(
            () => TessellationIo.AssertValid(path, minCells: 5));
    }

    [Fact]
    public void AssertValidPassesWhenCellCountIsNull()
    {
        // Only ***tess marker, no **cell block → cell_count is null → no error
        var path = WriteTess("***tess\n");
        var header = TessellationIo.AssertValid(path, minCells: 1);
        Assert.Null(header.CellCount);
    }

    // ---- TessellationIo.CopyArtifact ----

    [Fact]
    public void CopyArtifactCreatesFileAtDestination()
    {
        var src = WriteTess("***tess\n**cell\n5\n");
        var dest = Path.Combine(_tmpDir, "subdir", "copied.tess");

        var result = TessellationIo.CopyArtifact(src, dest);

        Assert.True(File.Exists(result));
        Assert.Equal(new FileInfo(src).Length, new FileInfo(result).Length);
    }

    [Fact]
    public void CopyArtifactCreatesParentDirectories()
    {
        var src = WriteTess("***tess\n**cell\n5\n");
        var dest = Path.Combine(_tmpDir, "deep", "nested", "result.tess");

        TessellationIo.CopyArtifact(src, dest);
        Assert.True(File.Exists(dest));
    }

    [Fact]
    public void CopyArtifactMissingSourceThrows()
    {
        Assert.Throws<FileNotFoundException>(
            () => TessellationIo.CopyArtifact(
                Path.Combine(_tmpDir, "no.tess"),
                Path.Combine(_tmpDir, "dest.tess")));
    }

    // ---- ITessellationProvider via NeperTessellationProvider ----

    [Fact]
    public void NeperProviderImplementsInterface()
    {
        // Construct with a fake path — only tests the polymorphism, not invocation.
        ITessellationProvider provider = new NeperTessellationProvider("/fake/neper");
        Assert.IsAssignableFrom<ITessellationProvider>(provider);
    }

    [Fact]
    public void NeperProviderDelegatesReadHeader()
    {
        ITessellationProvider provider = new NeperTessellationProvider("/fake/neper");
        var path = WriteTess("***tess\n**cell\n7\n");
        var header = provider.ReadHeader(path);
        Assert.Equal(7, header.CellCount);
    }

    [Fact]
    public void NeperProviderDelegatesCopyArtifact()
    {
        ITessellationProvider provider = new NeperTessellationProvider("/fake/neper");
        var src = WriteTess("***tess\n**cell\n3\n");
        var dest = Path.Combine(_tmpDir, "copy.tess");
        provider.CopyArtifact(src, dest);
        Assert.True(File.Exists(dest));
    }

    // ---- discovery ----

    [Fact]
    public void DiscoverNeperUsesEnvVarWhenFileExists()
    {
        // Create a fake neper file.
        var fakePath = Path.Combine(_tmpDir, "fake_neper");
        File.WriteAllText(fakePath, "");

        var env = new Dictionary<string, string> { ["TESSA_NEPER"] = fakePath };
        var found = NeperTessellationProvider.DiscoverNeperExecutable(env);
        Assert.Equal(fakePath, found);
    }

    [Fact]
    public void DiscoverNeperSkipsEnvVarWhenFileAbsent()
    {
        var env = new Dictionary<string, string>
        {
            ["TESSA_NEPER"] = "/nonexistent/neper",
        };
        // Falls through to PATH lookup; result may be null or a real neper.
        var found = NeperTessellationProvider.DiscoverNeperExecutable(env);
        // We only assert it didn't return the nonexistent path.
        Assert.NotEqual("/nonexistent/neper", found);
    }

    [Fact]
    public void DiscoverNeperReturnsNullWhenNotAvailable()
    {
        // Provide an empty PATH and no env var → must return null.
        var env = new Dictionary<string, string> { ["PATH"] = "" };
        var found = NeperTessellationProvider.DiscoverNeperExecutable(env);
        Assert.Null(found);
    }

    [Fact]
    public void CreateThrowsWhenNeperNotAvailable()
    {
        var env = new Dictionary<string, string> { ["PATH"] = "" };
        // Discovery will return null because PATH is empty and no TESSA_NEPER.
        // But DiscoverNeperExecutable reads from real env when we pass null;
        // we call the static separately to confirm the null path.
        var found = NeperTessellationProvider.DiscoverNeperExecutable(env);
        if (found is null)
        {
            Assert.Throws<FileNotFoundException>(
                () => NeperTessellationProvider.Create(env));
        }
        // If neper is actually on the machine via PATH, skip the throw assertion.
    }

    // ---- command building ----

    [Fact]
    public void BuildCommandProducesExpectedArguments()
    {
        var cmd = NeperTessellationProvider.BuildCommand(
            "/usr/bin/neper", "/tmp/out", 10, "cube(1,1,1)", null);

        Assert.Equal("/usr/bin/neper", cmd[0]);
        Assert.Contains("-T", cmd);
        Assert.Contains("-n", cmd);
        Assert.Equal("10", cmd[Array.IndexOf(cmd, "-n") + 1]);
        Assert.Contains("-domain", cmd);
        Assert.Equal("cube(1,1,1)", cmd[Array.IndexOf(cmd, "-domain") + 1]);
        Assert.Contains("-o", cmd);
        Assert.Equal("/tmp/out", cmd[Array.IndexOf(cmd, "-o") + 1]);
    }

    [Fact]
    public void BuildCommandAppendsExtraArgs()
    {
        var cmd = NeperTessellationProvider.BuildCommand(
            "neper", "/tmp/out", 5, "cube(1,1,1)", ["-format", "tess"]);
        Assert.Contains("-format", cmd);
        Assert.Contains("tess", cmd);
    }

    [Fact]
    public void GenerateThrowsOnNonPositiveCells()
    {
        var provider = new NeperTessellationProvider("/fake/neper");
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            provider.Generate("/tmp/out", cells: 0));
    }

    // ---- Neper invocation (skipped if not installed) ----

    [Fact]
    public void NeperTessellationRunsWhenAvailable()
    {
        var neperExe = NeperTessellationProvider.DiscoverNeperExecutable();
        if (neperExe is null)
        {
            // Neper not installed — skip.
            return;
        }

        var outPrefix = Path.Combine(_tmpDir, "tessellation");
        var provider = new NeperTessellationProvider(neperExe);
        var tessPath = provider.Generate(outPrefix, cells: 3);

        Assert.True(File.Exists(tessPath), $"Expected .tess at {tessPath}");
        var header = provider.AssertValid(tessPath, minCells: 1);
        Assert.NotNull(header.CellCount);
        Assert.True(header.CellCount >= 1);
    }

    // ---- helpers ----

    private string WriteTess(string content)
    {
        var path = Path.Combine(_tmpDir, Path.GetRandomFileName() + ".tess");
        File.WriteAllText(path, content, System.Text.Encoding.UTF8);
        return path;
    }
}
