using Tessa.Analysis;
using Tessa.Infra;
using Tessa.Plotting;
using Tessa.RegressionTests.Support;
using Tessa.Runner;

namespace Tessa.RegressionTests;

// The thesis figures: R conventions used by the diagnostics, and every figure rendering.
public sealed class FiguresTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-figures-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void PPointsMatchesR()
    {
        // R: ppoints(5) and ppoints(12)[c(1, 12)]
        Assert.Equal([0.11904761904761904, 0.30952380952380953, 0.5, 0.69047619047619047, 0.88095238095238093],
            Figures.PPoints(5));
        var twelve = Figures.PPoints(12);
        Assert.Equal(0.041666666666666664, twelve[0]);
        Assert.Equal(0.95833333333333337, twelve[^1]);
    }

    [Fact]
    public void QuantileIsRType7()
    {
        // R: quantile(c(1, 2, 4, 8, 16), c(0.25, 0.75)) → 2, 8; quantile(1:4, 0.3) → 1.9
        Assert.Equal(2, Figures.Quantile([1, 2, 4, 8, 16], 0.25));
        Assert.Equal(8, Figures.Quantile([1, 2, 4, 8, 16], 0.75));
        Assert.Equal(1.9, Figures.Quantile([1, 2, 3, 4], 0.3), 12);
    }

    [Fact]
    public void AllFiguresRender()
    {
        var config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig());
        var result = Pipeline.Run(new PipelineRequest
        {
            Config = config,
            Workspace = Filesystem.CreateRunWorkspace(Path.Combine(_dir, "runs"), runsInSubdir: false, runIdOverride: "m"),
            Seed = 42,
            Neper = new StubNeperRunner(),
        });
        var run = RunData.Load(result.ResultsFile);
        var data = DataTable.LoadCsv(RepoPaths.Fixture("stats", "synthetic.csv"));
        var model = LinearModel.Fit("TSED ~ 0 + epsilon:model + I(epsilon^2):model", data);
        var global = LinearModel.Fit("TSED ~ 0 + epsilon + I(epsilon^2) + I(kappa*epsilon)", data);

        List<string> files =
        [
            Figures.Distributions([("a", run), ("b", run)], DistributionMetric.Propensity, Path.Combine(_dir, "p.png")),
            Figures.Distributions([("a", run)], DistributionMetric.VolumeFraction, Path.Combine(_dir, "v.png")),
            .. Figures.LamellaDensity(run, Path.Combine(_dir, "lam")),
            Figures.NeighborCounts([1, 2, 2, 3, 5], Path.Combine(_dir, "n.png")),
            Figures.GrainVolumes(run.Cells.Select(c => c.Volume).ToList(), Path.Combine(_dir, "vol.svg")),
            Figures.RegressionDiagnostics(model, Path.Combine(_dir, "d.png")),
            Figures.RegressionCurves(model, data, "epsilon", "model", 0.05, 0.2, Path.Combine(_dir, "c.png")),
            Figures.RegressionHeatmap([0.05, 0.1, 0.2], [0, 10, 30],
                (e, k) => global.Predict(new DataTable(new Dictionary<string, double[]> { ["epsilon"] = [e], ["kappa"] = [k] }))[0],
                "epsilon", "kappa", "TSED", Path.Combine(_dir, "h.png")),
        ];

        Assert.Equal(9, files.Count); // incl. both lamella figures for the medium run
        foreach (var file in files)
        {
            var bytes = File.ReadAllBytes(file);
            Assert.True(bytes.Length > 2000, $"{file} is suspiciously small");
            if (file.EndsWith(".png", StringComparison.Ordinal))
                Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], bytes[..4]);
            else
                Assert.Contains("<svg", System.Text.Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        }
    }
}
