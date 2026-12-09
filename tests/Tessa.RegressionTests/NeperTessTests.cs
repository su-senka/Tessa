using Tessa.Crystallography;
using Tessa.Geometry;
using Tessa.RegressionTests.Support;

namespace Tessa.RegressionTests;

// TessReader on tessellations written by Neper 4.10 (Fixtures/neper; commands in
// Fixtures/neper/README.md): a cube with cubic orientations as Rodrigues vectors, a 2D
// square, a multiscale, a periodic and a cylinder tessellation.
public sealed class NeperTessTests
{
    private static Tessellation Read(string name) => TessReader.Read(RepoPaths.Fixture("neper", name + ".tess"));

    private static double Volume(Tessellation t) =>
        Enumerable.Range(0, t.CellCount).Sum(c => PlaneSection.Volume(PlaneSection.ClipCell(t, c, null).Select(p => p.Polygon)));

    [Fact]
    public void CubeWithCubicRodriguesOrientations()
    {
        var t = Read("cube-rodrigues");
        Assert.Equal(3, t.Dimension);
        Assert.Equal(12, t.CellCount);
        Assert.Equal("cubic", t.CrystalSymmetry);
        Assert.Equal("rodrigues:passive", t.OrientationDescriptor);
        Assert.Equal(1, Volume(t), 9);
        var (min, max) = t.Bounds;
        Assert.Equal(Vec3.Zero, min);
        Assert.Equal(new Vec3(1, 1, 1), max);
        Assert.Equal(12, t.Seeds!.Count);
        // Neper 4.10 writes format 3.5: seed weights are radii (all 0 here, a Voronoi tessellation).
        Assert.Equal("3.5", t.FormatVersion);
        Assert.All(t.Seeds, s => Assert.Equal(0, s.LaguerreWeight));
        Assert.All(t.Orientations!, o => Assert.Equal(3, NeperOrientation.EulerBunge(NeperOrientation.Matrix(t.OrientationDescriptor!, o)).Length));
    }

    [Fact]
    public void TwoDimensionalCellsAreFaces()
    {
        var t = Read("square-2d");
        Assert.Equal(2, t.Dimension);
        Assert.Equal(10, t.CellCount);
        Assert.Empty(t.Polyhedra);
        Assert.Equal(Enumerable.Range(1, 10), t.CellIds!);
        Assert.Equal(1, Enumerable.Range(0, t.CellCount).Sum(c => PlaneSection.Area(t.Faces[c].Select(v => t.Vertices[v]).ToList())), 9);
    }

    [Fact]
    public void MultiscaleCellsKnowTheirParents()
    {
        var t = Read("multiscale");
        Assert.Equal(12, t.CellCount);
        Assert.Equal(1, Volume(t), 9);
        Assert.All(t.ScaleIds!, ids => Assert.Equal(2, ids.Length));
        Assert.Equal(4, t.ScaleIds!.Select(ids => ids[0]).Distinct().Count());
    }

    [Fact]
    public void PeriodicAndCylinderDomains()
    {
        var periodic = Read("periodic");
        Assert.Equal(8, periodic.CellCount);
        Assert.Equal(1, Volume(periodic), 9);

        var cylinder = Read("cylinder");
        Assert.Equal(8, cylinder.CellCount);
        var (min, max) = cylinder.Bounds;
        Assert.Equal(1, max.Z - min.Z, 9);
        // A polygonal prism inscribed in the cylinder: just under the diameter and π r² h.
        Assert.InRange(max.X - min.X, 0.45, 0.5);
        Assert.InRange(Volume(cylinder), 0.18, Math.PI * 0.25 * 0.25);
    }
}
