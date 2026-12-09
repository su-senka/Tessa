using Tessa.Voronoi;

namespace Tessa.Geometry;

// A convex polyhedron as its face polygons, each ordered counter-clockwise seen from outside.
// Used to measure pieces of grains that are not slabs along the twinning normal (terminating
// lamellae, a second twin family): clipping by half-spaces, volumes and extents.
public sealed class ConvexPolyhedron
{
    // Points this close to a clipping plane count as on it.
    private const double OnPlane = 1e-13;

    public IReadOnlyList<Vec3[]> Faces { get; }

    public ConvexPolyhedron(IReadOnlyList<Vec3[]> faces) => Faces = faces;

    public bool IsEmpty => Faces.Count < 4;

    public static ConvexPolyhedron Box(Vec3 lo, Vec3 hi)
    {
        Vec3 P(int i) => new((i & 1) == 0 ? lo.X : hi.X, (i & 2) == 0 ? lo.Y : hi.Y, (i & 4) == 0 ? lo.Z : hi.Z);
        int[][] faces = [[0, 2, 3, 1], [4, 5, 7, 6], [0, 1, 5, 4], [2, 6, 7, 3], [0, 4, 6, 2], [1, 3, 7, 5]];
        return new ConvexPolyhedron(faces.Select(f => f.Select(P).ToArray()).ToList());
    }

    public static ConvexPolyhedron UnitCube { get; } = Box(Vec3.Zero, new Vec3(1, 1, 1));

    // A cell of CellPolyhedra (the grain clipped to the unit cube), faces oriented outwards.
    public static ConvexPolyhedron FromCell(CellPolyhedra cells, int cell)
    {
        var coords = cells.VerticesOf(cell);
        var vertices = new Vec3[coords.Length / 3];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new Vec3(coords[3 * i], coords[3 * i + 1], coords[3 * i + 2]);
        var centre = vertices.Aggregate(Vec3.Zero, (s, p) => s + p) / Math.Max(1, vertices.Length);
        var faces = new List<Vec3[]>();
        foreach (var (_, local) in cells.FacesOf(cell))
        {
            var polygon = local.Select(i => vertices[i]).ToArray();
            if (polygon.Length < 3) continue;
            var faceCentre = polygon.Aggregate(Vec3.Zero, (s, p) => s + p) / polygon.Length;
            if (Vec3.Dot(Vec3.Newell(polygon), faceCentre - centre) < 0) Array.Reverse(polygon);
            faces.Add(polygon);
        }
        return new ConvexPolyhedron(faces);
    }

    // The part with normal · x ≤ offset.
    public ConvexPolyhedron Clip(Vec3 normal, double offset)
    {
        var faces = new List<Vec3[]>(Faces.Count + 1);
        var cap = new List<Vec3>();
        bool cut = false;
        foreach (var face in Faces)
        {
            var kept = new List<Vec3>(face.Length + 2);
            for (int i = 0; i < face.Length; i++)
            {
                var a = face[i];
                var b = face[(i + 1) % face.Length];
                double sa = Vec3.Dot(normal, a) - offset, sb = Vec3.Dot(normal, b) - offset;
                if (sa <= OnPlane) kept.Add(a);
                if (Math.Abs(sa) <= OnPlane) cap.Add(a);
                if ((sa < -OnPlane && sb > OnPlane) || (sa > OnPlane && sb < -OnPlane))
                {
                    // From the lexicographically smaller end, so that both faces of the edge get
                    // the same point.
                    var x = Less(a, b) ? a + sa / (sa - sb) * (b - a) : b + sb / (sb - sa) * (a - b);
                    kept.Add(x);
                    cap.Add(x);
                }
                if (sa > OnPlane) cut = true;
            }
            var clean = Distinct(kept);
            if (clean.Count >= 3 && Vec3.Newell(clean).Length > 1e-26) faces.Add(clean.ToArray());
        }
        if (!cut) return this;
        var ordered = OrderAround(Distinct(cap), normal);
        if (ordered.Count >= 3 && Vec3.Newell(ordered).Length > 1e-26) faces.Add(ordered.ToArray());
        return new ConvexPolyhedron(faces.Count >= 4 ? faces : []);
    }

    // The part with lower ≤ normal · (x − origin) ≤ upper.
    public ConvexPolyhedron Slab(Vec3 normal, Vec3 origin, double lower, double upper)
    {
        double o = Vec3.Dot(normal, origin);
        return Clip(normal, o + upper).Clip(-normal, -(o + lower));
    }

