namespace Tessa.Voronoi;

// The cells of a Laguerre tessellation of the box [-padding, 1 + padding]^3 with their
// neighbours (computed with voro++; see tessa_laguerre_cells in tessa_voro.h).
// Faces of cell i are Offsets[i] .. Offsets[i + 1] - 1: FaceNeighbors[k] is the index of the
// cell across face k, or BoxBoundary; FaceAreas[k] is its area.
public sealed record LaguerreCells(double[] Volumes, int[] Offsets, int[] FaceNeighbors, double[] FaceAreas)
{
    public const int BoxBoundary = -1;

    public int Count => Volumes.Length;

    public ReadOnlySpan<int> NeighborsOf(int cell) =>
        FaceNeighbors.AsSpan(Offsets[cell], Offsets[cell + 1] - Offsets[cell]);

    public ReadOnlySpan<double> FaceAreasOf(int cell) =>
        FaceAreas.AsSpan(Offsets[cell], Offsets[cell + 1] - Offsets[cell]);

    // Thesis, Definition 14: a non-empty cell that does not meet the boundary of the box.
    public bool IsInner(int cell) => Volumes[cell] > 0 && !NeighborsOf(cell).Contains(BoxBoundary);

    public static LaguerreCells Compute(
        IReadOnlyList<IReadOnlyList<double>> generators,
        IReadOnlyList<double> radii,
        double domainPadding = FeretGeometry.DefaultDomainPadding)
    {
        // Pack wants a direction per generator; the cells don't use one.
        var input = FeretGeometry.Pack(generators, radii, generators);
        int n = radii.Count;
        var volumes = new double[n];
        var offsets = new int[n + 1];
        int capacity = 16 * n; // typical cells have ~14 faces; retried below if too small

        while (true)
        {
            var neighbors = new int[capacity];
            var areas = new double[capacity];
            int needed, status;
            unsafe
            {
                fixed (double* xyz = input.Xyz, r = input.Radii, pv = volumes, pa = areas)
                fixed (int* po = offsets, pn = neighbors)
                {
                    status = NativeMethods.tessa_laguerre_cells(
                        n, xyz, r, domainPadding, pv, po, capacity, pn, pa, &needed);
                }
            }
            if (status == NativeMethods.BufferTooSmall)
            {
                capacity = needed;
                continue;
            }
            FeretGeometry.Check(status);
            return new LaguerreCells(volumes, offsets, neighbors[..needed], areas[..needed]);
        }
    }
}
