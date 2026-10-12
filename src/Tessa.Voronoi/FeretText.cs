using System.Globalization;
using System.Text;

namespace Tessa.Voronoi;

// Text form of Feret results, in the layout of the former Feret tool's files.
public static class FeretText
{
    // Shortest text that parses back to the same double.
    public static string RoundTrip(double value) => value.ToString("R", CultureInfo.InvariantCulture);

    // "a b\n" per cell.
    public static string FormatIntervals(FeretResult result, Func<double, string> format)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < result.Count; i++)
            sb.Append(format(result.A[i])).Append(' ').Append(format(result.B[i])).Append('\n');
        return sb.ToString();
    }

    // "v0 v1 … vN \n" per cell (each value followed by a space, as the tool wrote it).
    public static string FormatVolumeFunctions(FeretResult result, Func<double, string> format)
    {
        var rows = result.VolumeFunctions
            ?? throw new ArgumentException("The result has no volume functions.", nameof(result));
        var sb = new StringBuilder();
        foreach (var row in rows)
        {
            foreach (var value in row)
                sb.Append(format(value)).Append(' ');
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
