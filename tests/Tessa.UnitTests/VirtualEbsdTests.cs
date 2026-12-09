using System.Globalization;
using Tessa.Crystallography;
using Tessa.Geometry;
using Tessa.Runner;

namespace Tessa.UnitTests;

// Virtual EBSD maps (VirtualEbsd): Euler conventions, file headers and the ground truth, on a
// box geometry of two grains with known lamellae.
public sealed class VirtualEbsdTests
{
    private static readonly SectionPlane Z = new(new Vec3(0, 0, 1), 0.5);
    private static readonly Vec3 AlongY = new(0, 1, 0);

    private static readonly double[] MatrixA = [0.3, 0.8, 1.9], TwinA = [2.1, 0.4, 0.2], MatrixB = [4.0, 2.2, 5.5], TwinB = [1.0, 1.5, 3.0];

    // Grain 1: x < 0.5, lamella y ∈ [0.4, 0.6]; grain 2: x > 0.5, lamella y ∈ [0.5, 0.7].
    private static (NestedGeometry Geometry, List<VirtualEbsd.Region> Regions) TwoGrains()
    {
        var geometry = BoxGeometry.Build(
            new BoxGeometry.Grain(0, 0.5, [0, 0.4, 0.6, 1], [false, true, false], AlongY),
            new BoxGeometry.Grain(0.5, 1, [0, 0.5, 0.7, 1], [false, true, false], AlongY));
        var regions = geometry.SubCells.Select(s => new VirtualEbsd.Region(s.Grain + 1, s.Grain + 1, s.Id + 1,
            s.IsLamella ? 1 : 0, s.IsLamella ? 7 : 0,
            BungeEuler.Matrix(s.Grain == 0 ? (s.IsLamella ? TwinA : MatrixA) : (s.IsLamella ? TwinB : MatrixB)))).ToList();
        return (geometry, regions);
    }

    private static string Text(Action<TextWriter> write)
    {
        using var w = new StringWriter(CultureInfo.InvariantCulture);
        write(w);
        return w.ToString();
    }

    [Fact]
    public void EulerAnglesRoundTrip()
    {
        var random = new Random(3);
        for (int i = 0; i < 1000; i++)
        {
            var g = CubicDisorientation.RandomRotation(random);
            var (a, b, c) = BungeEuler.FromMatrix(g);
            Assert.InRange(a, 0, 2 * Math.PI);
            Assert.InRange(b, 0, Math.PI);
            Assert.InRange(c, 0, 2 * Math.PI);
            Assert.True(BungeEuler.AngleBetween(g, BungeEuler.Matrix(a, b, c)) < 1e-7);
        }
        // Degenerate Φ = 0 and Φ = π: only φ1 ± φ2 is defined.
        foreach (var (p1, p, p2) in new[] { (0.4, 0.0, 1.1), (5.0, Math.PI, 0.3) })
        {
            var g = BungeEuler.Matrix(p1, p, p2);
            var e = BungeEuler.FromMatrix(g);
            Assert.True(BungeEuler.AngleBetween(g, BungeEuler.Matrix(e.Phi1, e.Phi, e.Phi2)) < 1e-7);
        }
        // The same matrix as the crystallography's own (CubicDisorientation.Matrix).
        var m = CubicDisorientation.Matrix(MatrixA);
        Assert.True(BungeEuler.AngleBetween(m, BungeEuler.Matrix(MatrixA)) < 1e-12);
    }

