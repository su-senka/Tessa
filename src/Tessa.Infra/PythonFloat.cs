using System.Globalization;
using System.Text;

namespace Tessa.Infra;

// Formats a double exactly like Python's repr()/str() (and NumPy's float64 str): the
// shortest digits that round-trip, positional notation for 1e-4 <= |x| < 1e16 with at
// least one digit after the point ("1.0", "0.0001"), otherwise scientific ("1e-05",
// "1.5e+16"). The original code wrote all Neper input files this way.
public static class PythonFloat
{
    public static string Repr(double value)
    {
        if (double.IsNaN(value)) return "nan";
        if (double.IsPositiveInfinity(value)) return "inf";
        if (double.IsNegativeInfinity(value)) return "-inf";

        // .NET's "R" gives the same shortest round-trip digits; only the layout differs.
        var (negative, digits, decimalPoint) = Decompose(value.ToString("R", CultureInfo.InvariantCulture));

        var sb = new StringBuilder();
        if (negative) sb.Append('-');

        if (decimalPoint > -4 && decimalPoint <= 16)
        {
            if (decimalPoint <= 0)
                sb.Append("0.").Append('0', -decimalPoint).Append(digits);
            else if (decimalPoint >= digits.Length)
                sb.Append(digits).Append('0', decimalPoint - digits.Length).Append(".0");
            else
                sb.Append(digits, 0, decimalPoint).Append('.').Append(digits, decimalPoint, digits.Length - decimalPoint);
        }
        else
        {
            sb.Append(digits[0]);
            if (digits.Length > 1) sb.Append('.').Append(digits, 1, digits.Length - 1);
            int exponent = decimalPoint - 1;
            sb.Append('e').Append(exponent < 0 ? '-' : '+').Append(Math.Abs(exponent).ToString("00", CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    // Splits a round-trip string into its significant digits (no leading/trailing zeros,
    // "0" for zero) and the position of the decimal point: value = 0.DIGITS × 10^point.
    private static (bool Negative, string Digits, int DecimalPoint) Decompose(string text)
    {
        bool negative = text.StartsWith('-');
        if (negative) text = text[1..];

        int exponent = 0;
        int e = text.IndexOfAny(['E', 'e']);
        if (e >= 0)
        {
            exponent = int.Parse(text[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            text = text[..e];
        }

        int dot = text.IndexOf('.');
        string intPart = dot < 0 ? text : text[..dot];
        string fracPart = dot < 0 ? "" : text[(dot + 1)..];
        string all = intPart + fracPart;
        int point = intPart.Length + exponent;

        int leading = 0;
        while (leading < all.Length - 1 && all[leading] == '0') leading++;
        all = all[leading..];
        point -= leading;
        all = all.TrimEnd('0');
        if (all.Length == 0) return (negative, "0", 1);
        return (negative, all, point);
    }
}
