using Tessa.Config;
using Tessa.Crystallography;
using Tessa.Geometry;
using Tessa.Infra;
using Tessa.RegressionTests.Support;
using Tessa.Runner;

namespace Tessa.RegressionTests;

// A virtual EBSD map of the tiny example run: the ground truth of every grid point is the
// section polygon it lies in, with the grain's variant on twin points, and the map's twin
// share per grain is the exact section's.
public sealed class VirtualEbsdRunTests : IDisposable
{
    private readonly string _target = Directory.CreateTempSubdirectory("tessa-ebsd-").FullName;

    public void Dispose() => Directory.Delete(_target, recursive: true);

    private string RunTiny() => Pipeline.Run(new PipelineRequest
    {
        Config = ConfigLoader.LoadConfig(Path.Combine(RepoPaths.Root, "examples", "tiny", "config.json")),
        Workspace = Filesystem.CreateRunWorkspace(_target, runsInSubdir: false, runIdOverride: "ebsd"),
        Seed = 42,
        Neper = new StubNeperRunner(),
    }).Workspace.WorkspaceDir;

    [Fact]
    public void GroundTruthIsTheExactSection()
    {
        var run = RunTiny();
        var plane = new SectionPlane(new Vec3(0, 0, 1), 0.5);
        var map = VirtualEbsd.FromRun(run, plane, new VirtualEbsd.Options { Step = 0.01 });
        Assert.Equal((100, 100), (map.Columns, map.Rows));
        Assert.Equal("ebsd", map.Options.Name);

        var (built, twinning) = Pipeline.LoadGeometryAndTwinning(run);
        var geometry = built.Geometry;
        var tessellation = new Tessellation(geometry.Vertices, geometry.Faces.Select(f => f.Vertices).ToList(),
            geometry.SubCellFaces.Select(l => l.Select(x => (x.Face, x.Front)).ToArray()).ToList(), null, null, null);
        var polygons = PlaneSection.Cut(tessellation, plane).ToDictionary(p => p.Cell);
        var (u, v) = plane.Basis;
        foreach (var p in map.Points)
        {
            Assert.True(p.Region >= 0);
            var polygon = polygons[p.Region].Points.Select(q => (Vec3.Dot(q, u), Vec3.Dot(q, v))).ToArray();
            Assert.True(Inside(polygon, p.U, p.V), $"point {p.Index} outside sub-cell {p.Region}");
            var region = map.Regions[p.Region];
            var sub = geometry.SubCells[p.Region];
            Assert.Equal(sub.IsLamella, region.IsTwin);
            Assert.Equal(built.Layout.Cells[sub.Grain].Cid, region.Cid);
            Assert.Equal(region.IsTwin ? twinning.Variants[region.Cid - 1] + 1 : 0, region.Variant);
        }
        Assert.Contains(map.Regions, r => r.IsTwin && r.Variant > 0);

        // Twin share per grain: grid vs exact (grains with at least 500 points).
        var exact = SectionStatistics.Compute(geometry, [plane]).Grains.ToDictionary(g => g.Cell + 1);
        foreach (var grain in map.Points.GroupBy(p => map.Regions[p.Region].Cid).Where(g => g.Count() >= 500))
            Assert.Equal(exact[grain.Key].TwinnedFraction, grain.Count(p => map.Regions[p.Region].IsTwin) / (double)grain.Count(), 1);

        // The files, and the twin orientation of a lamella point back from the .ctf (z: cube frame).
        var written = VirtualEbsd.Write(map, Path.Combine(_target, "z"), [VirtualEbsd.FileFormat.Ang, VirtualEbsd.FileFormat.Ctf]);
        Assert.Equal(3, written.Count);
        Assert.All(written, f => Assert.True(new FileInfo(f).Length > 0));
        var ctf = File.ReadAllLines(written[1]);
        int first = Array.FindIndex(ctf, l => l.StartsWith("Phase\tX", StringComparison.Ordinal)) + 1;
        var twinPoint = map.Points.First(p => map.Regions[p.Region].IsTwin);
        var f = ctf[first + twinPoint.Index].Split('\t').Select(t => double.Parse(t, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var g = BungeEuler.Matrix(f[5] * Math.PI / 180, f[6] * Math.PI / 180, f[7] * Math.PI / 180);
        Assert.True(BungeEuler.AngleBetween(g, map.Regions[twinPoint.Region].Orientation) < 1e-6);
    }

    private static bool Inside((double U, double V)[] polygon, double u, double v)
    {
        for (int k = 0; k < polygon.Length; k++)
        {
            var (au, av) = polygon[k];
            var (bu, bv) = polygon[(k + 1) % polygon.Length];
            if ((bu - au) * (v - av) - (bv - av) * (u - au) < -1e-12) return false;
        }
        return true;
    }
}