    // For a z section the .ctf frame is the cube's (the run's own angles); the .ang frame is
    // turned by −90° about z (φ1 − 90°). The map frame (x right, y down, z into the map) is the
    // Euler frame turned 180° about x − y (.ang, MTEX setting 2) or about x (.ctf).
    [Fact]
    public void EulerFramesFollowTheVendorConventions()
    {
        var g = BungeEuler.Matrix(MatrixA);
        var ctf = VirtualEbsd.EulerIn(g, VirtualEbsd.EulerFrame(Z, VirtualEbsd.FileFormat.Ctf));
        Assert.Equal(MatrixA, new[] { ctf.Phi1, ctf.Phi, ctf.Phi2 }, new Close(1e-12));
        var ang = VirtualEbsd.EulerIn(g, VirtualEbsd.EulerFrame(Z, VirtualEbsd.FileFormat.Ang));
        Assert.Equal(MatrixA[0] - Math.PI / 2 + 2 * Math.PI, ang.Phi1, 12);
        Assert.Equal(MatrixA[1], ang.Phi, 12);
        Assert.Equal(MatrixA[2], ang.Phi2, 12);

        var setting2 = BungeEuler.AxisAngle(Math.PI / Math.Sqrt(2), -Math.PI / Math.Sqrt(2), 0);
        var aboutX = BungeEuler.AxisAngle(Math.PI, 0, 0);
        foreach (var plane in new[] { Z, new SectionPlane(new Vec3(1, 0, 0), 0.3), new SectionPlane(new Vec3(1, 2, 2) / 3, 0.8) })
        {
            var map = VirtualEbsd.MapFrame(plane);
            var inMap = BungeEuler.Multiply(g, map);
            foreach (var (format, correction) in new[] { (VirtualEbsd.FileFormat.Ang, setting2), (VirtualEbsd.FileFormat.Ctf, aboutX) })
            {
                var frame = VirtualEbsd.EulerFrame(plane, format);
                Assert.Equal(1.0, Determinant(frame), 12);
                // MTEX's rotate(…, correction, 'keepXY'): o → correction · o, i.e. g → g correctionᵀ.
                var corrected = BungeEuler.Multiply(BungeEuler.Multiply(g, frame), Transpose(correction));
                Assert.True(BungeEuler.AngleBetween(inMap, corrected) < 1e-7, $"{format} {plane}");
            }
        }
    }

