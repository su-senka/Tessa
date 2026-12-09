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

    // ---- version ----

    [Theory]
    [InlineData("4.10.2-22\n", 4, 10, 2, "4.10.2-22", NeperSyntax.Legacy)]
    [InlineData("6.3\n", 6, 3, 0, "6.3", NeperSyntax.Legacy)]
    [InlineData("7.0.0\n", 7, 0, 0, "7.0.0", NeperSyntax.Neper7)]
    [InlineData("  7.0.1  \n", 7, 0, 1, "7.0.1", NeperSyntax.Neper7)]
    [InlineData("Info   : Version 4.10.2-22\nInfo   : Built with: gsl\n", 4, 10, 2, "4.10.2-22", NeperSyntax.Legacy)]
    [InlineData("=== N e p e r ===\nInfo   : Version 7.1.0\n", 7, 1, 0, "7.1.0", NeperSyntax.Neper7)]
    public void NeperVersionIsParsedFromVersionOutputOrBanner(
        string output, int major, int minor, int patch, string text, NeperSyntax syntax)
    {
        var version = NeperVersion.Parse(output)!;
        Assert.Equal((major, minor, patch, text), (version.Major, version.Minor, version.Patch, version.Text));
        Assert.Equal(syntax, version.Syntax);
        Assert.Equal(syntax == NeperSyntax.Neper7, version.IsAtLeast7);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Error: unknown option --version\n")]
    public void NeperVersionIsNullWithoutAVersion(string? output) => Assert.Null(NeperVersion.Parse(output));

    [Fact]
    public void NeperVersionIsDetectedFromTheExecutable()
    {
        if (OperatingSystem.IsWindows()) return;
        var seven = FakeNeper("seven", "7.0.1");
        var four = FakeNeper("four", "4.10.2-22");
        Assert.Equal(NeperSyntax.Neper7, NeperVersion.Detect(seven)!.Syntax);
        Assert.Equal("4.10.2-22", NeperVersion.Detect(four)!.Text);
        Assert.Equal(NeperSyntax.Neper7, new NeperProcessRunner(seven).Version!.Syntax);
        Assert.Equal(NeperSyntax.Neper7, TwoScaleExport.SyntaxFor(new NeperProcessRunner(seven)));
        Assert.Equal(NeperSyntax.Legacy, TwoScaleExport.SyntaxFor(new NeperProcessRunner(four)));
        Assert.Null(NeperVersion.Detect(Path.Combine(_tmpDir, "missing-neper")));
    }

    // Neper is not run, or its version is unknown: the Neper ≤ 6 syntax of the original code.
    [Fact]
    public void UnknownNeperUsesTheLegacySyntax()
    {
        Assert.Equal(NeperSyntax.Legacy, TwoScaleExport.SyntaxFor(null));
        Assert.Equal(NeperSyntax.Legacy, TwoScaleExport.SyntaxFor(new VersionedRunner(null)));
        Assert.Equal(NeperSyntax.Neper7, TwoScaleExport.SyntaxFor(new VersionedRunner(NeperVersion.Parse("7.0.1"))));
    }

    // ---- helpers ----

    private sealed class VersionedRunner(NeperVersion? version) : INeperRunner
    {
        public NeperVersion? Version => version;
        public void Run(IReadOnlyList<string> arguments, string workingDirectory) { }
    }

    // A shell script that prints `version` for `--version`.
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    private string FakeNeper(string name, string version)
    {
        var path = Path.Combine(_tmpDir, name);
        File.WriteAllText(path, $"#!/bin/sh\necho '{version}'\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private string WriteTess(string content)
    {
        var path = Path.Combine(_tmpDir, Path.GetRandomFileName() + ".tess");
        File.WriteAllText(path, content, System.Text.Encoding.UTF8);
        return path;
    }
}
