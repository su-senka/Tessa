using Tessa.Geometry;

namespace Tessa.Meshing;

// Per sub-cell: element count, volume of its elements and their smallest dihedral angle.
public sealed record SubCellMeshStats(int Elements, double Volume, double MinDihedralDegrees);

// Quality of a mesh of a nested tessellation. Angles in degrees, lengths in cube edges.
public sealed record MeshReport
{
    // Lower edges of the bins of MinDihedralHistogram (the last bin ends at 90°).
    public static IReadOnlyList<double> HistogramEdges { get; } = [0, 1, 2, 5, 10, 15, 20, 30, 40, 50, 60];
    public static IReadOnlyList<double> DihedralThresholds { get; } = [1, 5, 10];
    public static IReadOnlyList<double> RadiusRatioThresholds { get; } = [0.05, 0.1, 0.2];

    public required int Elements { get; init; }
    public required int Nodes { get; init; }
    public required int ReorderedElements { get; init; }
    public required int EmptySubCells { get; init; }

    public required double MinDihedralDegrees { get; init; }
    public required double MinRadiusRatio { get; init; }

    // Element counts with the smallest dihedral angle (radius ratio) below each threshold.
    public required IReadOnlyList<int> DihedralBelow { get; init; }
    public required IReadOnlyList<int> RadiusRatioBelow { get; init; }

    // Elements with a dihedral angle below 5° in lamellae and in the matrix (gaps).
    public required int LamellaElementsBelow5Degrees { get; init; }
    public required int MatrixElementsBelow5Degrees { get; init; }

    public required IReadOnlyList<int> MinDihedralHistogram { get; init; }

    public required double ShortestEdge { get; init; }
    public required double LongestEdge { get; init; }

    public required double MeshVolume { get; init; }
    public required double MaxSubCellVolumeError { get; init; }
    public required double MaxRelativeSubCellVolumeError { get; init; }

    public required IReadOnlyList<SubCellMeshStats> SubCells { get; init; }
}

public static class MeshQuality
{
    public static MeshReport Measure(TetMesh mesh, NestedGeometry geometry, IReadOnlyList<double> exactSubCellVolumes)
    {
        int subCellCount = geometry.SubCells.Count;
        var count = new int[subCellCount];
        var volume = new double[subCellCount];
        var minAngle = new double[subCellCount];
        Array.Fill(minAngle, double.PositiveInfinity);

        var dihedralBelow = new int[MeshReport.DihedralThresholds.Count];
        var ratioBelow = new int[MeshReport.RadiusRatioThresholds.Count];
        var histogram = new int[MeshReport.HistogramEdges.Count];
        double minDihedral = double.PositiveInfinity, minRatio = double.PositiveInfinity;
        double shortest = double.PositiveInfinity, longest = 0;
        int lamellaBad = 0, matrixBad = 0;

        for (int e = 0; e < mesh.Elements.Count; e++)
        {
            var (a, b, c, d) = mesh.Corners(e);
            int s = mesh.SubCells[e];
            double angle = TetQuality.MinDihedralDegrees(a, b, c, d);
            double ratio = TetQuality.RadiusRatio(a, b, c, d);
            count[s]++;
            volume[s] += TetQuality.SignedVolume(a, b, c, d);
            minAngle[s] = Math.Min(minAngle[s], angle);
            minDihedral = Math.Min(minDihedral, angle);
            minRatio = Math.Min(minRatio, ratio);
            for (int k = 0; k < dihedralBelow.Length; k++)
                if (angle < MeshReport.DihedralThresholds[k]) dihedralBelow[k]++;
            for (int k = 0; k < ratioBelow.Length; k++)
                if (ratio < MeshReport.RadiusRatioThresholds[k]) ratioBelow[k]++;
            int bin = histogram.Length - 1;
            while (bin > 0 && angle < MeshReport.HistogramEdges[bin]) bin--;
            histogram[bin]++;
            if (angle < 5)
            {
                if (geometry.SubCells[s].IsLamella) lamellaBad++;
                else matrixBad++;
            }
            foreach (var (p, q) in new[] { (a, b), (a, c), (a, d), (b, c), (b, d), (c, d) })
            {
                double length = (p - q).Length;
                shortest = Math.Min(shortest, length);
                longest = Math.Max(longest, length);
            }
        }

        double maxError = 0, maxRelative = 0;
        for (int s = 0; s < subCellCount; s++)
        {
            double error = Math.Abs(volume[s] - exactSubCellVolumes[s]);
            maxError = Math.Max(maxError, error);
            if (exactSubCellVolumes[s] > 0) maxRelative = Math.Max(maxRelative, error / exactSubCellVolumes[s]);
        }

        return new MeshReport
        {
            Elements = mesh.Elements.Count,
            Nodes = mesh.Nodes.Count,
            ReorderedElements = mesh.ReorderedElements,
            EmptySubCells = count.Count(n => n == 0),
            MinDihedralDegrees = minDihedral,
            MinRadiusRatio = minRatio,
            DihedralBelow = dihedralBelow,
            RadiusRatioBelow = ratioBelow,
            LamellaElementsBelow5Degrees = lamellaBad,
            MatrixElementsBelow5Degrees = matrixBad,
            MinDihedralHistogram = histogram,
            ShortestEdge = shortest,
            LongestEdge = longest,
            MeshVolume = volume.Sum(),
            MaxSubCellVolumeError = maxError,
            MaxRelativeSubCellVolumeError = maxRelative,
            SubCells = Enumerable.Range(0, subCellCount)
                .Select(s => new SubCellMeshStats(count[s], volume[s], minAngle[s])).ToList(),
        };
    }
}
