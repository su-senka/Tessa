using Tessa.Voronoi;

namespace Tessa.UnitTests;

public class VoronoiTests
{
    private static readonly double[][] Center = [[0.5, 0.5, 0.5]];
    private static readonly double[] ZeroRadius = [0.0];
    private static readonly double[][] AlongZ = [[0.0, 0.0, 1.0]];

    // A single generator owns the whole container: in the padded domain [-0.5, 1.5]^3 its
    // cell is a cube of side 2 centred on the generator.
    [Fact]
    public void SingleCellFillsPaddedDomain()
    {
        var result = FeretGeometry.Compute(Center, ZeroRadius, AlongZ);

        Assert.Equal(-1.0, result.A[0], 12);
        Assert.Equal(1.0, result.B[0], 12);
        Assert.Equal(8.0, result.CellVolumes[0], 12);
    }

    [Fact]
    public void VolumeFunctionOfBoxGrowsLinearly()
    {
        var result = FeretGeometry.Compute(Center, ZeroRadius, AlongZ, samples: 10);

        var row = Assert.Single(result.VolumeFunctions!);
        Assert.Equal(11, row.Length);
        for (int k = 0; k <= 10; k++)
            Assert.Equal(8.0 * k / 10, row[k], 10);
    }

    [Fact]
    public void DirectionIsNormalisedInternally()
    {
        var unit = FeretGeometry.Compute(Center, ZeroRadius, AlongZ);
        var scaled = FeretGeometry.Compute(Center, ZeroRadius, [[0.0, 0.0, 7.0]]);

        Assert.Equal(unit.A, scaled.A);
        Assert.Equal(unit.B, scaled.B);
    }

    [Fact]
    public void UnitCubeClippingGivesUnitCell()
    {
        var result = FeretGeometry.ComputeClippedToUnitCube(Center, ZeroRadius, AlongZ);

        Assert.Equal(-0.5, result.A[0], 12);
        Assert.Equal(0.5, result.B[0], 12);
        Assert.Equal(1.0, result.CellVolumes[0], 12);
        Assert.Null(result.VolumeFunctions);
    }

    [Fact]
    public void TwoCellsSplitTheBoxAtTheBisector()
    {
        double[][] generators = [[0.25, 0.5, 0.5], [0.75, 0.5, 0.5]];
        double[][] alongX = [[1.0, 0.0, 0.0], [1.0, 0.0, 0.0]];
        var result = FeretGeometry.ComputeClippedToUnitCube(generators, [0.0, 0.0], alongX);

        Assert.Equal(-0.25, result.A[0], 12);
        Assert.Equal(0.25, result.B[0], 12);
        Assert.Equal(0.5, result.CellVolumes[0], 12);
        Assert.Equal(0.5, result.CellVolumes[1], 12);
    }

    [Fact]
    public void GeneratorOutsideDomainIsReported()
    {
        var ex = Assert.Throws<GeometryException>(
            () => FeretGeometry.Compute([[3.0, 0.5, 0.5]], ZeroRadius, AlongZ));
        Assert.Equal(2, ex.Status);
        Assert.Contains("outside the box", ex.Message);
    }

    [Fact]
    public void ZeroLengthDirectionIsReported()
    {
        var ex = Assert.Throws<GeometryException>(
            () => FeretGeometry.Compute(Center, ZeroRadius, [[0.0, 0.0, 0.0]]));
        Assert.Equal(1, ex.Status);
        Assert.Contains("zero-length normal", ex.Message);
    }

    [Fact]
    public void MismatchedInputLengthsAreRejected()
    {
        Assert.Throws<ArgumentException>(
            () => FeretGeometry.Compute(Center, [0.0, 0.0], AlongZ));
    }

    [Fact]
    public void NativeLibraryReportsExpectedAbiVersion()
    {
        Assert.Equal(1, FeretGeometry.EnsureNativeLibrary());
    }

    // C++ ostream defaults (%g, 6 significant digits), as written by the former Feret tool.
    [Theory]
    [InlineData(-0.74970248771646963, "-0.749702")]
    [InlineData(0.80198362145523427, "0.801984")]
    [InlineData(3.2477612e-06, "3.24776e-06")]
    [InlineData(1.6375200000000001, "1.63752")]
    [InlineData(0.0, "0")]
    [InlineData(123456789.0, "1.23457e+08")]
    [InlineData(100000.0, "100000")]
    [InlineData(1000000.0, "1e+06")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.00001, "1e-05")]
    public void LegacyTextMatchesIostreamDefaults(double value, string expected)
    {
        Assert.Equal(expected, LegacyText.Format(value));
    }

    [Fact]
    public void LegacyRoundingGoesThroughTheText()
    {
        Assert.Equal(-0.749702, LegacyText.Round(-0.74970248771646963));
        Assert.Equal(3.24776e-06, LegacyText.Round(3.2477612e-06));
    }
}
