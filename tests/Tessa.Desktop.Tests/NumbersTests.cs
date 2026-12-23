using Tessa.Desktop.Services;

namespace Tessa.Desktop.Tests;

public sealed class NumbersTests
{
    [Theory]
    [InlineData(-0.000123456, "0.00#", "-1.2e-4")]
    [InlineData(0.2, "0.00#", "0.20")]
    [InlineData(-0.0, "0.##", "0")]
    [InlineData(-123456.789, "0.##", "-123456.79")]
    [InlineData(0.0004, "0.###", "4e-4")]
    public void FixedNeverShowsMinusZero(double value, string format, string expected) =>
        Assert.Equal(expected, Numbers.Fixed(value, format));

    [Theory]
    [InlineData(125, "125")]
    [InlineData(1234, "1234")]
    [InlineData(2147483647, "2\u202F147\u202F483\u202F647")]
    public void CountsGroupFromFiveDigits(long value, string expected) => Assert.Equal(expected, Numbers.Count(value));

    [Theory]
    [InlineData(0.6, "0.6 s")]
    [InlineData(245, "4 min 05 s")]
    [InlineData(11220, "3 h 07 min")]
    [InlineData(98765432.1, "1143 d 02 h")]
    public void DurationsReadAtAGlance(double seconds, string expected) => Assert.Equal(expected, Numbers.Duration(seconds));
}
