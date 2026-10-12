using Tessa.Infra;
using Tessa.Runner;

namespace Tessa.RegressionTests.Support;

// Stands in for Neper: its current output does not depend on the simulation.
internal sealed class StubTessellationProvider : ITessellationProvider
{
    public string Generate(string outputPrefix, int cells, string domain = "cube(1,1,1)",
        string[]? extraArgs = null, string? workingDirectory = null, double? timeoutSeconds = null) =>
        Pipeline.WritePlaceholderTess(outputPrefix + ".tess", cells);

    public TessellationHeader ReadHeader(string artifactPath) => TessellationIo.ReadHeader(artifactPath);

    public TessellationHeader AssertValid(string artifactPath, int minCells = 1) =>
        TessellationIo.AssertValid(artifactPath, minCells);

    public string CopyArtifact(string sourcePath, string destPath) =>
        TessellationIo.CopyArtifact(sourcePath, destPath);
}
