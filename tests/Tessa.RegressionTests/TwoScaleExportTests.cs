using System.Globalization;
using Tessa.Neper;
using Tessa.RegressionTests.Support;
using Tessa.Runner;
using Tessa.Voronoi;

namespace Tessa.RegressionTests;

// The two-scale Neper export (port of tools.prepare_for_neper). The golden files in
// Fixtures/<fixture>/neper/ were written by the original Python functions (extracted
// verbatim from Lamella-2.2_/core/tools.py) from the same grains and lamellae; the port
// must reproduce every file byte for byte.
public sealed class TwoScaleExportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-neper-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Theory]
    [InlineData("tiny")]
    [InlineData("medium")]
    public void NeperInputFilesMatchTheOriginalCode(string fixture)
    {
        var fixtureCase = fixture == "tiny" ? FixtureCase.Tiny : FixtureCase.Medium;
        var config = fixtureCase.WithInputs(FixtureCase.BaseConfig());
        var inputs = Pipeline.ReadInputs(config);
        var twinning = Pipeline.AnalyzeTwinning(config, inputs);
        var cells = Pipeline.BuildCells(config, inputs, twinning, Pipeline.ComputeGeometry(config, inputs, twinning));
        FixtureCase.Solve(config, cells, seed: 42);

        Pipeline.ExportTwoScale(config, inputs, twinning, cells, _dir, LegacyText.Format);

        var golden = Directory.GetFiles(RepoPaths.Fixture(fixture, "neper")).Select(Path.GetFileName).Order().ToList();
        Assert.Equal(golden, Directory.GetFiles(_dir).Select(Path.GetFileName).Order().ToList());
        foreach (var name in golden)
        {
            TextParity.AssertMatches(
                File.ReadAllText(RepoPaths.Fixture(fixture, "neper", name!)),
                File.ReadAllText(Path.Combine(_dir, name!)),
                $"{fixture}/neper/{name}");
        }
    }

    [Fact]
    public void NeperIsCalledTwiceWithTheOriginalArguments()
    {
        var config = FixtureCase.Tiny.WithInputs(FixtureCase.BaseConfig());
        var inputs = Pipeline.ReadInputs(config);
        var twinning = Pipeline.AnalyzeTwinning(config, inputs);
        var cells = Pipeline.BuildCells(config, inputs, twinning, Pipeline.ComputeGeometry(config, inputs, twinning));
        var layout = Pipeline.ExportTwoScale(config, inputs, twinning, cells, _dir, LegacyText.Format);

        var neper = new StubNeperRunner();
        TwoScaleExport.RunNeper(neper, layout, _dir);

        Assert.Equal(2, neper.Calls.Count);
        Assert.All(neper.Calls, c => Assert.Equal(_dir, c.WorkingDirectory));
        Assert.Equal(
            "-T -n 5 -morphooptiini coo:file(seed),weight:file(weight) -crysym cubic -morpho voronoi " +
            "-ori file(ori,des=euler-bunge:passive) -oridescriptor euler-bunge:passive -o small",
            string.Join(' ', neper.Calls[0].Arguments));
        Assert.Equal(
            "-T -n 5::from_morpho -morphooptiini file(small.tess) " +
            "-morpho voronoi::lamellar(w=msfile(lam_wid),v=msfile(small_normals),pos=msfile(lam_pos)) " +
            "-ori random::file(ori2,des=euler-bunge:passive) -oridescriptor euler-bunge:passive -o 2scale",
            string.Join(' ', neper.Calls[1].Arguments));
    }

    // For Neper 7 the weight file holds the Laguerre weights w = r² (Neper 7 reads seed
    // weights as w, Neper ≤ 6 as √w); every other input file is the original one.
    [Fact]
    public void Neper7InputsSquareTheWeightsAndKeepTheOtherFiles()
    {
        var config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig());
        var inputs = Pipeline.ReadInputs(config);
        var twinning = Pipeline.AnalyzeTwinning(config, inputs);
        var cells = Pipeline.BuildCells(config, inputs, twinning, Pipeline.ComputeGeometry(config, inputs, twinning));
        FixtureCase.Solve(config, cells, seed: 42);

        Pipeline.ExportTwoScale(config, inputs, twinning, cells, _dir, LegacyText.Format, NeperSyntax.Neper7);

        foreach (var golden in Directory.GetFiles(RepoPaths.Fixture("medium", "neper")))
        {
            var name = Path.GetFileName(golden);
            var written = File.ReadAllText(Path.Combine(_dir, name));
            if (name != "weight")
            {
                TextParity.AssertMatches(File.ReadAllText(golden), written, $"medium/neper/{name}");
                continue;
            }
            var radii = File.ReadAllLines(golden).Select(l => double.Parse(l, CultureInfo.InvariantCulture)).ToList();
            Assert.Equal(radii.Select(r => Infra.PythonFloat.Repr(r * r)), File.ReadAllLines(Path.Combine(_dir, name)));
            Assert.Contains(radii, r => r != 0 && r != 1);
        }
    }

    // The arguments follow the detected version: Neper 7 names the regularization "-reg".
    [Fact]
    public void Neper7RunsUseTheNewOptionNames()
    {
        var config = FixtureCase.Tiny.WithInputs(FixtureCase.BaseConfig());
        var inputs = Pipeline.ReadInputs(config);
        var twinning = Pipeline.AnalyzeTwinning(config, inputs);
        var cells = Pipeline.BuildCells(config, inputs, twinning, Pipeline.ComputeGeometry(config, inputs, twinning));
        var layout = Pipeline.ExportTwoScale(config, inputs, twinning, cells, _dir, LegacyText.Format, NeperSyntax.Neper7);

        var neper = new StubNeperRunner { Version = NeperVersion.Parse("7.0.1") };
        TwoScaleExport.RunNeper(neper, layout, _dir, regularization: true);

        Assert.Equal(
            "-T -n 5 -morphooptiini coo:file(seed),weight:file(weight) -crysym cubic -morpho voronoi " +
            "-ori file(ori,des=euler-bunge:passive) -oridescriptor euler-bunge:passive -o small",
            string.Join(' ', neper.Calls[0].Arguments));
        Assert.Equal(
            "-T -reg 1 -n 5::from_morpho -morphooptiini file(small.tess) " +
            "-morpho voronoi::lamellar(w=msfile(lam_wid),v=msfile(small_normals),pos=msfile(lam_pos)) " +
            "-ori random::file(ori2,des=euler-bunge:passive) -oridescriptor euler-bunge:passive -o 2scale",
            string.Join(' ', neper.Calls[1].Arguments));
    }

    // A whole run writes the inputs for the Neper it runs and records which in run.json.
    [Theory]
    [InlineData(null, "legacy")]
    [InlineData("4.10.2-22", "legacy")]
    [InlineData("7.0.1", "neper7")]
    public void RunsWriteInputsForTheDetectedNeper(string? version, string syntax)
    {
        var config = FixtureCase.Tiny.WithInputs(FixtureCase.BaseConfig());
        (System.Text.Json.Nodes.JsonNode Neper, List<double> Weights) Run(string id, NeperVersion? v)
        {
            var result = Pipeline.Run(new PipelineRequest
            {
                Config = config,
                Workspace = Infra.Filesystem.CreateRunWorkspace(_dir, runsInSubdir: false, runIdOverride: id),
                Seed = 42,
                Neper = new StubNeperRunner { Version = v },
            });
            var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(result.ManifestFile))!;
            var weights = File.ReadAllLines(Path.Combine(result.Workspace.ArtifactsDir, "neper", "weight"))
                .Select(l => double.Parse(l, CultureInfo.InvariantCulture)).ToList();
            return (manifest["neper"]!, weights);
        }

        var (neper, weights) = Run("run", NeperVersion.Parse(version));
        var (_, radii) = Run("reference", null);

        Assert.True(neper["ran"]!.GetValue<bool>());
        Assert.Equal(version, neper["version"]?.GetValue<string>());
        Assert.Equal(syntax, neper["input_syntax"]!.GetValue<string>());
        Assert.Equal(syntax == "neper7" ? radii.Select(r => r * r) : radii, weights);
    }

    // model.neper_regularization restores the original second pass exactly.
    [Fact]
    public void RegularizationRestoresTheOriginalSecondPass()
    {
        Assert.Equal(
            "-T -regularization 1 -n 5::from_morpho -morphooptiini file(small.tess) " +
            "-morpho voronoi::lamellar(w=msfile(lam_wid),v=msfile(small_normals),pos=msfile(lam_pos)) " +
            "-ori random::file(ori2,des=euler-bunge:passive) -oridescriptor euler-bunge:passive -o 2scale",
            string.Join(' ', TwoScaleExport.SecondTessellationArguments(5, regularization: true)));
    }

    // Runs the real Neper when it is installed (it is not a build requirement).
    [Fact]
    public void RealNeperBuildsBothTessellationsWhenInstalled()
    {
        var neperPath = NeperExecutable.Discover();
        if (neperPath is null) return;
        Assert.NotNull(NeperVersion.Detect(neperPath));

        var config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig());
        var inputs = Pipeline.ReadInputs(config);
        var twinning = Pipeline.AnalyzeTwinning(config, inputs);
        var cells = Pipeline.BuildCells(config, inputs, twinning, Pipeline.ComputeGeometry(config, inputs, twinning));
        FixtureCase.Solve(config, cells, seed: 42);
        var layout = Pipeline.ExportTwoScale(config, inputs, twinning, cells, _dir, LegacyText.Format);

        var (small, twoScale) = TwoScaleExport.RunNeper(new NeperProcessRunner(neperPath), layout, _dir);

        Assert.Equal(layout.Cells.Count, Infra.TessellationIo.ReadHeader(small).CellCount);
        Assert.True(Infra.TessellationIo.ReadHeader(twoScale).CellCount >= layout.Cells.Count);
    }
}
