using System.Globalization;
using System.Runtime.InteropServices;

namespace Tessa.RegressionTests.Support;

// Comparison of Tessa's text output with the original code's. The references were produced
// on macOS on Apple silicon, where Tessa matches them byte for byte. Other systems' math
// libraries round sin, cos, exp, … differently in the last bit, so there the numbers may
// differ by one unit in their last printed digit (or 1e-14 relative, for numbers printed at
// full precision); everything else must match exactly.
internal static class TextParity
{
    public static readonly bool IsReferencePlatform =
        OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.Arm64;

    private const double RelativeTolerance = 1e-14;

    public static void AssertMatches(string expected, string actual, string label)
    {
        if (IsReferencePlatform)
        {
            Assert.True(expected == actual, $"{label} differs from the original code's output");
            return;
        }
        // Line structure must match; within a line, compare tokens.
        var e = expected.Split('\n');
        var a = actual.Split('\n');
        Assert.True(e.Length == a.Length, $"{label}: {a.Length} lines, the original has {e.Length}");
        for (int i = 0; i < e.Length; i++)
        {
            var et = e[i].Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            var at = a[i].Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            Assert.True(et.Length == at.Length, $"{label}, line {i + 1}: '{a[i]}' vs the original '{e[i]}'");
            for (int k = 0; k < et.Length; k++)
                Assert.True(TokensMatch(et[k], at[k]),
                    $"{label}, line {i + 1}: {at[k]} vs the original {et[k]}");
        }
    }

    internal static bool TokensMatch(string expected, string actual)
    {
        if (expected == actual) return true;
        var inv = CultureInfo.InvariantCulture;
        if (!double.TryParse(expected, NumberStyles.Float, inv, out var x) ||
            !double.TryParse(actual, NumberStyles.Float, inv, out var y))
            return false;
        double allowed = Math.Max(RelativeTolerance * Math.Max(Math.Abs(x), Math.Abs(y)),
            1.000001 * Math.Max(LastDigitUnit(expected), LastDigitUnit(actual)));
        return Math.Abs(x - y) <= allowed;
    }

    // The value of one unit in the last printed digit: 0.58553 → 1e-5, 1.2e-3 → 1e-4, 42 → 1.
    internal static double LastDigitUnit(string token)
    {
        int exponent = 0;
        int e = token.IndexOfAny(['e', 'E']);
        if (e >= 0)
        {
            exponent = int.Parse(token[(e + 1)..], CultureInfo.InvariantCulture);
            token = token[..e];
        }
        int dot = token.IndexOf('.');
        int decimals = dot < 0 ? 0 : token.Length - dot - 1;
        return Math.Pow(10, exponent - decimals);
    }
}
