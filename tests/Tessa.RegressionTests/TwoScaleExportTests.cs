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
            Assert.True(
                File.ReadAllBytes(RepoPaths.Fixture(fixture, "neper", name!)).AsSpan()
                    .SequenceEqual(File.ReadAllBytes(Path.Combine(_dir, name!))),
                $"{fixture}/neper/{name} differs from the original code's output");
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
