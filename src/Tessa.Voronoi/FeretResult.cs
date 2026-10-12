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
        RoundRows(VolumeFunctions));

    private static double[] Round(double[] values) => values.Select(LegacyText.Round).ToArray();

    // Rounding is a pure function of each value, so the rows are rounded in parallel.
    private static double[][]? RoundRows(double[][]? rows)
    {
        if (rows is null) return null;
        var rounded = new double[rows.Length][];
        Parallel.For(0, rows.Length, i => rounded[i] = Round(rows[i]));
        return rounded;
    }
}
