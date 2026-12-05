using Tessa.RegressionTests.Support;
using Tessa.Runner;

namespace Tessa.RegressionTests;

// critical_propensity_smallest_cell / _largest_cell reach the Hall–Petch thresholds.
public class TwinningThresholdTests
{
    [Theory]
    [InlineData(0.4, 0.2)] // the original code (default)
    [InlineData(0.2, 0.4)] // the reverse
    public void ConfiguredPropensitiesSetTheExtremeThresholds(double smallest, double largest)
    {
        var config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig()) with
        {
            CriticalPropensitySmallestCell = smallest,
            CriticalPropensityLargestCell = largest,
        };
        var inputs = Pipeline.ReadInputs(config);
        var cells = Pipeline.PrepareCells(config, inputs);

        var bySize = cells.OrderBy(c => c.Volume).ToList();
        Assert.Equal(smallest, bySize[0].TwinningThreshold, 12);
        Assert.Equal(largest, bySize[^1].TwinningThreshold, 12);
        Assert.All(cells, c => Assert.InRange(c.TwinningThreshold, Math.Min(smallest, largest), Math.Max(smallest, largest)));
    }
}
