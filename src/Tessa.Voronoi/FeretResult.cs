namespace Tessa.Voronoi;

// Per-cell Feret interval [A[i], B[i]] along the cell's direction, the exact cell volume,
// and (when computed) the volume function: VolumeFunctions[i][k] is the volume of the part
// of cell i below the cut at A + (B − A)·k / samples, for k = 0..samples.
public sealed record FeretResult(
    double[] A,
    double[] B,
    double[] CellVolumes,
    double[][]? VolumeFunctions)
{
    public int Count => A.Length;

    // The values as the model has always consumed them: written by the former Feret tool
    // with 6 significant digits and parsed back (see LegacyText).
    public FeretResult RoundedToLegacyPrecision() => new(
        Round(A),
        Round(B),
        Round(CellVolumes),
        VolumeFunctions?.Select(Round).ToArray());

    private static double[] Round(double[] values) => values.Select(LegacyText.Round).ToArray();
}
