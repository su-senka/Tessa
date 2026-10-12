using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using Tessa.Config;
using Tessa.Infra;
using Tessa.RegressionTests.Support;
using Tessa.Runner;
using Tessa.Solver;

namespace Tessa.RegressionTests;

// Runs the real pipeline (twinning → native Feret → solver → results.json) on the tiny
// example and compares results.json with the output recorded when the C# port was
// validated against the legacy Python code (Fixtures/parity/csharp_seed42_tiny.json).
// Neper is replaced by a stub: its current output does not depend on the simulation.
public class EndToEndTests
{
    [SkippableFact]
    public void TinyExampleSeed42ReproducesRecordedResults()
    {
        NativeTools.RequireFeret();

        var config = ConfigLoader.LoadConfig(Path.Combine(RepoPaths.Root, "examples", "tiny", "config.json"));
        var target = Directory.CreateTempSubdirectory("tessa-e2e-").FullName;
        try
        {
            var workspace = Filesystem.CreateRunWorkspace(
                projectRoot: RepoPaths.Root,
                targetPath: target,
                runsInSubdir: false,
                runIdOverride: "e2e");

            var result = Pipeline.RunPipeline(
                config, workspace, NullLogger.Instance, RepoPaths.Root,
                new Xoshiro256StarStar(42), effectiveSeed: 42,
                tessellationProvider: new StubTessellationProvider());

            var actual = JsonNode.Parse(File.ReadAllText(result["results_file"]));
            var expected = JsonNode.Parse(File.ReadAllText(
                RepoPaths.Fixture("parity", "csharp_seed42_tiny.json")));

            Snapshot.AssertEquivalent(expected, actual, Snapshot.DefaultTolerance, "$");
        }
        finally
        {
            Directory.Delete(target, recursive: true);
        }
    }

    private sealed class StubTessellationProvider : ITessellationProvider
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
}
