using System.IO;
using Tessa.Infra;
using Tessa.Neper;
using Xunit;

namespace Tessa.UnitTests;

// .tess header parsing (mirrors tests/integration/test_tess_io.py) and Neper discovery.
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

    // ---- discovery ----

    [Fact]
    public void DiscoverNeperUsesEnvVarWhenFileExists()
    {
        var fakePath = Path.Combine(_tmpDir, "fake_neper");
        File.WriteAllText(fakePath, "");

        var env = new Dictionary<string, string> { ["TESSA_NEPER"] = fakePath };
        Assert.Equal(fakePath, NeperExecutable.Discover(env));
    }

    [Fact]
    public void DiscoverNeperSkipsEnvVarWhenFileAbsent()
    {
        var env = new Dictionary<string, string> { ["TESSA_NEPER"] = "/nonexistent/neper", ["PATH"] = "" };
        Assert.Null(NeperExecutable.Discover(env, wellKnownDirectories: []));
    }

    [Fact]
    public void DiscoverNeperFallsBackToWellKnownDirectories()
    {
        var dir = Directory.CreateTempSubdirectory("tessa-neper-").FullName;
        try
        {
            var neper = Path.Combine(dir, "neper");
            File.WriteAllText(neper, "");
            var env = new Dictionary<string, string> { ["PATH"] = "/nonexistent" };
            Assert.Equal(neper, NeperExecutable.Discover(env, wellKnownDirectories: [dir]));
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    [Fact]
    public void DiscoverNeperSearchesPath()
    {
        var fakePath = Path.Combine(_tmpDir, "neper");
        File.WriteAllText(fakePath, "");

        var env = new Dictionary<string, string> { ["PATH"] = _tmpDir };
        Assert.Equal(fakePath, NeperExecutable.Discover(env));
    }

    [Fact]
    public void CreateThrowsWhenNeperNotAvailable()
    {
        var env = new Dictionary<string, string> { ["PATH"] = "" };
        Assert.Throws<FileNotFoundException>(() => NeperProcessRunner.Create(env, wellKnownDirectories: []));
    }

    // ---- helpers ----

    private string WriteTess(string content)
    {
        var path = Path.Combine(_tmpDir, Path.GetRandomFileName() + ".tess");
        File.WriteAllText(path, content, System.Text.Encoding.UTF8);
        return path;
    }
}