    // The part with normal · (x − origin) ≤ offset.
    public ConvexPolyhedron Below(Vec3 normal, Vec3 origin, double offset) => Clip(normal, Vec3.Dot(normal, origin) + offset);

    public double Volume()
    {
        if (IsEmpty) return 0;
        double v = 0;
        foreach (var f in Faces)
            for (int i = 1; i + 1 < f.Length; i++)
                v += Vec3.Dot(f[0], Vec3.Cross(f[i], f[i + 1]));
        return v / 6;
    }

    // The range of direction · (x − origin) over the polyhedron (NaN, NaN when empty).
    public (double Min, double Max) Extent(Vec3 direction, Vec3 origin)
    {
        if (IsEmpty) return (double.NaN, double.NaN);
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (var f in Faces)
            foreach (var p in f)
            {
                double s = Vec3.Dot(direction, p - origin);
                lo = Math.Min(lo, s);
                hi = Math.Max(hi, s);
            }
        return (lo, hi);
    }

    // The edges, each once.
    public IEnumerable<(Vec3 A, Vec3 B)> Edges()
    {
        var seen = new HashSet<(Vec3, Vec3)>();
        foreach (var f in Faces)
            for (int i = 0; i < f.Length; i++)
            {
                var a = f[i];
                var b = f[(i + 1) % f.Length];
                if (seen.Contains((b, a))) continue;
                seen.Add((a, b));
                yield return (a, b);
            }
    }

    // The full Laguerre cell of generator i: the box clipped by the power bisectors with its
    // neighbours, |x − g_i|² − r_i² ≤ |x − g_j|² − r_j².
    public static ConvexPolyhedron LaguerreCell(
        IReadOnlyList<IReadOnlyList<double>> generators, IReadOnlyList<double> radii, int i, IEnumerable<int> neighbours,
        double padding = FeretGeometry.DefaultDomainPadding)
    {
        var cell = Box(new Vec3(-padding, -padding, -padding), new Vec3(1 + padding, 1 + padding, 1 + padding));
        var gi = Vec3.From(generators[i]);
        foreach (int j in neighbours)
        {
            if (j < 0 || j == i) continue;
            var gj = Vec3.From(generators[j]);
            var n = 2 * (gj - gi);
            double offset = Vec3.Dot(gj, gj) - Vec3.Dot(gi, gi) - radii[j] * radii[j] + radii[i] * radii[i];
            double length = n.Length;
            cell = cell.Clip(n / length, offset / length);
            if (cell.IsEmpty) break;
        }
        return cell;
    }

    // The part of a planar convex polygon with normal · x ≤ offset (fewer than 3 points when
    // nothing of it is left).
    public static Vec3[] ClipPolygon(IReadOnlyList<Vec3> polygon, Vec3 normal, double offset)
    {
        var kept = new List<Vec3>(polygon.Count + 2);
        for (int i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            double sa = Vec3.Dot(normal, a) - offset, sb = Vec3.Dot(normal, b) - offset;
            if (sa <= OnPlane) kept.Add(a);
            if ((sa < -OnPlane && sb > OnPlane) || (sa > OnPlane && sb < -OnPlane))
                kept.Add(Less(a, b) ? a + sa / (sa - sb) * (b - a) : b + sb / (sb - sa) * (a - b));
        }
        return [.. Distinct(kept)];
    }

    private static bool Less(Vec3 a, Vec3 b) =>
        a.X < b.X || (a.X == b.X && (a.Y < b.Y || (a.Y == b.Y && a.Z < b.Z)));

    private static List<Vec3> Distinct(List<Vec3> points)
    {
        var result = new List<Vec3>(points.Count);
        foreach (var p in points)
            if (!result.Any(q => (q - p).Length <= 1e-12)) result.Add(p);
        return result;
    }

    // Points of a planar convex polygon ordered counter-clockwise around the normal.
    private static List<Vec3> OrderAround(List<Vec3> points, Vec3 normal)
    {
        if (points.Count < 3) return points;
        var e1 = Math.Abs(normal.X) < 0.9 ? Vec3.Cross(normal, new Vec3(1, 0, 0)).Normalized() : Vec3.Cross(normal, new Vec3(0, 1, 0)).Normalized();
        var e2 = Vec3.Cross(normal, e1);
        var c = points.Aggregate(Vec3.Zero, (s, p) => s + p) / points.Count;
        return points.OrderBy(p => Math.Atan2(Vec3.Dot(p - c, e2), Vec3.Dot(p - c, e1))).ToList();
    }
}
