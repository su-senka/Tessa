using System.Globalization;
using System.Text;
using Tessa.Geometry;

namespace Tessa.Meshing;

// Writes a nested tessellation as one Gmsh model (.geo, built-in kernel): its vertices,
// edges and planar faces once each, and every sub-cell a Volume and a Physical Volume
// numbered like the sub-cell (1-based). Faces between two sub-cells are meshed once, so the
// mesh is conforming.
public static class GmshGeoWriter
{
    // The model's edges (Gmsh curve k + 1 is edge k) and each face's loop of signed curves.
    public static (List<(int A, int B)> Edges, List<int[]> Loops) Topology(NestedGeometry geometry)
    {
        var edgeIds = new Dictionary<(int, int), int>();
        var edges = new List<(int A, int B)>();
        var loops = new List<int[]>(geometry.Faces.Count);
        foreach (var face in geometry.Faces)
        {
            var v = face.Vertices;
            var loop = new int[v.Length];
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
                loop[i] = edges[id - 1].A == a ? id : -id;
            }
            loops.Add(loop);
        }
        return (edges, loops);
    }

    // elementOrder 1 writes 4-node tetrahedra (improved and made quadratic by Tessa), 2
    // writes Gmsh's own 10-node tetrahedra with straight edges.
    public static void Write(NestedGeometry geometry, MeshSizing sizing, string path, int elementOrder = 1)
    {
        sizing.Validate();
        var inv = CultureInfo.InvariantCulture;
        string R(double v) => v.ToString("R", inv);
        var positions = geometry.Vertices;
        var (edges, loops) = Topology(geometry);

        var shortest = new double[positions.Count];
        Array.Fill(shortest, double.PositiveInfinity);
        foreach (var (a, b) in edges)
        {
            double d = (positions[a] - positions[b]).Length;
            shortest[a] = Math.Min(shortest[a], d);
            shortest[b] = Math.Min(shortest[b], d);
        }

        var sb = new StringBuilder();
        void Line(string s) => sb.Append(s).Append('\n');
        Line("// Nested tessellation written by Tessa: one Volume and Physical Volume per sub-cell.");
        Line("Geometry.AutoCoherence = 0;");
        Line("Mesh.Algorithm = 6;");
        Line("Mesh.Algorithm3D = 1;");
        Line("Mesh.Optimize = 1;");
        Line(string.Create(inv, $"Mesh.ElementOrder = {elementOrder};"));
        Line("Mesh.SecondOrderLinear = 1;");
        Line("Mesh.MshFileVersion = 4.1;");
        Line("Mesh.Binary = 0;");
        Line($"Mesh.MeshSizeMin = {R(sizing.MinSize)};");
        Line($"Mesh.MeshSizeMax = {R(sizing.MaxSize)};");
        for (int v = 0; v < positions.Count; v++)
        {
            var p = positions[v];
            double size = sizing.SizeAt(double.IsInfinity(shortest[v]) ? sizing.MaxSize : shortest[v]);
            Line(string.Create(inv, $"Point({v + 1}) = {{{R(p.X)}, {R(p.Y)}, {R(p.Z)}, {R(size)}}};"));
        }
        for (int e = 0; e < edges.Count; e++)
            Line(string.Create(inv, $"Line({e + 1}) = {{{edges[e].A + 1}, {edges[e].B + 1}}};"));
        for (int f = 0; f < loops.Count; f++)
        {
            Line(string.Create(inv, $"Curve Loop({f + 1}) = {{{string.Join(", ", loops[f])}}};"));
            Line(string.Create(inv, $"Plane Surface({f + 1}) = {{{f + 1}}};"));
        }
        for (int c = 0; c < geometry.SubCells.Count; c++)
        {
            var faces = geometry.SubCellFaces[c].Select(f => f.Front ? f.Face + 1 : -(f.Face + 1));
            Line(string.Create(inv, $"Surface Loop({c + 1}) = {{{string.Join(", ", faces)}}};"));
            Line(string.Create(inv, $"Volume({c + 1}) = {{{c + 1}}};"));
            Line(string.Create(inv, $"Physical Volume({c + 1}) = {{{c + 1}}};"));
        }
        File.WriteAllText(path, sb.ToString());
    }
}