    [Fact]
    public void AngHeaderAndRowsFollowTheTslFormat()
    {
        var (geometry, regions) = TwoGrains();
        var map = VirtualEbsd.Sample(geometry, regions, Z, new VirtualEbsd.Options { Step = 0.05, Scale = 2 });
        var lines = Text(w => VirtualEbsd.WriteAng(map, w)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
        var header = lines.TakeWhile(l => l.StartsWith('#')).ToList();
        Assert.Contains("# Phase 1", header);
        Assert.Contains(header, l => l.StartsWith("# MaterialName", StringComparison.Ordinal) && l.EndsWith("NiTi", StringComparison.Ordinal));
        Assert.Contains("# Symmetry              43", header);
        Assert.Contains("# LatticeConstants      3.015 3.015 3.015  90.000  90.000  90.000", header);
        Assert.Contains("# GRID: SqrGrid", header);
        Assert.Contains("# XSTEP: 0.1", header);
        Assert.Contains("# NCOLS_ODD: 20", header);
        Assert.Contains("# NCOLS_EVEN: 20", header);
        Assert.Contains("# NROWS: 20", header);
        var rows = lines.Skip(header.Count).Select(l => l.Split(' ', StringSplitOptions.RemoveEmptyEntries)).ToList();
        Assert.Equal(400, rows.Count);
        Assert.All(rows, r => Assert.Equal(10, r.Length));

        var frame = VirtualEbsd.EulerFrame(Z, VirtualEbsd.FileFormat.Ang);
        for (int k = 0; k < rows.Count; k++)
        {
            var r = rows[k].Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray();
            var p = map.Points[k];
            Assert.Equal((p.Column * 0.1, p.Row * 0.1), (r[3], r[4]), new PairClose(1e-9));
            var g = BungeEuler.Multiply(BungeEuler.Matrix(r[0], r[1], r[2]), Transpose(frame));
            Assert.True(BungeEuler.AngleBetween(g, regions[p.Region].Orientation) < 1e-5); // 6 decimals in radians
            Assert.Equal((1.0, 1.0), (r[6], r[7]));
        }
    }

    [Fact]
    public void CtfHeaderAndRowsFollowTheOxfordFormat()
    {
        var (geometry, regions) = TwoGrains();
        var map = VirtualEbsd.Sample(geometry, regions, Z, new VirtualEbsd.Options { Step = 0.05, NonIndexedFraction = 0.2, Seed = 4 });
        var lines = Text(w => VirtualEbsd.WriteCtf(map, w)).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).ToList();
        Assert.Equal("Channel Text File", lines[0]);
        Assert.Contains("XCells\t20", lines);
        Assert.Contains("YCells\t20", lines);
        Assert.Contains("XStep\t0.05", lines);
        int phases = lines.IndexOf("Phases\t1");
        Assert.True(phases > 0);
        Assert.Equal("3.015;3.015;3.015\t90;90;90\tNiTi\t11\t221", lines[phases + 1]);
        Assert.Equal("Phase\tX\tY\tBands\tError\tEuler1\tEuler2\tEuler3\tMAD\tBC\tBS", lines[phases + 2]);
        var rows = lines.Skip(phases + 3).Select(l => l.Split('\t').Select(t => double.Parse(t, CultureInfo.InvariantCulture)).ToArray()).ToList();
        Assert.Equal(400, rows.Count);
        var frame = VirtualEbsd.EulerFrame(Z, VirtualEbsd.FileFormat.Ctf);
        int notIndexed = 0;
        for (int k = 0; k < rows.Count; k++)
        {
            var r = rows[k];
            var p = map.Points[k];
            Assert.Equal(11, r.Length);
            Assert.Equal(p.Indexed ? 1 : 0, r[0]);
            if (!p.Indexed)
            {
                notIndexed++;
                continue;
            }
            Assert.All(r[5..8], e => Assert.InRange(e, 0, 360));
            var g = BungeEuler.Multiply(BungeEuler.Matrix(r[5] * Math.PI / 180, r[6] * Math.PI / 180, r[7] * Math.PI / 180), Transpose(frame));
            Assert.True(BungeEuler.AngleBetween(g, regions[p.Region].Orientation) < 1e-6);
        }
        Assert.InRange(notIndexed, 50, 110); // 20 % of 400

        Assert.Throws<ArgumentException>(() => VirtualEbsd.WriteCtf(
            VirtualEbsd.Sample(geometry, regions, Z, new VirtualEbsd.Options { Step = 0.05, Grid = VirtualEbsd.GridKind.Hexagonal }), TextWriter.Null));
    }

    // Every grid point lies in the section polygon of the sub-cell its ground truth names, and
    // the twin share of the points is the lamellae's share of the section.
    [Theory]
    [InlineData(VirtualEbsd.GridKind.Square)]
    [InlineData(VirtualEbsd.GridKind.Hexagonal)]
    public void GroundTruthMatchesTheSection(VirtualEbsd.GridKind grid)
    {
        var (geometry, regions) = TwoGrains();
        var map = VirtualEbsd.Sample(geometry, regions, Z, new VirtualEbsd.Options { Step = 0.01, Grid = grid });
        Assert.All(map.Points, p =>
        {
            Assert.True(p.Region >= 0);
            Assert.True(p.Indexed);
            Assert.Equal(0.5, p.Position.Z, 12);
            var s = geometry.SubCells[p.Region];
            var (x0, x1) = s.Grain == 0 ? (0.0, 0.5) : (0.5, 1.0);
            Assert.InRange(p.Position.X, x0, x1);
            Assert.InRange(p.Position.Y, s.Lower, s.Upper);
        });
        // Lamellae: 0.5 × 0.2 in each grain, 20 % of the section.
        Assert.Equal(0.2, map.Points.Count(p => regions[p.Region].IsTwin) / (double)map.Points.Count, 2);
        if (grid == VirtualEbsd.GridKind.Hexagonal)
        {
            Assert.Equal(map.Columns - 1, map.EvenColumns);
            Assert.Equal(0.01 * Math.Sqrt(3) / 2, map.RowStep, 15);
            Assert.Equal(0.005, map.Points.First(p => p.Row == 1).X, 15);
        }

        var truth = Text(w => VirtualEbsd.WriteTruth(map, w)).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        var columns = truth[0].Split(',');
        Assert.Equal(map.Points.Count + 1, truth.Length);
        int phase = Array.IndexOf(columns, "phase"), lamella = Array.IndexOf(columns, "lamella"), variant = Array.IndexOf(columns, "variant");
        foreach (var (line, p) in truth.Skip(1).Zip(map.Points))
        {
            var f = line.Split(',');
            bool twin = regions[p.Region].IsTwin;
            Assert.Equal(twin ? "twin" : "matrix", f[phase]);
            Assert.Equal(twin ? "1" : "0", f[lamella]);
            Assert.Equal(twin ? "7" : "0", f[variant]);
        }
    }

