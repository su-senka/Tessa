using System.Globalization;
using Tessa.Crystallography;
using Tessa.Geometry;
using Tessa.Infra;
using Tessa.RegressionTests.Support;
using Tessa.Runner;
using Tessa.Voronoi;

namespace Tessa.RegressionTests;

// The exact nested tessellation (Tessa.Geometry) of the fixtures after the deterministic
// solver with seed 42.
public sealed class NestedGeometryTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-geometry-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private GeometryStage.Result Build(string fixture)
    {
        var config = (fixture == "tiny" ? FixtureCase.Tiny : FixtureCase.Medium).WithInputs(FixtureCase.BaseConfig());
        var inputs = Pipeline.ReadInputs(config);
        var twinning = Pipeline.AnalyzeTwinning(config, inputs);
        var cells = Pipeline.BuildCells(config, inputs, twinning, Pipeline.ComputeGeometry(config, inputs, twinning));
        FixtureCase.Solve(config, cells, seed: 42);
        var layout = Pipeline.ExportTwoScale(config, inputs, twinning, cells, Path.Combine(_dir, "neper"), LegacyText.Format);
        return GeometryStage.Build(inputs, twinning, layout);
    }

    // Closed sub-cells whose volumes, computed from their faces, are voro++'s exact volumes of
    // the same layers, and that fill the cube.
    [Theory]
    [InlineData("tiny")]
    [InlineData("medium")]
    public void GeometryIsWatertightAndExact(string fixture)
    {
        var result = Build(fixture);
        var geometry = result.Geometry;
        var r = geometry.Report;

        Assert.True(r.IsWatertight, $"open sub-cells {r.OpenSubCells}, unpaired faces {r.UnpairedGrainFaces}");
        Assert.Equal(0, r.EmptySubCells);
        Assert.True(r.MaxSubCellVolumeError < 1e-14, $"sub-cell volume error {r.MaxSubCellVolumeError}");
        Assert.True(r.MaxGrainVolumeError < 1e-14, $"grain volume error {r.MaxGrainVolumeError}");
        Assert.True(r.MaxWeldDistance < 1e-13, $"weld distance {r.MaxWeldDistance}");
        Assert.True(r.SmallestDihedralDegrees > 0);
        Assert.Equal(1.0, Enumerable.Range(0, geometry.SubCells.Count).Sum(geometry.Volume), 13);

        var summary = GeometryStage.Summary(result);
        Assert.True(summary["max_twin_fraction_error"]!.GetValue<double>() < 1e-13);
    }

    // Sub-cells are numbered like Neper's 2scale.tess: grain by grain in export order, then
    // the export's segments in order, so sub-cell k gets the k-th line of the cell<i> files.
    [Theory]
    [InlineData("tiny")]
    [InlineData("medium")]
    public void SubCellsFollowTheNeperExportOrder(string fixture)
    {
        var result = Build(fixture);
        var expected = result.Layout.Segments
            .SelectMany((segments, grain) => segments.Select((s, layer) => (grain, layer, s.IsLamella)))
            .ToList();
        Assert.Equal(expected, result.Geometry.SubCells.Select(s => (s.Grain, s.Layer, s.IsLamella)).ToList());

        // The exported widths are the layers' extents along the normal.
        var widths = result.Layout.Segments.SelectMany(s => s.Select(x => x.Length)).ToList();
        Assert.Equal(widths, result.Geometry.SubCells.Select(s => s.Upper - s.Lower).ToList());
    }

    // Every face lies on the boundary of the sub-cells it names: a grain-boundary face
    // separates layers of two grains, a layer face two consecutive layers of one grain, and a
    // wall face lies in its cube wall.
    [Fact]
    public void FacesSeparateTheRightSubCells()
    {
        var geometry = Build("medium").Geometry;
        foreach (var face in geometry.Faces)
        {
            var front = geometry.SubCells[face.Front];
            switch (face.Kind)
            {
                case FaceKind.Layer:
                    var back = geometry.SubCells[face.Back];
                    Assert.Equal(front.Grain, back.Grain);
                    Assert.Equal(front.Layer + 1, back.Layer);
                    break;
                case FaceKind.GrainBoundary:
                    Assert.NotEqual(front.Grain, geometry.SubCells[face.Back].Grain);
                    break;
                case FaceKind.Wall:
                    Assert.Equal(-1, face.Back);
                    int axis = (-face.Wall - 1) / 2;
                    double value = (-face.Wall - 1) % 2;
                    foreach (var v in face.Vertices)
                    {
                        var p = geometry.Vertices[v];
                        Assert.Equal(value, axis == 0 ? p.X : axis == 1 ? p.Y : p.Z, 12);
                    }
                    break;
            }
        }
    }

    // Lamellae across grain boundaries: every grain-boundary face counted once, in its pair,
    // with consistent areas; trace angles only where both grains have lamellae.
    // Random sections: the grain sections tile the cube's section, and a lamella's band is never
    // wider than its true thickness over the sine of its inclination.
    [Fact]
    public void SectionsTileThePlaneAndBoundTheBands()
    {
        var geometry = Build("medium").Geometry;
        var planes = SectionStatistics.RandomPlanes(6, seed: 3);
        var result = SectionStatistics.Compute(geometry, planes);
        for (int p = 0; p < planes.Count; p++)
        {
            double cube = PlaneSection.Area(PlaneSection.Cube(planes[p]));
            Assert.Equal(cube, result.Grains.Where(g => g.Plane == p).Sum(g => g.Area), cube * 1e-9);
        }
        Assert.Contains(result.Lamellae, l => l.Area > 0);
        foreach (var l in result.Lamellae.Where(l => l.Inclination > 5))
            Assert.True(l.ApparentThickness <= l.TrueThickness / Math.Sin(l.Inclination * Math.PI / 180) * (1 + 1e-9) + 1e-12);
        foreach (var g in result.Grains)
        {
            Assert.InRange(g.TwinnedFraction, 0, 1 + 1e-12);
            Assert.Equal(2 * Math.Sqrt(g.Area / Math.PI), g.EquivalentDiameter, 1e-12);
            // Slabs cross every convex grain section from boundary to boundary.
            Assert.Equal(0, g.EndsInside);
            Assert.Equal(0, g.EndsAtTwin);
            Assert.True(g.Families <= 1);
        }
        var summary = SectionStatistics.Summarize(result);
        Assert.Equal(0, summary.TracesEndingInside);
        Assert.Equal(0, summary.TwoFamilyShare);
        Assert.True(summary.TwinnedSections > 0);
    }

    [Fact]
    public void SectionSlopeAndHullHelpers()
    {
        Assert.Equal(2, SectionStatistics.Slope([(0, 1), (1, 3), (2, 5)]), 12);
        Assert.True(double.IsNaN(SectionStatistics.Slope([(0, 1), (1, 3)])));
        var hull = SectionStatistics.ConvexHull([(0, 0), (1, 0), (1, 1), (0, 1), (0.5, 0.5)]);
        Assert.Equal(4, hull.Count);
    }

    // Section adjacency: every section polygon's perimeter is its part on the cube's faces plus
    // the boundaries it shares with its neighbours; kinds follow the sub-cells' grains and phases.
    [Fact]
    public void SectionBoundariesMakeUpThePolygonPerimeters()
    {
        var built = Build("medium");
        var geometry = built.Geometry;
        var planes = SectionStatistics.RandomPlanes(4, seed: 5);
        var result = SectionStatistics.Compute(geometry, planes, SectionStatistics.SubCellOrientations(built),
            new SectionStatistics.AdjacencyOptions());
        var tessellation = new Tessellation(geometry.Vertices, geometry.Faces.Select(f => f.Vertices).ToList(),
            geometry.SubCellFaces.Select(l => l.Select(x => (x.Face, x.Front)).ToArray()).ToList(), null, null, null);
        static bool OnWall(Vec3 a, Vec3 b)
        {
            foreach (var (x, y) in new[] { (a.X, b.X), (a.Y, b.Y), (a.Z, b.Z) })
                if ((Math.Abs(x) < 1e-9 && Math.Abs(y) < 1e-9) || (Math.Abs(x - 1) < 1e-9 && Math.Abs(y - 1) < 1e-9)) return true;
            return false;
        }
        for (int p = 0; p < planes.Count; p++)
        {
            var shared = new Dictionary<int, double>();
            foreach (var b in result.Boundaries.Where(b => b.Plane == p))
            {
                shared[b.SubCellA] = shared.GetValueOrDefault(b.SubCellA) + b.Length;
                shared[b.SubCellB] = shared.GetValueOrDefault(b.SubCellB) + b.Length;
                var (a, c) = (geometry.SubCells[b.SubCellA], geometry.SubCells[b.SubCellB]);
                Assert.Equal(a.Grain != c.Grain, b.AcrossGrains);
                Assert.Equal(a.IsLamella && c.IsLamella && a.Grain != c.Grain, b.Kind == "lamella-lamella");
                Assert.InRange(b.Disorientation, 0, CubicDisorientation.MaxDegrees + 1e-6);
            }
            foreach (var polygon in PlaneSection.Cut(tessellation, planes[p]))
            {
                double perimeter = 0, wall = 0;
                for (int i = 0; i < polygon.Points.Length; i++)
                {
                    var (a, b) = (polygon.Points[i], polygon.Points[(i + 1) % polygon.Points.Length]);
                    perimeter += (b - a).Length;
                    if (OnWall(a, b)) wall += (b - a).Length;
                }
                Assert.Equal(perimeter - wall, shared.GetValueOrDefault(polygon.Cell), 9);
            }
        }
        // Twin boundaries inside a grain are the {114} twin's disorientation, the same everywhere.
        var twin = result.Boundaries.Where(b => b.Kind == "twin").Select(b => b.Disorientation).ToList();
        Assert.NotEmpty(twin);
        Assert.All(twin, d => Assert.Equal(twin[0], d, 6));
        Assert.Equal(result.Traces.Sum(t => t.LamellaSections), result.Chains.Where(c => c.Aligned).Sum(c => c.Length));
    }

    [Fact]
    public void BoundaryContactsAccountForEveryBoundaryFace()
    {
        var geometry = Build("medium").Geometry;
        var contacts = BoundaryLamellae.Compute(geometry);
        double boundaryArea = Enumerable.Range(0, geometry.Faces.Count)
            .Where(f => geometry.Faces[f].Kind == FaceKind.GrainBoundary)
            .Sum(f => Vec3.Newell(geometry.Polygon(f)).Length / 2);
        Assert.Equal(boundaryArea, contacts.Sum(c => c.Area), 12);
        Assert.Equal(contacts.Count, contacts.Select(c => (c.CellA, c.CellB)).Distinct().Count());
        Assert.Contains(contacts, c => c.Both > 0);
        foreach (var c in contacts)
        {
            Assert.NotEqual(c.CellA, c.CellB);
            Assert.InRange(c.Both, 0, Math.Min(c.LamellaA, c.LamellaB) + 1e-15);
            Assert.InRange(Math.Max(c.LamellaA, c.LamellaB), 0, c.Area + 1e-15);
            if (c.LamellaA > 0) Assert.True(c.TwinnedA);
            if (c.TwinnedA && c.TwinnedB) Assert.InRange(c.TraceAngle, 0, 90);
            else Assert.True(double.IsNaN(c.TraceAngle));
        }
        Assert.InRange(BoundaryLamellae.PooledOverlap(contacts), 0.2, 5);
    }

    // The in-plane eigenstrain jump on every boundary piece is χ_A ε_A − χ_B ε_B. With ε = I in
    // every grain, |P I P|² = 2 on any plane, so the mismatch counts the area that is lamella on
    // exactly one side; with the real eigenstrains it is non-negative and splits into a uniform
    // and a fluctuating part.
    [Fact]
    public void BoundaryMismatchFollowsTheLamellaTraces()
    {
        var config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig());
        var inputs = Pipeline.ReadInputs(config);
        var twinning = Pipeline.AnalyzeTwinning(config, inputs);
        var geometry = Build("medium").Geometry;
        var contacts = BoundaryLamellae.Compute(geometry);

        var identity = BoundaryMismatch.Compute(geometry, _ => new BoundaryMismatch.Sym3(1, 1, 1, 0, 0, 0));
        Assert.Equal(contacts.Count, identity.Count);
        foreach (var (c, m) in contacts.Zip(identity))
        {
            Assert.Equal((c.CellA, c.CellB), (m.CellA, m.CellB));
            Assert.Equal(c.Area, m.Area, 12);
            Assert.Equal(2 * (c.LamellaA + c.LamellaB - 2 * c.Both), m.MeanSquare * m.Area, 12);
            Assert.Equal(2 * Math.Pow((c.LamellaA - c.LamellaB) / c.Area, 2), m.Uniform, 12);
        }

        var real = Pipeline.Mismatches(geometry, twinning);
        foreach (var (c, m) in contacts.Zip(real))
        {
            Assert.True(m.Uniform <= m.MeanSquare + 1e-15);
            if (c.LamellaA == 0 && c.LamellaB == 0) Assert.Equal(0, m.MeanSquare);
        }
        var (ms, uniform, fluctuation) = BoundaryMismatch.Pooled(real);
        Assert.True(ms > 0 && fluctuation > 0);
        Assert.Equal(ms, uniform + fluctuation, 12);
    }

    // nested.tess is consistent: every face belongs to one or two polyhedra (opposite signs),
    // its edges chain its vertices, and the scale section gives each cell's grain and layer.
    [Fact]
    public void TessFileIsConsistent()
    {
        var result = Build("tiny");
        var path = Path.Combine(_dir, "nested.tess");
        var orientations = result.Geometry.SubCells.Select(_ => (IReadOnlyList<double>)[0.1, 0.2, 0.3]).ToList();
        TessWriter.Write(result.Geometry, orientations, path);
        var lines = File.ReadAllLines(path);

        int Section(string name) => Array.IndexOf(lines, name);
        int[] Ints(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse).ToArray();

        int e0 = Section(" **edge");
        int edgeCount = int.Parse(lines[e0 + 1], CultureInfo.InvariantCulture);
        var edges = Enumerable.Range(0, edgeCount).Select(i => Ints(lines[e0 + 2 + i])).ToArray();

        int f0 = Section(" **face");
        int faceCount = int.Parse(lines[f0 + 1], CultureInfo.InvariantCulture);
        Assert.Equal(result.Geometry.Faces.Count, faceCount);
        for (int f = 0; f < faceCount; f++)
        {
            var vertices = Ints(lines[f0 + 2 + 4 * f])[2..];
            var signedEdges = Ints(lines[f0 + 3 + 4 * f])[1..];
            for (int i = 0; i < vertices.Length; i++)
            {
                var e = edges[Math.Abs(signedEdges[i]) - 1];
                var (from, to) = signedEdges[i] > 0 ? (e[1], e[2]) : (e[2], e[1]);
                Assert.Equal(vertices[i], from);
                Assert.Equal(vertices[(i + 1) % vertices.Length], to);
            }
        }

        int p0 = Section(" **polyhedron");
        var uses = new Dictionary<int, List<int>>();
        for (int c = 0; c < result.Geometry.SubCells.Count; c++)
            foreach (int f in Ints(lines[p0 + 2 + c])[2..])
            {
                if (!uses.TryGetValue(Math.Abs(f), out var list)) uses[Math.Abs(f)] = list = [];
                list.Add(Math.Sign(f));
            }
        Assert.Equal(faceCount, uses.Count);
        Assert.All(uses.Values, signs => Assert.True(signs is [1] or [1, -1] or [-1, 1]));

        int s0 = Section("  *cellid");
        foreach (var s in result.Geometry.SubCells)
            Assert.Equal([s.Id + 1, s.Grain + 1, s.Layer + 1], Ints(lines[s0 + 1 + s.Id]));
    }

    // `tessa geometry <run>` rebuilds the files a run wrote, byte for byte.
    [Fact]
    public void RebuildingARunReproducesItsGeometry()
    {
        var config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig());
        var result = Pipeline.Run(new PipelineRequest
        {
            Config = config,
            Workspace = Filesystem.CreateRunWorkspace(_dir, runsInSubdir: false, runIdOverride: "rebuild"),
            Seed = 42,
            Neper = new StubNeperRunner(),
        });
        var dir = Path.Combine(result.Workspace.ArtifactsDir, GeometryStage.DirectoryName);
        var files = new[] { GeometryStage.TessFile, GeometryStage.VtuFile, GeometryStage.SubCellsFile, GeometryStage.CheckFile };
        var written = files.ToDictionary(f => f, f => File.ReadAllBytes(Path.Combine(dir, f)));
        Directory.Delete(dir, recursive: true);

        var summary = Pipeline.RebuildGeometry(result.Workspace.WorkspaceDir);

        Assert.True(summary["watertight"]!.GetValue<bool>());
        foreach (var f in files)
            Assert.Equal(written[f], File.ReadAllBytes(Path.Combine(dir, f)));
    }

    // nested.tess reads back with the same cells, faces, orientations and scale ids.
    [Fact]
    public void TessReadsBack()
    {
        var result = Build("medium");
        var path = Path.Combine(_dir, "nested.tess");
        var orientations = result.Geometry.SubCells.Select(s => (IReadOnlyList<double>)[0.1 * s.Id, 0.2, 0.3]).ToList();
        TessWriter.Write(result.Geometry, orientations, path);

        var tess = TessReader.Read(path);

        Assert.Equal(result.Geometry.Vertices, tess.Vertices);
        Assert.Equal(result.Geometry.Faces.Select(f => f.Vertices), tess.Faces);
        Assert.Equal(result.Geometry.SubCellFaces.Select(c => c.ToArray()), tess.Polyhedra);
        Assert.Equal("euler-bunge:passive", tess.OrientationDescriptor);
        Assert.Equal(0.1 * 7 * 180 / Math.PI, tess.Orientations![7][0], 12);
        Assert.Equal(result.Geometry.SubCells.Select(s => new[] { s.Grain + 1, s.Layer + 1 }), tess.ScaleIds);
    }

    // A section of the nested tessellation tiles the cube's section exactly, for axis planes
    // and oblique ones.
    [Theory]
    [InlineData(1, 0, 0, 0.3)]
    [InlineData(0, 1, 0, 0.71)]
    [InlineData(0, 0, -1, -0.5)]
    [InlineData(1, 2, 3, 2.9)]
    [InlineData(-1, 1, 0.2, 0.1)]
    public void SectionsTileTheCubeSection(double nx, double ny, double nz, double offset)
    {
        var result = Build("medium");
        var path = Path.Combine(_dir, "nested.tess");
        TessWriter.Write(result.Geometry, result.Geometry.SubCells.Select(_ => (IReadOnlyList<double>)[0.0, 0, 0]).ToList(), path);
        var tess = TessReader.Read(path);
        var n = new Vec3(nx, ny, nz).Normalized();
        var plane = new SectionPlane(n, offset / new Vec3(nx, ny, nz).Length);

        var polygons = PlaneSection.Cut(tess, plane);
        var cube = PlaneSection.Cube(plane);

        Assert.True(polygons.Count > 10);
        Assert.Equal(PlaneSection.Area(cube), polygons.Sum(p => PlaneSection.Area(p.Points)), 12);
        foreach (var p in polygons)
        {
            // In the plane, and counter-clockwise seen from the normal's tip.
            Assert.All(p.Points, q => Assert.Equal(plane.Offset, Vec3.Dot(n, q), 12));
            Assert.True(Vec3.Dot(Vec3.Newell(p.Points), n) > 0);
        }
    }

    // Clipping every sub-cell at a plane (with caps) leaves closed cells that fill exactly the
    // cube's part below the plane; without a plane every cell is closed and they fill the cube.
    [Theory]
    [InlineData(0, 0, 1, 0.3, 0.3)]
    [InlineData(1, 0, 0, 0.77, 0.77)]
    [InlineData(1, 1, 1, 0.5, 1.0 / 48)] // the corner tetrahedron x + y + z ≤ 0.5: 0.5³ / 6
    public void ClippedCellsFillTheCubeBelowThePlane(double nx, double ny, double nz, double offset, double expected)
    {
        var result = Build("medium");
        var path = Path.Combine(_dir, "nested.tess");
        TessWriter.Write(result.Geometry, result.Geometry.SubCells.Select(_ => (IReadOnlyList<double>)[0.0, 0, 0]).ToList(), path);
        var tess = TessReader.Read(path);
        var length = new Vec3(nx, ny, nz).Length;
        var plane = new SectionPlane(new Vec3(nx, ny, nz) / length, offset / length);

        double total = 0, whole = 0;
        for (int c = 0; c < tess.CellCount; c++)
        {
            var clipped = PlaneSection.ClipCell(tess, c, plane);
            double v = PlaneSection.Volume(clipped.Select(p => p.Polygon));
            Assert.True(v >= -1e-15, $"cell {c}: negative volume {v}");
            total += v;
            whole += PlaneSection.Volume(PlaneSection.ClipCell(tess, c, null).Select(p => p.Polygon));
        }
        Assert.Equal(expected, total, 12);
        Assert.Equal(1, whole, 12);
    }
}
