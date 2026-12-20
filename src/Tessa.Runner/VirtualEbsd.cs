using System.Globalization;
using System.Text;
using Tessa.Crystallography;
using Tessa.Geometry;

namespace Tessa.Runner;

// A virtual EBSD map: an exact planar section of a run's nested geometry sampled on a regular
// grid and written as an EDAX/TSL .ang or Oxford .ctf file, with the ground truth of every
// point (grain, lamella, phase, variant, exact orientation) in a CSV. See docs/07-ebsd.md.
//
// Frames. The section plane has the basis (U, V, N) of SectionPlane. The map is laid out as the
// desktop's Section page shows the section (U to the right, V up), in the files' convention of
// x to the right and y down: the map frame is x = U, y = −V, z = x × y = −N (into the map).
// Each format refers its Euler angles to its vendor's Euler frame, which differs from the map
// frame by the rotation MTEX corrects on import:
//   .ang  (EDAX "setting 2")  A1 = V (up), A2 = −U (left), A3 = N; the map frame is the Euler
//         frame rotated 180° about x − y;
//   .ctf  (Oxford CS0)        X0 = U (right), Y0 = V (up), Z0 = N; the map frame is the Euler
//         frame rotated 180° about x.
// For a z section (U, V, N) = (x, y, z), so the .ctf angles are the run's own (subcells.csv)
// and the .ang φ1 is 90° less.
public static class VirtualEbsd
{
    public enum GridKind { Square, Hexagonal }

    public enum FileFormat { Ang, Ctf }

    // NiTi B2 austenite (the parent phase Tessa twins).
    public const string PhaseName = "NiTi";
    public const double LatticeParameter = 3.015;
    public const int SpaceGroup = 221; // Pm-3m
    public const int TslSymmetry = 43; // cubic m-3m in .ang
    public const int OxfordLaueGroup = 11; // m-3m in .ctf

    // Step: grid spacing in units of the cube's edge. Scale: micrometres per cube edge in the
    // files (positions and steps). NoiseDegrees: each point's orientation turned by a random
    // rotation whose rotation vector has independent normal components with this standard
    // deviation. NonIndexedFraction: share of points (at random) written as not indexed.
    public sealed record Options
    {
        public double Step { get; init; } = 0.005;
        public GridKind Grid { get; init; } = GridKind.Square;
        public double NoiseDegrees { get; init; }
        public double NonIndexedFraction { get; init; }
        public int Seed { get; init; } = 1;
        public double Scale { get; init; } = 1;
        public string Name { get; init; } = "tessa";
    }

    // The ground truth of a sub-cell: its grain (1-based, layout order as subcells.csv), cell id,
    // sub-cell (1-based), lamella number in its grain (1-based along the twin normal; 0 for
    // matrix), twin variant (1-based index of the {114} system; 0 for matrix or unknown) and
    // orientation (passive Bunge matrix, sample → crystal, cube frame).
    public sealed record Region(int Grain, int Cid, int SubCell, int Lamella, int Variant, double[,] Orientation)
    {
        public bool IsTwin => Lamella > 0;
    }

    // One grid point: row and column, file position (x, y), plane coordinates (u, v) and 3D
    // position of the point sampled, its region (-1: outside the cube's section), whether it is
    // indexed, and the orientation written (with noise; cube frame).
    public sealed record Point(int Index, int Row, int Column, double X, double Y, double U, double V, Vec3 Position,
        int Region, bool Indexed, double[,]? Measured);

    public sealed record Map(SectionPlane Plane, Options Options, IReadOnlyList<Region> Regions, IReadOnlyList<Point> Points,
        int Columns, int Rows, double RowStep)
    {
        public int EvenColumns => Options.Grid == GridKind.Hexagonal ? Columns - 1 : Columns;
    }

