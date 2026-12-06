using Tessa.Geometry;

namespace Tessa.Meshing;

// A mesh of 10-node tetrahedra. Element nodes are 0-based indices into Nodes in the Abaqus
// C3D10 order: corners 1–4 (positive volume: (2−1)×(3−1)·(4−1) > 0), then the midpoints of
// edges 1–2, 2–3, 3–1, 1–4, 2–4, 3–4. SubCells gives each element's sub-cell (0-based).
public sealed class TetMesh
{
    public required IReadOnlyList<Vec3> Nodes { get; init; }
    public required IReadOnlyList<int[]> Elements { get; init; }
    public required IReadOnlyList<int> SubCells { get; init; }

    // Elements whose corners came in negative order and were reordered.
    public int ReorderedElements { get; init; }

    public (Vec3 A, Vec3 B, Vec3 C, Vec3 D) Corners(int element)
    {
        var e = Elements[element];
        return (Nodes[e[0]], Nodes[e[1]], Nodes[e[2]], Nodes[e[3]]);
    }
}
