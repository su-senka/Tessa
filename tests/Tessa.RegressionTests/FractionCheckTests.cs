using System.Globalization;
using Tessa.Neper;
using Tessa.RegressionTests.Support;
using Tessa.Runner;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.RegressionTests;

// fraction_check.csv: the twin volume fraction of each grain from the solver to the Neper input.
public sealed class FractionCheckTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-fraction-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private (List<FractionCheck.Row> Rows, List<Cell> Cells, TwoScaleLayout Layout) Run(
        FixtureCase fixture, bool consistent = false)
    {
        var config = fixture.WithInputs(FixtureCase.BaseConfig());
        var inputs = Pipeline.ReadInputs(config);
        var twinning = Pipeline.AnalyzeTwinning(config, inputs);
        var cells = Pipeline.BuildCells(config, inputs, twinning, Pipeline.ComputeGeometry(config, inputs, twinning));
        FixtureCase.Solve(config, cells, seed: 42);
        var layout = Pipeline.ExportTwoScale(config, inputs, twinning, cells, _dir, LegacyText.Format);
        return (FractionCheck.Compute(inputs, twinning, cells, layout, consistent), cells, layout);
    }

    // On the medium fixture (125 grains, 17 twinning): the grains fill the cube, the exact
    // fractions stay within the volume-function sampling error of the solver's, and nothing
    // is skipped in the Neper input.
    [Fact]
    public void ExactFractionsAgreeWithTheSolver()
    {
        var (rows, cells, layout) = Run(FixtureCase.Medium);

        Assert.Equal(cells.Count, rows.Count);
        Assert.Equal(cells.Select(c => c.Cid), rows.Select(r => r.Cid));
        Assert.Equal(1.0, rows.Where(r => r.NeperId is not null).Sum(r => r.CubeVolume), 9);
        Assert.Equal(layout.Cells.Count, rows.Count(r => r.NeperId is not null));

        foreach (var r in rows)
        {
            if (r.Lamellae == 0)
            {
                Assert.Equal(0.0, r.ExactFraction);
                Assert.Equal(0.0, r.CubeFraction);
                continue;
            }
            Assert.True(r.Twins);
            Assert.InRange(r.ExactFraction - r.SolverFraction, -0.02, 0.02);
            Assert.InRange(r.CubeFraction, 0.0, 1.0);
        }

        var summary = FractionCheck.Summary(rows);
        Assert.Equal(17, summary["twinning_grains"]!.GetValue<int>());
        Assert.Equal(0, summary["neper_input"]!["grains_with_skipped_segments"]!.GetValue<int>());
        Assert.Equal(0, summary["neper_input"]!["grains_with_misassigned_orientations"]!.GetValue<int>());
    }

    // A narrow segment: the original export skips its width but keeps its orientation line
    // (so later layers get their neighbour's orientation); the consistent export drops both.
    // ExportedGrain must describe exactly what WriteInputs writes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExportAccountingMatchesTheWrittenFiles(bool consistent)
    {
        var (_, _, layout) = Run(FixtureCase.Tiny);
        var narrow = new List<Segment> { new(0.3, false), new(0.0004, true), new(0.2, false), new(0.1, true), new(0.0002, false) };
        var segments = layout.Segments.ToList();
        segments[0] = narrow;
        var modified = new TwoScaleLayout(layout.Cells, segments);
        var dir = Path.Combine(_dir, consistent ? "consistent" : "original");
        TwoScaleExport.WriteInputs(modified, dir, consistent);

        var lamWid = File.ReadAllLines(Path.Combine(dir, "lam_wid"));
        for (int i = 0; i < segments.Count; i++)
        {
            var grain = TwoScaleExport.Exported(segments[i], consistent);
            var entries = lamWid[i].Split(' ')[1].Split(':').Where(e => e.Length > 0).ToList();
            if (segments[i].Count == 1 || grain.Widths.Count == 1) entries.Remove("0"); // "w:0"
            Assert.Equal(grain.Widths.Select(w => w.Length), entries.Select(e => double.Parse(e, CultureInfo.InvariantCulture)));
            Assert.Equal(grain.Orientations, File.ReadAllLines(Path.Combine(dir, $"cell{i + 1}")).Length);
        }

        var first = TwoScaleExport.Exported(narrow, consistent);
        Assert.Equal([0.3, 0.2, 0.1], first.Widths.Select(w => w.Length));
        Assert.Equal(consistent ? 3 : 5, first.Orientations);
        Assert.Equal(!consistent, !first.OrientationsMatch);
        Assert.Equal([0.0004, 0.0002], first.Skipped.Select(s => s.Length));
    }
}
