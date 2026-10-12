using System.Globalization;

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

    // Byte-for-byte the former tool's `feret` file.
    public static string FormatIntervals(FeretResult result) =>
        FeretText.FormatIntervals(result, Format);

    // Byte-for-byte the former tool's `volume_function` file.
    public static string FormatVolumeFunctions(FeretResult result) =>
        FeretText.FormatVolumeFunctions(result, Format);
}
