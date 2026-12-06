using System.Globalization;
using System.Text;

namespace Tessa.Geometry;

// Writes a nested tessellation as a Neper tessellation file (format 3.5), with the same
// structure as the two-scale 2scale.tess Neper writes: one cell per sub-cell, numbered in
// grain order and then layer order, and a **scale section giving each cell's grain and
// layer. It can be read back with `neper -T -loadtess` (statistics, visualisation) and
// meshed with `neper -M`.
//
// Orientations are written as Bunge Euler angles in degrees (descriptor
// euler-bunge:passive), converted from the radians Tessa uses.
public static class TessWriter
{
    private static readonly (string Label, Vec3 P)[] DomainVertices =
    [
        ("x0y0z0", new(0, 0, 0)), ("x1y0z0", new(1, 0, 0)), ("x1y1z0", new(1, 1, 0)), ("x0y1z0", new(0, 1, 0)),
        ("x0y0z1", new(0, 0, 1)), ("x0y1z1", new(0, 1, 1)), ("x1y1z1", new(1, 1, 1)), ("x1y0z1", new(1, 0, 1)),
    ];

    // Domain edges as Neper numbers them: (first vertex, second vertex, label), 1-based.
    private static readonly (int A, int B, string Label)[] DomainEdges =
    [
        (4, 6, "x0y1"), (6, 5, "x0z1"), (5, 1, "x0y0"), (1, 4, "x0z0"),
        (2, 8, "x1y0"), (8, 7, "x1z1"), (7, 3, "x1y1"), (3, 2, "x1z0"),
        (5, 8, "y0z1"), (2, 1, "y0z0"), (4, 3, "y1z0"), (7, 6, "y1z1"),
    ];

    // Domain faces: vertices, edges, plane "d a b c" (normal into the domain), label and the
    // wall id (CellPolyhedra.WallX0 .. WallZ1) whose faces lie on it.
    private static readonly (int[] V, int[] E, string Plane, string Label, int Wall)[] DomainFaces =
    [
        ([4, 6, 5, 1], [1, 2, 3, 4], "0 1 0 0", "x0", -1),
        ([2, 8, 7, 3], [5, 6, 7, 8], "-1 -1 0 0", "x1", -2),
        ([1, 5, 8, 2], [3, 9, 5, 10], "0 0 1 0", "y0", -3),
        ([4, 3, 7, 6], [11, 7, 12, 1], "-1 0 -1 0", "y1", -4),
        ([1, 2, 3, 4], [10, 8, 11, 4], "0 0 0 1", "z0", -5),
        ([5, 6, 7, 8], [2, 12, 6, 9], "-1 0 0 -1", "z1", -6),
    ];

    private const double OnDomainTolerance = 1e-9;

    public static void Write(NestedGeometry geometry, IReadOnlyList<IReadOnlyList<double>> eulerBungeRadians, string path)
    {
        if (eulerBungeRadians.Count != geometry.SubCells.Count)
            throw new ArgumentException("One orientation per sub-cell is required.", nameof(eulerBungeRadians));
        var inv = CultureInfo.InvariantCulture;
        string R(double v) => (v == 0 ? 0.0 : v).ToString("R", inv);
        var sb = new StringBuilder();
        void Line(string s) => sb.Append(s).Append('\n');

        var positions = geometry.Vertices;
        var subCells = geometry.SubCells;

        // Edges: every vertex pair consecutive in a face, numbered in order of appearance.
        var edgeIds = new Dictionary<(int, int), int>();
        var edges = new List<(int A, int B)>();
        var faceEdges = new List<int[]>(geometry.Faces.Count);
        foreach (var face in geometry.Faces)
        {
            var v = face.Vertices;
            var signed = new int[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                int a = v[i], b = v[(i + 1) % v.Length];
                var key = (Math.Min(a, b), Math.Max(a, b));
                if (!edgeIds.TryGetValue(key, out int id))
                {
                    edges.Add(key);
                    id = edges.Count;
                    edgeIds[key] = id;
                }
                signed[i] = edges[id - 1].A == a ? id : -id;
            }
            faceEdges.Add(signed);
        }

        Line("***tess");
        Line(" **format");
        Line("   3.5");
        Line(" **general");
        Line("   3 standard");
        Line(" **cell");
        Line(string.Create(inv, $"  {subCells.Count}"));
        Line("  *crysym");
        Line("   cubic");
        Line("  *seed");
        for (int c = 0; c < subCells.Count; c++)
        {
            var centre = Centroid(geometry, c);
            Line($"   {c + 1} {R(centre.X)} {R(centre.Y)} {R(centre.Z)} 0");
        }
        Line("  *ori");
        Line("   euler-bunge:passive");
        foreach (var e in eulerBungeRadians)
            Line($"   {R(e[0] * 180 / Math.PI)} {R(e[1] * 180 / Math.PI)} {R(e[2] * 180 / Math.PI)}");

        Line(" **vertex");
        Line(string.Create(inv, $" {positions.Count}"));
        for (int v = 0; v < positions.Count; v++)
            Line($"   {v + 1} {R(positions[v].X)} {R(positions[v].Y)} {R(positions[v].Z)} 0");

        Line(" **edge");
        Line(string.Create(inv, $" {edges.Count}"));
        for (int e = 0; e < edges.Count; e++)
            Line(string.Create(inv, $"   {e + 1} {edges[e].A + 1} {edges[e].B + 1} 0"));

        Line(" **face");
        Line(string.Create(inv, $" {geometry.Faces.Count}"));
        for (int f = 0; f < geometry.Faces.Count; f++)
        {
            var v = geometry.Faces[f].Vertices;
            var polygon = v.Select(i => positions[i]).ToList();
            var n = Vec3.Newell(polygon).Normalized();
            Line(string.Create(inv, $"   {f + 1} {v.Length} {string.Join(' ', v.Select(i => i + 1))}"));
            Line(string.Create(inv, $"     {v.Length} {string.Join(' ', faceEdges[f])}"));
            Line($"     {R(Vec3.Dot(n, polygon[0]))} {R(n.X)} {R(n.Y)} {R(n.Z)}");
            Line("     0 0 0 0 0");
        }

        Line(" **polyhedron");
        Line(string.Create(inv, $" {subCells.Count}"));
        for (int c = 0; c < subCells.Count; c++)
        {
            var faces = geometry.SubCellFaces[c];
            Line(string.Create(inv,
                $"   {c + 1} {faces.Count} {string.Join(' ', faces.Select(f => f.Front ? f.Face + 1 : -(f.Face + 1)))}"));
        }

        WriteDomain(geometry, edges, Line);

        Line(" **scale");
        Line("  *general");
        Line("   2");
        Line("  *cellid");
        foreach (var s in subCells)
            Line(string.Create(inv, $"   {s.Id + 1} {s.Grain + 1} {s.Layer + 1}"));
        Line("***end");

        File.WriteAllText(path, sb.ToString());
    }

