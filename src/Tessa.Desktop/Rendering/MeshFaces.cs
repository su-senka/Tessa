using System.Numerics;
using Tessa.Geometry;
using Tessa.Meshing;

namespace Tessa.Desktop.Rendering;

// The faces of a tetrahedral mesh with the tetrahedra on either side, for drawing the
// surface of any subset of the tetrahedra: face f has corners (A, B, C), counter-clockwise
// seen from outside T1, and T2 the tetrahedron on the other side (-1 on the boundary). Per
// tetrahedron: its sub-cell, centroid, element number and smallest dihedral angle.
public sealed class MeshFaces
{
    public required Vector3[] Nodes { get; init; }
    public required int[] SubCells { get; init; }
    public required Vec3[] Centroids { get; init; }
    public required int[] ElementIds { get; init; }
    public required float[] MinDihedralDegrees { get; init; }
    public required int[] A { get; init; }
    public required int[] B { get; init; }
    public required int[] C { get; init; }
    public required int[] T1 { get; init; }
    public required int[] T2 { get; init; }

    public static MeshFaces Build(InpMesh inp)
    {
        var mesh = inp.Mesh;
        var nodes = mesh.Nodes;
        var tets = mesh.Elements;
        long n = nodes.Count;
        var index = new Dictionary<long, int>(tets.Count * 2);
        var a = new List<int>(); var b = new List<int>(); var c = new List<int>();
        var t1 = new List<int>(); var t2 = new List<int>();
        var centroids = new Vec3[tets.Count];
        var quality = new float[tets.Count];
        for (int e = 0; e < tets.Count; e++)
        {
            var q = tets[e];
            centroids[e] = (nodes[q[0]] + nodes[q[1]] + nodes[q[2]] + nodes[q[3]]) / 4;
            quality[e] = (float)TetQuality.MinDihedralDegrees(nodes[q[0]], nodes[q[1]], nodes[q[2]], nodes[q[3]]);
            for (int k = 0; k < 4; k++)
            {
                // The face opposite corner k, oriented away from it.
                int i = q[(k + 1) % 4], j = q[(k + 2) % 4], l = q[(k + 3) % 4];
                var normal = Vec3.Cross(nodes[j] - nodes[i], nodes[l] - nodes[i]);
                if (Vec3.Dot(normal, nodes[i] - nodes[q[k]]) < 0) (j, l) = (l, j);
                Span<int> key = [i, j, l];
                key.Sort();
                long id = (key[0] * n + key[1]) * n + key[2];
                if (index.TryGetValue(id, out int f))
                    t2[f] = e;
                else
                {
                    index[id] = a.Count;
                    a.Add(i); b.Add(j); c.Add(l); t1.Add(e); t2.Add(-1);
                }
            }
        }
        return new MeshFaces
        {
            Nodes = nodes.Select(p => new Vector3((float)p.X, (float)p.Y, (float)p.Z)).ToArray(),
            SubCells = mesh.SubCells.ToArray(),
            Centroids = centroids,
            ElementIds = inp.ElementIds,
            MinDihedralDegrees = quality,
            A = a.ToArray(), B = b.ToArray(), C = c.ToArray(), T1 = t1.ToArray(), T2 = t2.ToArray(),
        };
    }
}
