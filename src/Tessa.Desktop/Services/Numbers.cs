using System.Globalization;

namespace Tessa.Desktop.Services;

// Numbers as the interface shows them (decimal point in every language, as in configs and CSV).
public static class Numbers
{
    // A narrow no-break space groups the digits of large counts (SI style: 12 345 678).
    private const string Group = "\u202F";

    // value in format, but never "-0" or "0.00" for a value that isn't zero: those switch to
    // two significant digits in scientific notation (-1.2e-4).
    public static string Fixed(double value, string format)
    {
        if (value == 0 || double.IsNaN(value) || double.IsInfinity(value))
            return (value == 0 ? 0.0 : value).ToString(format, CultureInfo.InvariantCulture);
        var text = value.ToString(format, CultureInfo.InvariantCulture);
        bool roundsToZero = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var shown) && shown == 0;
        return roundsToZero ? value.ToString("0.#e+0", CultureInfo.InvariantCulture) : text;
    }

    public static string Count(long value)
    {
        var text = Math.Abs(value).ToString(CultureInfo.InvariantCulture);
        if (text.Length > 4)
            for (int i = text.Length - 3; i > 0; i -= 3) text = text.Insert(i, Group);
        return value < 0 ? "−" + text : text;
    }

    // 12.3 s, 4 min 05 s, 3 h 07 min, 2 d 04 h.
    public static string Duration(double seconds)
    {
        var inv = CultureInfo.InvariantCulture;
        if (seconds < 100) return string.Create(inv, $"{seconds:0.0} s");
        var t = TimeSpan.FromSeconds(Math.Round(seconds));
        if (t.TotalHours < 1) return string.Create(inv, $"{(int)t.TotalMinutes} min {t.Seconds:00} s");
        if (t.TotalDays < 1) return string.Create(inv, $"{(int)t.TotalHours} h {t.Minutes:00} min");
        return string.Create(inv, $"{(int)t.TotalDays} d {t.Hours:00} h");
    }
}
