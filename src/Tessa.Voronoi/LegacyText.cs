using System.Globalization;
using System.Text;

namespace Tessa.Voronoi;

// Reproduces how the former Feret command-line tool wrote numbers: C++ ostream defaults,
// i.e. printf("%g") with 6 significant digits ("0.801984", "3.24776e-06"). The model read
// those files back, so every Feret value it used was rounded to 6 significant digits.
// Rounding through the same text keeps simulation results identical.
public static class LegacyText
{
    // .NET's "G6" matches %g's digits and exponent width; only the 'E' differs.
    public static string Format(double value) =>
        value.ToString("G6", CultureInfo.InvariantCulture).Replace('E', 'e');

    public static double Round(double value) =>
        double.Parse(Format(value), NumberStyles.Float, CultureInfo.InvariantCulture);

    // Byte-for-byte the former tool's `feret` file: "a b\n" per cell.
    public static string FormatIntervals(FeretResult result)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < result.Count; i++)
            sb.Append(Format(result.A[i])).Append(' ').Append(Format(result.B[i])).Append('\n');
        return sb.ToString();
    }

    // Byte-for-byte the former tool's `volume_function` file: "v0 v1 … vN \n" per cell.
    public static string FormatVolumeFunctions(FeretResult result)
    {
        var rows = result.VolumeFunctions
            ?? throw new ArgumentException("The result has no volume functions.", nameof(result));
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            foreach (var value in row)
                sb.Append(Format(value)).Append(' ');
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
