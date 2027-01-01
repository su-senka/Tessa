using Tessa.Config;
using Tessa.RegressionTests.Support;
using Tessa.Runner;

namespace Tessa.RegressionTests;

// critical_propensity_smallest_cell / _largest_cell reach the Hall–Petch thresholds.
public class TwinningThresholdTests
{
    private static List<Tessa.Solver.Cell> Cells(double smallest, double largest, ThresholdCells thresholdCells)
    {
        var config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig()) with
        {
            CriticalPropensitySmallestCell = smallest,
            CriticalPropensityLargestCell = largest,
            Model = new ModelOptions { ThresholdCells = thresholdCells },
        };
        return Pipeline.PrepareCells(config, Pipeline.ReadInputs(config));
    }

    [Theory]
    [InlineData(0.4, 0.2, ThresholdCells.Inner)] // the paper (default)
    [InlineData(0.2, 0.4, ThresholdCells.Inner)] // the reverse
    [InlineData(0.4, 0.2, ThresholdCells.All)] // the original code
    public void ConfiguredPropensitiesSetTheExtremeThresholds(double smallest, double largest, ThresholdCells thresholdCells)
    {
        var cells = Cells(smallest, largest, thresholdCells);

        var bySize = cells.Where(c => thresholdCells == ThresholdCells.All || c.IsInner).OrderBy(c => c.Volume).ToList();
        Assert.Equal(smallest, bySize[0].TwinningThreshold, 12);
        Assert.Equal(largest, bySize[^1].TwinningThreshold, 12);
        Assert.All(cells, c => Assert.InRange(c.TwinningThreshold, Math.Min(smallest, largest), Math.Max(smallest, largest)));
    }

    // The fixture's largest grain is cut by the window boundary. Taking V_max over the inner
    // grains narrows the range, which lowers every inner grain's threshold.
    [Fact]
    public void InnerCellsGiveTheInnerGrainsLowerThresholds()
    {
        var inner = Cells(0.4, 0.2, ThresholdCells.Inner);
        var all = Cells(0.4, 0.2, ThresholdCells.All);

        Assert.True(all.Where(c => !c.IsInner).Max(c => c.Volume) > inner.Where(c => c.IsInner).Max(c => c.Volume));
        Assert.Contains(inner, c => c.IsInner && c.TwinningThreshold < all[inner.IndexOf(c)].TwinningThreshold - 0.01);
        for (int i = 0; i < inner.Count; i++)
        {
            if (inner[i].IsInner)
                Assert.True(inner[i].TwinningThreshold <= all[i].TwinningThreshold + 1e-15, $"cell {inner[i].Cid}");
        }
    }
}