    private static void WriteDomain(NestedGeometry geometry, List<(int A, int B)> edges, Action<string> line)
    {
        var inv = CultureInfo.InvariantCulture;
        var positions = geometry.Vertices;
        bool Near(Vec3 a, Vec3 b) => (a - b).Length <= OnDomainTolerance;

        line(" **domain");
        line("  *general");
        line("   cube");
        line("  *vertex");
        line("   8");
        for (int d = 0; d < DomainVertices.Length; d++)
        {
            var (label, p) = DomainVertices[d];
            int v = Enumerable.Range(0, positions.Count).FirstOrDefault(i => Near(positions[i], p), -1);
            if (v < 0) throw new InvalidOperationException($"No vertex at the cube corner {label}.");
            line(string.Create(inv, $"   {d + 1} {p.X} {p.Y} {p.Z} {label}"));
            line(string.Create(inv, $"      1 {v + 1}"));
        }

        line("  *edge");
        line("   12");
        for (int d = 0; d < DomainEdges.Length; d++)
        {
            var (a, b, label) = DomainEdges[d];
            var pa = DomainVertices[a - 1].P;
            var pb = DomainVertices[b - 1].P;
            var on = new List<int>();
            for (int e = 0; e < edges.Count; e++)
                if (OnSegment(positions[edges[e].A], pa, pb) && OnSegment(positions[edges[e].B], pa, pb))
                    on.Add(e + 1);
            line(string.Create(inv, $"   {d + 1} 2 {a} {b}"));
            line("     line");
            line("     0");
            line($"     {label}");
            line(string.Create(inv, $"     {on.Count} {string.Join(' ', on)}"));
        }

        line("  *face");
        line("   6");
        for (int d = 0; d < DomainFaces.Length; d++)
        {
            var (v, e, plane, label, wall) = DomainFaces[d];
            var faces = Enumerable.Range(0, geometry.Faces.Count)
                .Where(f => geometry.Faces[f].Kind == FaceKind.Wall && geometry.Faces[f].Wall == wall)
                .Select(f => f + 1)
                .ToList();
            line(string.Create(inv, $"   {d + 1} 4 {string.Join(' ', v)}"));
            line(string.Create(inv, $"     4 {string.Join(' ', e)}"));
            line("     plane");
            line($"     4 {plane}");
            line($"     {label}");
            line(string.Create(inv, $"     {faces.Count} {string.Join(' ', faces)}"));
        }
    }

    private static bool OnSegment(Vec3 p, Vec3 a, Vec3 b)
    {
        var d = b - a;
        double t = Vec3.Dot(p - a, d) / Vec3.Dot(d, d);
        return t >= -OnDomainTolerance && t <= 1 + OnDomainTolerance && (p - a - t * d).Length <= OnDomainTolerance;
    }

    // Volume centroid of a sub-cell (tetrahedra from the origin to each face triangle).
    internal static Vec3 Centroid(NestedGeometry geometry, int subCell)
    {
        var positions = geometry.Vertices;
        var sum = Vec3.Zero;
        double volume = 0;
        foreach (var (f, front) in geometry.SubCellFaces[subCell])
        {
            var poly = geometry.Faces[f].Vertices;
            var p0 = positions[poly[0]];
            for (int i = 1; i + 1 < poly.Length; i++)
            {
                var p1 = positions[poly[i]];
                var p2 = positions[poly[i + 1]];
                double v = Vec3.Dot(p0, Vec3.Cross(p1, p2)) / 6 * (front ? 1 : -1);
                volume += v;
                sum += v / 4 * (p0 + p1 + p2);
            }
        }
        return volume == 0 ? Vec3.Zero : sum / volume;
    }
}
