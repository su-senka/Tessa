namespace Tessa.Geometry;

// A plane n · p = Offset with a unit normal, and an orthonormal basis (U, V) of it so that
// (U, V, Normal) is right-handed. For the axis planes the basis is the other two axes in
// cyclic order: x → (y, z), y → (z, x), z → (x, y).
public readonly record struct SectionPlane(Vec3 Normal, double Offset)
{
    public (Vec3 U, Vec3 V) Basis
    {
        get
        {
            var n = Normal;
            Vec3 u;
            if (Math.Abs(n.X) == 1) u = new Vec3(0, 1, 0);
            else if (Math.Abs(n.Y) == 1) u = new Vec3(0, 0, 1);
            else if (Math.Abs(n.Z) == 1) u = new Vec3(1, 0, 0);
            else
            {
                // V is the steepest direction of the plane towards +z (or +x for planes
                // nearly perpendicular to z).
                var helper = Math.Abs(n.Z) < 0.9 ? new Vec3(0, 0, 1) : new Vec3(1, 0, 0);
                var v = (helper - Vec3.Dot(helper, n) * n).Normalized();
                return (Vec3.Cross(v, n), v);
            }
            return (u, Vec3.Cross(n, u));
        }
    }

    // Coordinates of p in the plane's basis.
    public (double U, double V) Project(Vec3 p)
    {
        var (u, v) = Basis;
        return (Vec3.Dot(p, u), Vec3.Dot(p, v));
    }

    public static SectionPlane FromAngles(double azimuthDegrees, double elevationDegrees, double offset)
    {
        double a = azimuthDegrees * Math.PI / 180, e = elevationDegrees * Math.PI / 180;
        return new SectionPlane(new Vec3(Math.Cos(e) * Math.Cos(a), Math.Cos(e) * Math.Sin(a), Math.Sin(e)), offset);
    }
}

// One cell's cross-section: a convex polygon, counter-clockwise seen from the normal's tip.
public sealed record SectionPolygon(int Cell, Vec3[] Points);

// Exact planar sections of tessellations of convex cells.
public static class PlaneSection
{
    private const double OnPlane = 1e-12;

    // The cross-section of every cell the plane passes through (touching only a vertex,
    // an edge or a face gives no polygon).
    public static List<SectionPolygon> Cut(Tessellation tessellation, SectionPlane plane)
    {
        var result = new List<SectionPolygon>();
        var side = tessellation.Vertices.Select(p => Vec3.Dot(plane.Normal, p) - plane.Offset).ToArray();
        for (int c = 0; c < tessellation.CellCount; c++)
        {
            var faces = tessellation.Polyhedra[c].Select(f => tessellation.Faces[f.Face]);
            var polygon = CutCell(tessellation.Vertices, side, faces, plane);
            if (polygon is not null) result.Add(new SectionPolygon(c, polygon));
        }
        return result;
    }

    // The unit cube's cross-section.
    public static Vec3[] Cube(SectionPlane plane)
    {
        Vec3[] corners =
        [
            new(0, 0, 0), new(1, 0, 0), new(1, 1, 0), new(0, 1, 0),
            new(0, 0, 1), new(1, 0, 1), new(1, 1, 1), new(0, 1, 1),
        ];
        int[][] faces = [[0, 3, 2, 1], [4, 5, 6, 7], [0, 1, 5, 4], [2, 3, 7, 6], [0, 4, 7, 3], [1, 2, 6, 5]];
        var side = corners.Select(p => Vec3.Dot(plane.Normal, p) - plane.Offset).ToArray();
        return CutCell(corners, side, faces, plane) ?? [];
    }

    // The range of offsets over which the plane's normal meets the unit cube.
    public static (double Min, double Max) CubeRange(Vec3 normal)
    {
        double min = 0, max = 0;
        foreach (var c in new[] { normal.X, normal.Y, normal.Z })
        {
            if (c < 0) min += c;
            else max += c;
        }
        return (min, max);
    }

