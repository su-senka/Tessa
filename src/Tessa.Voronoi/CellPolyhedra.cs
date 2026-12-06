namespace Tessa.Voronoi;

// The cells of a Laguerre tessellation clipped to the unit cube [0, 1]^3, as polyhedra
// (computed with voro++; see tessa_cell_polyhedra in tessa_voro.h). Cells outside the cube
// are empty.
//
// Cell i has the vertices VertexOffsets[i] .. VertexOffsets[i + 1] - 1 (rows of Vertices,
// absolute coordinates) and the faces FaceOffsets[i] .. FaceOffsets[i + 1] - 1. Face k lies
// against FaceNeighbors[k]: a cell index, or a cube wall (WallX0 .. WallZ1). Its vertices
// are listed in FaceVertices in voro++'s format (count, then indices local to the cell),
// cell i's faces starting at IndexOffsets[i].
public sealed record CellPolyhedra(
    int[] VertexOffsets, double[] Vertices,
    int[] FaceOffsets, int[] FaceNeighbors,
    int[] IndexOffsets, int[] FaceVertices)
{
    public const int WallX0 = -1, WallX1 = -2, WallY0 = -3, WallY1 = -4, WallZ0 = -5, WallZ1 = -6;

    public int Count => VertexOffsets.Length - 1;

    public bool IsEmpty(int cell) => FaceOffsets[cell] == FaceOffsets[cell + 1];

    // The vertices of `cell` as (x, y, z) triples.
    public ReadOnlySpan<double> VerticesOf(int cell) =>
        Vertices.AsSpan(3 * VertexOffsets[cell], 3 * (VertexOffsets[cell + 1] - VertexOffsets[cell]));

    // The faces of `cell`: the neighbour across each and its vertex indices (local to the cell).
    public IEnumerable<(int Neighbor, int[] Vertices)> FacesOf(int cell)
    {
        int k = IndexOffsets[cell];
        for (int f = FaceOffsets[cell]; f < FaceOffsets[cell + 1]; f++)
        {
            int count = FaceVertices[k++];
            yield return (FaceNeighbors[f], FaceVertices[k..(k + count)]);
            k += count;
        }
    }

    public static CellPolyhedra Compute(
        IReadOnlyList<IReadOnlyList<double>> generators,
        IReadOnlyList<double> radii,
        double domainPadding = FeretGeometry.DefaultDomainPadding)
    {
        var input = FeretGeometry.Pack(generators, radii, generators);
        int n = radii.Count;
        var vertexOffsets = new int[n + 1];
        var faceOffsets = new int[n + 1];
        var indexOffsets = new int[n + 1];
        // Typical clipped cells have ~25 vertices, ~14 faces and ~90 face indices.
        var capacities = new[] { 32 * n, 16 * n, 128 * n };

        while (true)
        {
            var vertices = new double[3 * capacities[0]];
            var neighbors = new int[capacities[1]];
            var faceVertices = new int[capacities[2]];
            var needed = new int[3];
            int status;
            unsafe
            {
                fixed (double* xyz = input.Xyz, r = input.Radii, pv = vertices)
                fixed (int* pc = capacities, pn = needed, pvo = vertexOffsets, pfo = faceOffsets,
                       pfn = neighbors, pio = indexOffsets, pfv = faceVertices)
                {
                    status = NativeMethods.tessa_cell_polyhedra(
                        n, xyz, r, domainPadding, pc, pn, pvo, pv, pfo, pfn, pio, pfv);
                }
            }
            if (status == NativeMethods.BufferTooSmall)
            {
                capacities = needed;
                continue;
            }
            FeretGeometry.Check(status);
            return new CellPolyhedra(
                vertexOffsets, vertices[..(3 * needed[0])],
                faceOffsets, neighbors[..needed[1]],
                indexOffsets, faceVertices[..needed[2]]);
        }
    }
}