    // The map of a finished run (its exact geometry rebuilt as Pipeline.RebuildGeometry does).
    public static Map FromRun(string runDirectory, SectionPlane plane, Options options)
    {
        var (built, twinning) = Pipeline.LoadGeometryAndTwinning(runDirectory);
        var cells = built.Layout.Cells;
        var regions = new List<Region>(built.Geometry.SubCells.Count);
        int lamella = 0, grain = -1;
        foreach (var s in built.Geometry.SubCells)
        {
            if (s.Grain != grain) (grain, lamella) = (s.Grain, 0);
            if (s.IsLamella) lamella++;
            var cell = cells[s.Grain];
            // The variant is known for the first family only (0 for a second family's twins).
            int variant = s.Family == 1 && twinning.Variants.Count > cell.Cid - 1 ? twinning.Variants[cell.Cid - 1] + 1 : 0;
            regions.Add(new Region(s.Grain + 1, cell.Cid, s.Id + 1, s.IsLamella ? lamella : 0, variant,
                BungeEuler.Matrix(GeometryStage.OrientationOf(s, cell))));
        }
        var name = Path.GetFileName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(runDirectory)));
        return Sample(built.Geometry, regions, plane, options with { Name = name });
    }

    // Samples the section of a nested geometry; regions[k] describes sub-cell k.
    public static Map Sample(NestedGeometry geometry, IReadOnlyList<Region> regions, SectionPlane plane, Options options)
    {
        if (!(options.Step > 0)) throw new ArgumentException("The step must be positive.");
        if (!(options.Scale > 0)) throw new ArgumentException("The scale must be positive.");
        if (options.NonIndexedFraction is < 0 or > 1) throw new ArgumentException("The non-indexed fraction must be in [0, 1].");
        if (!(options.NoiseDegrees >= 0)) throw new ArgumentException("The orientation noise can't be negative.");

        var cube = PlaneSection.Cube(plane);
        if (cube.Length < 3) throw new ArgumentException("The plane doesn't cut the cube.");
        var (U, V) = plane.Basis;
        double u0 = cube.Min(p => Vec3.Dot(p, U)), u1 = cube.Max(p => Vec3.Dot(p, U));
        double v0 = cube.Min(p => Vec3.Dot(p, V)), v1 = cube.Max(p => Vec3.Dot(p, V));
        double step = options.Step;
        bool hex = options.Grid == GridKind.Hexagonal;
        double rowStep = hex ? step * Math.Sqrt(3) / 2 : step;
        int columns = (int)Math.Floor((u1 - u0) / step + 1e-9);
        int rows = (int)Math.Floor((v1 - v0) / rowStep + 1e-9);
        if (columns < (hex ? 2 : 1) || rows < 1) throw new ArgumentException("The step is larger than the section.");
        if ((long)columns * rows > 50_000_000) throw new ArgumentException("The map would have more than 50 million points; use a larger step.");

        // Grid points: row j at v = v1 − (j + ½) rowStep; column i at u = u0 + (i + ½) step, half a
        // step further right on the even (second, fourth, …) rows of a hexagonal grid.
        var rowStart = new int[rows + 1];
        for (int j = 0; j < rows; j++) rowStart[j + 1] = rowStart[j] + (hex && j % 2 == 1 ? columns - 1 : columns);
        int count = rowStart[rows];
        double RowShift(int j) => hex && j % 2 == 1 ? step / 2 : 0;
        var region = new int[count];
        Array.Fill(region, -1);

        var tessellation = new Tessellation(geometry.Vertices, geometry.Faces.Select(f => f.Vertices).ToList(),
            geometry.SubCellFaces.Select(l => l.Select(x => (x.Face, x.Front)).ToArray()).ToList(), null, null, null);
        foreach (var polygon in PlaneSection.Cut(tessellation, plane))
        {
            var pts = polygon.Points.Select(p => (U: Vec3.Dot(p, U), V: Vec3.Dot(p, V))).ToArray();
            double pu0 = pts.Min(p => p.U), pu1 = pts.Max(p => p.U), pv0 = pts.Min(p => p.V), pv1 = pts.Max(p => p.V);
            double eps = 1e-12 * Math.Max(1, pu1 - pu0 + pv1 - pv0);
            int j0 = Math.Max(0, (int)Math.Floor((v1 - pv1) / rowStep - 0.5) - 1);
            int j1 = Math.Min(rows - 1, (int)Math.Ceiling((v1 - pv0) / rowStep - 0.5) + 1);
            for (int j = j0; j <= j1; j++)
            {
                double v = v1 - (j + 0.5) * rowStep;
                if (v < pv0 - eps || v > pv1 + eps) continue;
                int n = rowStart[j + 1] - rowStart[j];
                double shift = u0 + 0.5 * step + RowShift(j);
                int i0 = Math.Max(0, (int)Math.Floor((pu0 - shift) / step) - 1);
                int i1 = Math.Min(n - 1, (int)Math.Ceiling((pu1 - shift) / step) + 1);
                for (int i = i0; i <= i1; i++)
                {
                    int k = rowStart[j] + i;
                    if (region[k] >= 0) continue;
                    if (Inside(pts, shift + i * step, v, eps)) region[k] = polygon.Cell;
                }
            }
        }

        var random = new Random(options.Seed);
        double sigma = options.NoiseDegrees * Math.PI / 180;
        var points = new List<Point>(count);
        for (int j = 0; j < rows; j++)
            for (int i = 0; i < rowStart[j + 1] - rowStart[j]; i++)
            {
                int k = rowStart[j] + i;
                double u = u0 + (i + 0.5) * step + RowShift(j), v = v1 - (j + 0.5) * rowStep;
                double x = (i * step + RowShift(j)) * options.Scale, y = j * rowStep * options.Scale;
                var position = plane.Offset * plane.Normal + u * U + v * V;
                int r = region[k];
                bool indexed = r >= 0 && !(options.NonIndexedFraction > 0 && random.NextDouble() < options.NonIndexedFraction);
                double[,]? measured = null;
                if (indexed)
                {
                    measured = regions[r].Orientation;
                    if (sigma > 0)
                        measured = BungeEuler.Multiply(
                            BungeEuler.AxisAngle(sigma * Normal(random), sigma * Normal(random), sigma * Normal(random)), measured);
                }
                points.Add(new Point(k, j, i, x, y, u, v, position, r, indexed, measured));
            }
        return new Map(plane, options, regions, points, columns, rows, rowStep);
    }

    // Columns of the frame the angles refer to, in cube coordinates (see the class comment).
    public static double[,] EulerFrame(SectionPlane plane, FileFormat format)
    {
        var (u, v) = plane.Basis;
        var n = plane.Normal;
        return format == FileFormat.Ang ? Columns(v, -1 * u, n) : Columns(u, v, n);
    }

    // The map frame x = U, y = −V, z = −N.
    public static double[,] MapFrame(SectionPlane plane)
    {
        var (u, v) = plane.Basis;
        return Columns(u, -1 * v, -1 * plane.Normal);
    }

    // Bunge angles (radians) of an orientation g (cube frame) referred to the frame with
    // columns e: g e.
    public static (double Phi1, double Phi, double Phi2) EulerIn(double[,] g, double[,] frame) =>
        BungeEuler.FromMatrix(BungeEuler.Multiply(g, frame));

    // Writes the formats and the ground truth (<prefix>-truth.csv); returns the paths.
    public static List<string> Write(Map map, string prefix, IEnumerable<FileFormat> formats)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(prefix));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var written = new List<string>();
        foreach (var format in formats.Distinct())
        {
            var path = prefix + (format == FileFormat.Ang ? ".ang" : ".ctf");
            using (var writer = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\r\n" })
            {
                if (format == FileFormat.Ang) WriteAng(map, writer);
                else WriteCtf(map, writer);
            }
            written.Add(path);
        }
        var truth = prefix + "-truth.csv";
        using (var writer = new StreamWriter(truth, false, new UTF8Encoding(false)) { NewLine = "\n" })
            WriteTruth(map, writer);
        written.Add(truth);
        return written;
    }

    public static void WriteAng(Map map, TextWriter w)
    {
        var o = map.Options;
        var inv = CultureInfo.InvariantCulture;
        var frame = EulerFrame(map.Plane, FileFormat.Ang);
        string a = LatticeParameter.ToString("0.000", inv);
        w.WriteLine("# TEM_PIXperUM          1.000000");
        w.WriteLine("# x-star                0.000000");
        w.WriteLine("# y-star                0.000000");
        w.WriteLine("# z-star                0.000000");
        w.WriteLine("# WorkingDistance       0.000000");
        w.WriteLine("#");
        w.WriteLine("# Phase 1");
        w.WriteLine($"# MaterialName  \t{PhaseName}");
        w.WriteLine($"# Formula     \t{PhaseName}");
        w.WriteLine("# Info          \tB2 austenite");
        w.WriteLine($"# Symmetry              {TslSymmetry}");
        w.WriteLine($"# LatticeConstants      {a} {a} {a}  90.000  90.000  90.000");
        w.WriteLine("# NumberFamilies        0");
        w.WriteLine("# Categories0 0 0 0 0 ");
        w.WriteLine("#");
        w.WriteLine(o.Grid == GridKind.Hexagonal ? "# GRID: HexGrid" : "# GRID: SqrGrid");
        w.WriteLine(string.Create(inv, $"# XSTEP: {o.Step * o.Scale:0.######}"));
        w.WriteLine(string.Create(inv, $"# YSTEP: {map.RowStep * o.Scale:0.######}"));
        w.WriteLine(string.Create(inv, $"# NCOLS_ODD: {map.Columns}"));
        w.WriteLine(string.Create(inv, $"# NCOLS_EVEN: {map.EvenColumns}"));
        w.WriteLine(string.Create(inv, $"# NROWS: {map.Rows}"));
        w.WriteLine("#");
        w.WriteLine("# OPERATOR: \tTessa");
        w.WriteLine("#");
        w.WriteLine($"# SAMPLEID: \t{o.Name}");
        w.WriteLine("#");
        w.WriteLine($"# SCANID: \t{PlaneLabel(map.Plane)}");
        w.WriteLine("#");
        w.WriteLine("# NOTES: Start");
        w.WriteLine("# Virtual EBSD map of an exact section of a Tessa microstructure (not measured).");
        w.WriteLine("# Euler angles: Bunge ZXZ, radians, EDAX setting 2 (A1 up, A2 left, A3 out of the map).");
        w.WriteLine("# Not indexed: CI -1 and Euler angles 4 pi. IQ, CI, SEM and fit are placeholders.");
        w.WriteLine("# Ground truth per point: the -truth.csv file written with this one.");
        w.WriteLine("# NOTES: End");
        w.WriteLine("#");
        const double fourPi = 4 * Math.PI;
        foreach (var p in map.Points)
        {
            var (e1, e2, e3) = p.Indexed ? EulerIn(p.Measured!, frame) : (fourPi, fourPi, fourPi);
            w.WriteLine(string.Create(inv, $"{e1,10:F6} {e2,10:F6} {e3,10:F6} {p.X,12:F6} {p.Y,12:F6} {(p.Indexed ? 100.0 : 0.0),8:F1} {(p.Indexed ? 1.0 : -1.0),6:F3}  1      0 {0.0,6:F3}"));
        }
    }

    public static void WriteCtf(Map map, TextWriter w)
    {
        var o = map.Options;
        if (o.Grid != GridKind.Square) throw new ArgumentException(".ctf files have square grids only; use .ang for a hexagonal grid.");
        var inv = CultureInfo.InvariantCulture;
        var frame = EulerFrame(map.Plane, FileFormat.Ctf);
        string step = (o.Step * o.Scale).ToString("0.######", inv);
        string a = LatticeParameter.ToString("0.000", inv);
        w.WriteLine("Channel Text File");
        w.WriteLine($"Prj\t{o.Name} {PlaneLabel(map.Plane)} (Tessa virtual EBSD map)");
        w.WriteLine("Author\tTessa");
        w.WriteLine("JobMode\tGrid");
        w.WriteLine(string.Create(inv, $"XCells\t{map.Columns}"));
        w.WriteLine(string.Create(inv, $"YCells\t{map.Rows}"));
        w.WriteLine($"XStep\t{step}");
        w.WriteLine($"YStep\t{step}");
        w.WriteLine("AcqE1\t0");
        w.WriteLine("AcqE2\t0");
        w.WriteLine("AcqE3\t0");
        w.WriteLine("Euler angles refer to Sample Coordinate system (CS0)!\tMag\t1\tCoverage\t100\tDevice\t0\tKV\t0\tTiltAngle\t0\tTiltAxis\t0");
        w.WriteLine("Phases\t1");
        w.WriteLine($"{a};{a};{a}\t90;90;90\t{PhaseName}\t{OxfordLaueGroup}\t{SpaceGroup}");
        w.WriteLine("Phase\tX\tY\tBands\tError\tEuler1\tEuler2\tEuler3\tMAD\tBC\tBS");
        const double deg = 180 / Math.PI;
        foreach (var p in map.Points)
        {
            string xy = string.Create(inv, $"{p.X:0.######}\t{p.Y:0.######}");
            if (!p.Indexed)
            {
                w.WriteLine($"0\t{xy}\t0\t3\t0.000000\t0.000000\t0.000000\t0.0000\t0\t0");
                continue;
            }
            var (e1, e2, e3) = EulerIn(p.Measured!, frame);
            w.WriteLine(string.Create(inv, $"1\t{xy}\t10\t0\t{e1 * deg:F6}\t{e2 * deg:F6}\t{e3 * deg:F6}\t0.5000\t200\t200"));
        }
    }

    // The ground truth, one row per grid point in the files' order (see docs/07-ebsd.md).
    public static void WriteTruth(Map map, TextWriter w)
    {
        var inv = CultureInfo.InvariantCulture;
        var mapFrame = MapFrame(map.Plane);
        w.WriteLine("index,row,col,x,y,u,v,px,py,pz,indexed,subcell,grain,cid,lamella,phase,variant,phi1,Phi,phi2,map_phi1,map_Phi,map_phi2,misorientation_deg");
        foreach (var p in map.Points)
        {
            var sb = new StringBuilder();
            sb.Append(inv, $"{p.Index},{p.Row},{p.Column},{p.X:R},{p.Y:R},{p.U:R},{p.V:R},{p.Position.X:R},{p.Position.Y:R},{p.Position.Z:R},{(p.Indexed ? 1 : 0)},");
            if (p.Region < 0)
                sb.Append("0,0,0,0,outside,0,,,,,,,");
            else
            {
                var r = map.Regions[p.Region];
                var (a1, a2, a3) = BungeEuler.FromMatrix(r.Orientation);
                var (m1, m2, m3) = EulerIn(r.Orientation, mapFrame);
                // The rotation between the written and the true orientation (no symmetry).
                string noise = p.Indexed ? (BungeEuler.AngleBetween(p.Measured!, r.Orientation) * 180 / Math.PI).ToString("R", inv) : "";
                sb.Append(inv, $"{r.SubCell},{r.Grain},{r.Cid},{r.Lamella},{(r.IsTwin ? "twin" : "matrix")},{r.Variant},")
                  .Append(inv, $"{a1:R},{a2:R},{a3:R},{m1:R},{m2:R},{m3:R},{noise}");
            }
            w.WriteLine(sb.ToString());
        }
    }

    public static string PlaneLabel(SectionPlane plane)
    {
        var n = plane.Normal;
        var inv = CultureInfo.InvariantCulture;
        if (Math.Abs(n.X) == 1 || Math.Abs(n.Y) == 1 || Math.Abs(n.Z) == 1)
        {
            string axis = Math.Abs(n.X) == 1 ? "x" : Math.Abs(n.Y) == 1 ? "y" : "z";
            double sign = n.X + n.Y + n.Z;
            return string.Create(inv, $"{axis} = {plane.Offset * sign:0.####}");
        }
        return string.Create(inv, $"n = ({n.X:0.####} {n.Y:0.####} {n.Z:0.####}), n.p = {plane.Offset:0.####}");
    }

    // Inside or on a counter-clockwise convex polygon.
    private static bool Inside((double U, double V)[] polygon, double u, double v, double eps)
    {
        for (int k = 0; k < polygon.Length; k++)
        {
            var (au, av) = polygon[k];
            var (bu, bv) = polygon[(k + 1) % polygon.Length];
            double cross = (bu - au) * (v - av) - (bv - av) * (u - au);
            double edge = Math.Sqrt((bu - au) * (bu - au) + (bv - av) * (bv - av));
            if (cross < -eps * edge) return false;
        }
        return true;
    }

    private static double Normal(Random random)
    {
        double u1 = 1 - random.NextDouble(), u2 = random.NextDouble();
        return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
    }

    private static double[,] Columns(Vec3 a, Vec3 b, Vec3 c) => new double[,]
    {
        { a.X, b.X, c.X },
        { a.Y, b.Y, c.Y },
        { a.Z, b.Z, c.Z },
    };
}
