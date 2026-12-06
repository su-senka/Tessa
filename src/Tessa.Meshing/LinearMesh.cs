using Tessa.Geometry;

namespace Tessa.Meshing;

// Where a node may move without changing the geometry: nowhere (a geometry vertex), along a
// geometry edge, within a (planar) geometry face, or anywhere (inside a sub-cell).
public enum NodeKind { Fixed, OnEdge, OnFace, Interior }

// A mesh of 4-node tetrahedra (positive orientation) classified on the geometry: every node
// knows its kind and, on an edge or face, the edge or face (0-based, GmshGeoWriter's
// numbering of edges, NestedGeometry's of faces).
public sealed class LinearMesh
{
    public required Vec3[] Nodes { get; init; }
    public required NodeKind[] Kinds { get; init; }
    public required int[] Entities { get; init; }
    public required int[][] Tets { get; init; }
    public required int[] SubCells { get; init; }

    // Abaqus C3D10 elements with straight edges: the midpoints of each tetrahedron edge
    // become nodes (shared between elements), numbered after the corners.
    public TetMesh ToQuadratic()
    {
        var nodes = new List<Vec3>(Nodes);
        var midpoints = new Dictionary<(int, int), int>();
        int Mid(int a, int b)
        {
            var key = (Math.Min(a, b), Math.Max(a, b));
            if (!midpoints.TryGetValue(key, out int m))
            {
                m = nodes.Count;
                nodes.Add((Nodes[a] + Nodes[b]) / 2);
                midpoints[key] = m;
            }
            return m;
        }
        var elements = Tets.Select(t => new[]
        {
            t[0], t[1], t[2], t[3], Mid(t[0], t[1]), Mid(t[1], t[2]), Mid(t[2], t[0]),
            Mid(t[0], t[3]), Mid(t[1], t[3]), Mid(t[2], t[3]),
        }).ToList();
        return new TetMesh { Nodes = nodes, Elements = elements, SubCells = SubCells };
    }
}
