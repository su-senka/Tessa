using Tessa.RegressionTests.Support;
using Tessa.Runner;
using Tessa.Voronoi;

namespace Tessa.RegressionTests;

// tessa_slab_volumes: exact volume of the part of a cell between two planes along its normal.
public class SlabVolumeTests
{
    // One generator: the cell is the padded box, or the unit cube when clipped.
    [Fact]
    public void SlabOfASingleCellIsExact()
    {
        double[][] generator = [[0.5, 0.5, 0.5]];
        double[][] normal = [[2.0, 0.0, 0.0]]; // normalised by the library
        Slab[][] slabs = [[new(-0.1, 0.2), new(-5, 5), new(0.6, 0.9), new(0.1, 0.1)]];

        var clipped = FeretGeometry.ComputeSlabVolumes(generator, [0.0], normal, slabs, clipToUnitCube: true);
        Assert.Equal(1.0, clipped.CellVolumes[0], 12);
        Assert.Equal([0.3, 1.0, 0.0, 0.0], clipped.Slabs[0].Select(v => Math.Round(v, 12)));

        var padded = FeretGeometry.ComputeSlabVolumes(generator, [0.0], normal, slabs, clipToUnitCube: false, domainPadding: 0.5);
        Assert.Equal(8.0, padded.CellVolumes[0], 12);
        Assert.Equal(0.3 * 4.0, padded.Slabs[0][0], 12);
        Assert.Equal(8.0, padded.Slabs[0][1], 12);
        Assert.Equal(0.3 * 4.0, padded.Slabs[0][2], 12); // t spans [-1, 1] in the padded box
    }

    // A slab from below the cell to a volume-function cut gives that cut's volume, and the
    // cell volume matches tessa_feret_full (same tessellation, same t).
    [Fact]
    public void SlabsReproduceTheVolumeFunction()
    {
        var (generators, radii) = Pipeline.ReadTessellation(RepoPaths.Fixture("medium", "tessellation"));
        var normals = File.ReadAllLines(RepoPaths.Fixture("medium", "normals"))
            .Where(l => l.Trim().Length > 0)
            .Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries).Skip(1)
                .Select(s => double.Parse(s, System.Globalization.CultureInfo.InvariantCulture)).ToArray())
            .ToList();
        var feret = FeretGeometry.Compute(generators, radii, normals);
        int samples = feret.VolumeFunctions![0].Length - 1;

        var slabs = feret.A.Select((a, i) =>
        {
            double b = feret.B[i];
            double below = a - 1.0;
            return (IReadOnlyList<Slab>)new[] { 25, 50, 99 }
                .Select(k => new Slab(below, a + (b - a) * k / samples)).ToArray();
        }).ToList();
        var result = FeretGeometry.ComputeSlabVolumes(generators, radii, normals, slabs, clipToUnitCube: false);

        for (int i = 0; i < radii.Count; i++)
        {
            Assert.Equal(feret.CellVolumes[i], result.CellVolumes[i]);
            var row = feret.VolumeFunctions[i];
            Assert.Equal(row[25], result.Slabs[i][0], 1e-12);
            Assert.Equal(row[50], result.Slabs[i][1], 1e-12);
            Assert.Equal(row[99], result.Slabs[i][2], 1e-12);
        }
    }

    // Slabs that tile [a, b] sum to the cell volume, clipped or not.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TilingSlabsSumToTheCellVolume(bool clip)
    {
        var (generators, radii) = Pipeline.ReadTessellation(RepoPaths.Fixture("medium", "tessellation"));
        var normals = generators.Select((_, i) => new[] { 1.0, 0.3 * (i % 3), -0.2 * (i % 5) }).ToList();
        var feret = clip
            ? FeretGeometry.ComputeClippedToUnitCube(generators, radii, normals)
            : FeretGeometry.Compute(generators, radii, normals);

        var slabs = feret.A.Select((a, i) =>
        {
            double b = feret.B[i];
            var cuts = Enumerable.Range(0, 8).Select(k => a + (b - a) * k / 7).ToArray();
            return (IReadOnlyList<Slab>)cuts.Zip(cuts.Skip(1), (lo, hi) => new Slab(lo, hi)).ToArray();
        }).ToList();
        var result = FeretGeometry.ComputeSlabVolumes(generators, radii, normals, slabs, clip);

        for (int i = 0; i < radii.Count; i++)
        {
            Assert.Equal(feret.CellVolumes[i], result.CellVolumes[i]);
            Assert.Equal(result.CellVolumes[i], result.Slabs[i].Sum(), 1e-12);
        }
    }

    [Fact]
    public void InvertedSlabIsRejected()
    {
        Slab[][] slabs = [[new(0.2, 0.1)]];
        var ex = Assert.Throws<GeometryException>(() =>
            FeretGeometry.ComputeSlabVolumes([[0.5, 0.5, 0.5]], [0.0], [[1.0, 0, 0]], slabs, clipToUnitCube: true));
        Assert.Contains("lower bound", ex.Message);
    }
}