    // The part of a cell on the near side of the plane (n · p ≤ offset), as polygons oriented
    // outwards: each face that remains, clipped (Face = its index), and the cap where the
    // plane crosses the cell (Face = -1). Without a plane, the whole cell. Empty when the
    // cell lies beyond the plane.
    public static List<(int Face, Vec3[] Polygon)> ClipCell(Tessellation tessellation, int cell, SectionPlane? plane)
    {
        var result = new List<(int, Vec3[])>();
        var centre = tessellation.VertexCentre(cell);
        foreach (var (f, _) in tessellation.Polyhedra[cell])
        {
            var polygon = tessellation.Faces[f].Select(i => tessellation.Vertices[i]).ToArray();
            if (plane is { } p && ClipPolygon(polygon, p) is var clipped)
            {
                if (clipped is null) continue;
                polygon = clipped;
            }
            if (Vec3.Dot(Vec3.Newell(polygon), polygon[0] - centre) < 0) Array.Reverse(polygon);
            result.Add((f, polygon));
        }
        if (plane is { } q && result.Count > 0)
        {
            var side = tessellation.Vertices.Select(v => Vec3.Dot(q.Normal, v) - q.Offset).ToArray();
            var faces = tessellation.Polyhedra[cell].Select(f => tessellation.Faces[f.Face]);
            if (CutCell(tessellation.Vertices, side, faces, q) is { } cap) result.Add((-1, cap));
        }
        return result;
    }

    // The part of a convex polygon with n · p ≤ offset (null when less than a polygon is left).
    public static Vec3[]? ClipPolygon(IReadOnlyList<Vec3> polygon, SectionPlane plane)
    {
        var result = new List<Vec3>(polygon.Count + 2);
        for (int i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            double sa = Vec3.Dot(plane.Normal, a) - plane.Offset, sb = Vec3.Dot(plane.Normal, b) - plane.Offset;
            bool inA = sa <= OnPlane, inB = sb <= OnPlane;
            if (inA) result.Add(a);
            if ((sa < -OnPlane && sb > OnPlane) || (sa > OnPlane && sb < -OnPlane))
                result.Add(a + sa / (sa - sb) * (b - a));
        }
        // Drop points left on the plane twice.
        var distinct = new List<Vec3>(result.Count);
        foreach (var p in result)
            if (distinct.Count == 0 || (distinct[^1] - p).Length > 1e-12) distinct.Add(p);
        if (distinct.Count > 1 && (distinct[0] - distinct[^1]).Length <= 1e-12) distinct.RemoveAt(distinct.Count - 1);
        if (distinct.Count < 3 || Vec3.Newell(distinct).Length < 1e-24) return null;
        return distinct.ToArray();
    }

    // Volume enclosed by outward polygons (divergence theorem).
    public static double Volume(IEnumerable<Vec3[]> polygons)
    {
        double volume = 0;
        foreach (var poly in polygons)
            for (int i = 1; i + 1 < poly.Length; i++)
                volume += Vec3.Dot(poly[0], Vec3.Cross(poly[i], poly[i + 1])) / 6;
        return volume;
    }

    // Area of a planar polygon.
    public static double Area(IReadOnlyList<Vec3> polygon) => Vec3.Newell(polygon).Length / 2;

    private static Vec3[]? CutCell(IReadOnlyList<Vec3> vertices, double[] side, IEnumerable<int[]> faces, SectionPlane plane)
    {
        var points = new List<Vec3>();
        bool above = false, below = false;
        var seen = new HashSet<(int, int)>();
        foreach (var face in faces)
            for (int k = 0; k < face.Length; k++)
            {
                int a = face[k], b = face[(k + 1) % face.Length];
                double sa = side[a], sb = side[b];
                if (sa > OnPlane) above = true;
                if (sa < -OnPlane) below = true;
                if (!seen.Add((Math.Min(a, b), Math.Max(a, b)))) continue;
                if (Math.Abs(sa) <= OnPlane) points.Add(vertices[a]);
                if (Math.Abs(sb) <= OnPlane) points.Add(vertices[b]);
                if ((sa > OnPlane && sb < -OnPlane) || (sa < -OnPlane && sb > OnPlane))
                    points.Add(vertices[a] + sa / (sa - sb) * (vertices[b] - vertices[a]));
            }
        if (!above || !below) return null;

        // Distinct points, ordered counter-clockwise around their centroid in the plane.
        var distinct = new List<Vec3>();
        foreach (var p in points)
            if (!distinct.Any(q => (q - p).Length <= 1e-12)) distinct.Add(p);
        if (distinct.Count < 3) return null;
        var (u, v) = plane.Basis;
        var centre = distinct.Aggregate(Vec3.Zero, (s, p) => s + p) / distinct.Count;
        return distinct
            .OrderBy(p => Math.Atan2(Vec3.Dot(p - centre, v), Vec3.Dot(p - centre, u)))
            .ToArray();
    }
}
