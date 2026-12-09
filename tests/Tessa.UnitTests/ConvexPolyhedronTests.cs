using Tessa.Geometry;
using Tessa.Voronoi;
using Xunit;

namespace Tessa.UnitTests;

public class ConvexPolyhedronTests
{
    [Fact]
    public void ClippingAndSlabsOfACube()
    {
        var cube = ConvexPolyhedron.UnitCube;
        Assert.Equal(1, cube.Volume(), 14);
        var half = cube.Clip(new Vec3(1, 0, 0), 0.5);
        Assert.Equal(0.5, half.Volume(), 14);
        Assert.Equal((0.0, 0.5), half.Extent(new Vec3(1, 0, 0), Vec3.Zero));
        // A corner: x + y + z ≤ 1 cuts off a tetrahedron of volume 1/6.
        var n = new Vec3(1, 1, 1).Normalized();
        Assert.Equal(1.0 / 6, cube.Clip(n, 1 / Math.Sqrt(3)).Volume(), 13);
        Assert.Equal(0.2, cube.Slab(new Vec3(0, 0, 1), new Vec3(0.5, 0.5, 0.5), -0.1, 0.1).Volume(), 13);
        // Planes that miss leave it unchanged or empty.
        Assert.Same(cube, cube.Clip(new Vec3(0, 1, 0), 2));
        Assert.True(cube.Clip(new Vec3(0, 1, 0), -1).IsEmpty);
        Assert.Equal(0, cube.Clip(new Vec3(0, 1, 0), -1).Volume());
    }

    [Fact]
    public void ClippedFacesStayOrientedOutwards()
    {
        var piece = ConvexPolyhedron.UnitCube.Clip(new Vec3(0.3, -0.8, 0.52).Normalized(), 0.1).Clip(new Vec3(-1, 0.2, 0.1).Normalized(), -0.2);
        var centre = piece.Faces.SelectMany(f => f).Aggregate(Vec3.Zero, (s, p) => s + p) / piece.Faces.Sum(f => f.Length);
        foreach (var f in piece.Faces)
            Assert.True(Vec3.Dot(Vec3.Newell(f), f[0] - centre) > 0);
        // Every edge belongs to two faces, once in each direction.
        var edges = piece.Faces.SelectMany(f => f.Select((p, i) => (p, f[(i + 1) % f.Length]))).ToList();
        Assert.All(edges, e => Assert.Contains((e.Item2, e.p), edges));
    }

    [Fact]
    public void LaguerreCellsMatchVoroPlusPlus()
    {
        var rng = new Random(7);
        var generators = Enumerable.Range(0, 30)
            .Select(_ => (IReadOnlyList<double>)[rng.NextDouble(), rng.NextDouble(), rng.NextDouble()]).ToList();
        var radii = Enumerable.Range(0, 30).Select(_ => 0.05 + 0.1 * rng.NextDouble()).ToList();
        var laguerre = LaguerreCells.Compute(generators, radii);
        var clipped = CellPolyhedra.Compute(generators, radii);
        double cube = 0;
        for (int i = 0; i < generators.Count; i++)
        {
            var cell = ConvexPolyhedron.LaguerreCell(generators, radii, i, laguerre.NeighborsOf(i).ToArray());
            Assert.Equal(laguerre.Volumes[i], cell.Volume(), 10);
            var inCube = ConvexPolyhedron.FromCell(clipped, i);
            double v = inCube.Volume();
            cube += v;
            var bounded = cell;
            foreach (var (normal, offset) in new[] { (new Vec3(1, 0, 0), 1.0), (new Vec3(-1, 0, 0), 0), (new Vec3(0, 1, 0), 1),
                (new Vec3(0, -1, 0), 0), (new Vec3(0, 0, 1), 1), (new Vec3(0, 0, -1), 0) })
                bounded = bounded.Clip(normal, offset);
            Assert.Equal(v, bounded.Volume(), 10);
        }
        Assert.Equal(1, cube, 10);
    }

    [Fact]
    public void NucleationSitesOfACube()
    {
        // A cube inside the domain, n = z: the four sides spread their area evenly over t, the
        // two caps sit at the ends; the vertical edges spread evenly, the cap edges at the ends.
        var cube = ConvexPolyhedron.Box(new Vec3(0.2, 0.2, 0.2), new Vec3(0.6, 0.6, 0.6));
        var n = new Vec3(0, 0, 1);
        var g = new Vec3(0.4, 0.4, 0.4);
        var area = Tessa.Runner.NucleationSites.Cdf(cube, n, g, -0.2, 0.2, Tessa.Config.LamellaNucleation.Boundary)!;
        int bins = Tessa.Runner.NucleationSites.Bins;
        // Below the middle: half the sides and the bottom cap, (0.32 + 0.16) / 0.96.
        Assert.Equal(0.5, area[bins / 2 - 1], 12);
        Assert.Equal((0.16 + 0.64 / bins) / 0.96, area[0], 12);
        var edges = Tessa.Runner.NucleationSites.Cdf(cube, n, g, -0.2, 0.2, Tessa.Config.LamellaNucleation.TripleJunction)!;
        Assert.Equal((1.6 + 1.6 / bins) / 4.8, edges[0], 12);
        Assert.Equal(1, edges[^1]);
        // Faces on the padded domain box aren't grain boundaries.
        var corner = ConvexPolyhedron.Box(new Vec3(-0.5, -0.5, -0.5), new Vec3(0.5, 0.5, 0.5));
        var cdf = Tessa.Runner.NucleationSites.Cdf(corner, new Vec3(1, 0, 0), Vec3.Zero, -0.5, 0.5, Tessa.Config.LamellaNucleation.Boundary)!;
        Assert.Equal(2.0 / bins / 3, cdf[0], 12); // strips of the faces y = 0.5 and z = 0.5
    }

    [Fact]
    public void ANucleationSiteIsDrawnFromItsBin()
    {
        var cell = new Tessa.Solver.Cell(1, [0.5, 0.5, 0.5], 0.1, -1, 1, 0.3, [0, 0, 1], 1, [0, 1]) { NucleationCdf = [0.5, 0.5, 0.75, 1] };
        Assert.Equal(-1, cell.SampleNucleationSite(0), 12);
        Assert.Equal(-0.75, cell.SampleNucleationSite(0.25), 12);
        Assert.Equal(0.25, cell.SampleNucleationSite(0.625), 12);
        Assert.Equal(0.75, cell.SampleNucleationSite(0.875), 12);
    }
}