    [Fact]
    public void NoiseTurnsTheOrientationsByAboutItsSize()
    {
        var (geometry, regions) = TwoGrains();
        var map = VirtualEbsd.Sample(geometry, regions, Z, new VirtualEbsd.Options { Step = 0.01, NoiseDegrees = 2, Seed = 9 });
        var angles = map.Points.Select(p => BungeEuler.AngleBetween(p.Measured!, regions[p.Region].Orientation) * 180 / Math.PI).ToList();
        // |ω| of a 3D normal vector with SD σ: mean σ √(8/π) ≈ 3.19° for σ = 2°.
        Assert.Equal(2 * Math.Sqrt(8 / Math.PI), angles.Average(), 1);
        // The same seed, the same map.
        var again = VirtualEbsd.Sample(geometry, regions, Z, new VirtualEbsd.Options { Step = 0.01, NoiseDegrees = 2, Seed = 9 });
        Assert.True(BungeEuler.AngleBetween(map.Points[17].Measured!, again.Points[17].Measured!) == 0);
    }

    // An oblique plane: points outside the cube's section are written as not indexed.
    [Fact]
    public void PointsOutsideTheCubeAreNotIndexed()
    {
        var (geometry, regions) = TwoGrains();
        var plane = new SectionPlane(new Vec3(1, 1, 1).Normalized(), Math.Sqrt(3) / 2);
        var map = VirtualEbsd.Sample(geometry, regions, plane, new VirtualEbsd.Options { Step = 0.02 });
        var outside = map.Points.Where(p => p.Region < 0).ToList();
        Assert.NotEmpty(outside);
        Assert.All(outside, p => Assert.False(p.Indexed));
        // The indexed points cover the cube's section (a regular hexagon here).
        double area = PlaneSection.Area(PlaneSection.Cube(plane));
        Assert.Equal(area, map.Points.Count(p => p.Region >= 0) * 0.02 * 0.02, 1);
        Assert.Contains("x = 0.5", VirtualEbsd.PlaneLabel(new SectionPlane(new Vec3(1, 0, 0), 0.5)), StringComparison.Ordinal);
    }

    private static double[,] Transpose(double[,] m)
    {
        var t = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                t[i, j] = m[j, i];
        return t;
    }

    private static double Determinant(double[,] m) =>
        m[0, 0] * (m[1, 1] * m[2, 2] - m[1, 2] * m[2, 1]) - m[0, 1] * (m[1, 0] * m[2, 2] - m[1, 2] * m[2, 0])
        + m[0, 2] * (m[1, 0] * m[2, 1] - m[1, 1] * m[2, 0]);

    private sealed class Close(double tolerance) : IEqualityComparer<double>
    {
        public bool Equals(double a, double b) => Math.Abs(a - b) <= tolerance;
        public int GetHashCode(double v) => 0;
    }

    private sealed class PairClose(double tolerance) : IEqualityComparer<(double, double)>
    {
        public bool Equals((double, double) a, (double, double) b) => Math.Abs(a.Item1 - b.Item1) <= tolerance && Math.Abs(a.Item2 - b.Item2) <= tolerance;
        public int GetHashCode((double, double) v) => 0;
    }
}
