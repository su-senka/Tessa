using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.Infra;
using Tessa.Microstructure;
using Tessa.RegressionTests.Support;
using Tessa.Runner;
using Tessa.Texture;

namespace Tessa.RegressionTests;

// Inputs generated from the thesis model (Tessa.Microstructure).
public class MicrostructureGenerationTests
{
    // The tessellation of thesis Section 2.2.1 has 807 cells, 423 of them inner. These are
    // the parameters of that section; seed 1 happens to give the same counts, which pins the
    // sampler (Poisson count, generator order) and the inner-cell rule.
    [Fact]
    public void ThesisParametersSeed1()
    {
        var parameters = new PglParameters();
        var grains = PglTessellation.Generate(parameters, seed: 1);

        Assert.Equal(807, grains.Count);
        Assert.Equal(423, grains.InnerCells.Count);
        Assert.True(grains.Fit.MaxRelativeError <= parameters.VolumeTolerance);
        Assert.Equal(8.0, grains.Cells.Volumes.Sum(), 9);
    }

    [Fact]
    public void GeneratedInputsRunThroughThePipeline()
    {
        var dir = Directory.CreateTempSubdirectory("tessa-generated-").FullName;
        try
        {
            var parameters = new PglParameters { Intensity = 30 };
            var grains = PglTessellation.Generate(parameters, seed: 3);
            var paths = InputPaths.In(Path.Combine(dir, "inputs"));
            InputFiles.Write(grains, parameters, 3,
                new OrientationSettings([new TextureComponent(20, [0, 0, 1], [1, 1, 1])], MovingAverage: false, Seed: 3), paths);

            var config = ConfigLoader.LoadConfig(Path.Combine(RepoPaths.Root, "examples", "tiny", "config.json")) with
            {
                TessellationPath = paths.Tessellation,
                InnerCellsPath = paths.InnerCells,
                NeighborMatrixPath = paths.NeighborMatrix,
                OrientationSamplePath = paths.Orientations,
            };
            var workspace = Filesystem.CreateRunWorkspace(Path.Combine(dir, "result"), runsInSubdir: false, runIdOverride: "generated");
            var result = Pipeline.Run(new PipelineRequest
            {
                Config = config,
                Workspace = workspace,
                Seed = 42,
                Neper = new StubNeperRunner(),
            });

            var cells = JsonNode.Parse(File.ReadAllText(result.ResultsFile))!.AsArray();
            Assert.Equal(grains.Count, cells.Count);
            Assert.Equal(
                grains.InnerCells.Select(i => i + 1),
                cells.Where(c => c!["is_inner"]!.GetValue<bool>()).Select(c => c!["cid"]!.GetValue<int>()));
            Assert.True(result.LamellaCount > 0);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
