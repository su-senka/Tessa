using Tessa.RegressionTests.Support;
using Tessa.Runner;

namespace Tessa.RegressionTests;

// model.lamella_width_exponent: widths ∝ L^α relative to the median inner grain.
public sealed class LamellaWidthExponentTests
{
    [Fact]
    public void WidthsScaleWithThePowerOfTheFeretLength()
    {
        var reference = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig());
        var root = reference with { Model = reference.Model with { LamellaWidthExponent = 0.5 } };
        var inputs = Pipeline.ReadInputs(reference);
        var twinning = Pipeline.AnalyzeTwinning(reference, inputs);
        var feret = Pipeline.ComputeGeometry(reference, inputs, twinning);
        var linear = Pipeline.BuildCells(reference, inputs, twinning, feret);
        var sqrt = Pipeline.BuildCells(root, inputs, twinning, feret);
        double median = Pipeline.MedianInnerFeretLength(inputs, feret);

        for (int i = 0; i < linear.Count; i++)
        {
            double length = Math.Abs(linear[i].B - linear[i].A);
            Assert.Equal(length * reference.MinLamellaWidth, linear[i].MinLamellaWidth, 1e-15);
            // Absolute widths ∝ √(L · L_med): relative widths fall with L.
            Assert.Equal(Math.Sqrt(length * median) * reference.MinLamellaWidth, sqrt[i].MinLamellaWidth, 1e-12);
            Assert.Equal(Math.Sqrt(length * median) * reference.MaxLamellaWidth, sqrt[i].MaxLamellaWidth, 1e-12);
            // Everything else is unchanged.
            Assert.Equal(linear[i].MinDistanceAmongLamellae, sqrt[i].MinDistanceAmongLamellae);
            Assert.Equal(linear[i].TwinningThreshold, sqrt[i].TwinningThreshold);
        }
        Assert.Contains(sqrt, c => Math.Abs(c.B - c.A) > median && c.MaxLamellaWidth < Math.Abs(c.B - c.A) * reference.MaxLamellaWidth);
    }
}
