using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.Infra;
using Tessa.RegressionTests.Support;
using Tessa.Runner;

namespace Tessa.RegressionTests;

// Runs the real pipeline (twinning → voro++ Feret geometry → solver → results.json) on the tiny
// example and compares results.json with the output recorded when the C# port was
// validated against the legacy Python code (Fixtures/parity/csharp_seed42_tiny.json).
// Neper is replaced by a stub: its current output does not depend on the simulation.
public class EndToEndTests
{
    [Fact]
    public void TinyExampleSeed42ReproducesRecordedResults()
    {
        var config = ConfigLoader.LoadConfig(Path.Combine(RepoPaths.Root, "examples", "tiny", "config.json"));
        var target = Directory.CreateTempSubdirectory("tessa-e2e-").FullName;
        try
        {
            var workspace = Filesystem.CreateRunWorkspace(
                targetPath: target,
                runsInSubdir: false,
                runIdOverride: "e2e");

            var result = Pipeline.Run(new PipelineRequest
            {
                Config = config,
                Workspace = workspace,
                Seed = 42,
                TessellationProvider = new StubTessellationProvider(),
            });

            var actual = JsonNode.Parse(File.ReadAllText(result.ResultsFile));
            var expected = JsonNode.Parse(File.ReadAllText(
                RepoPaths.Fixture("parity", "csharp_seed42_tiny.json")));

            Snapshot.AssertEquivalent(expected, actual, Snapshot.DefaultTolerance, "$");
        }
        finally
        {
            Directory.Delete(target, recursive: true);
        }
    }
}
