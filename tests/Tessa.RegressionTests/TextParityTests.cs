using Tessa.RegressionTests.Support;

namespace Tessa.RegressionTests;

// The tolerance used off the reference platform: one unit in the last printed digit, or
// 1e-14 relative at full precision; words must match.
public class TextParityTests
{
    [Theory]
    [InlineData("0.58553", "0.58554", true)]           // last digit flipped by rounding
    [InlineData("0.58553", "0.58555", false)]          // two units: a real difference
    [InlineData("1.088304605783961", "1.0883046057839607", true)] // one ulp
    [InlineData("1.088304605783961", "1.088304605783861", false)] // 1e-13: beyond 1e-14 relative
    [InlineData("-1.02309", "-1.02310", true)]
    [InlineData("1.5e-3", "1.6e-3", true)]
    [InlineData("1.5e-3", "1.7e-3", false)]
    [InlineData("cell", "cell", true)]
    [InlineData("cell", "cel1", false)]
    public void TokensMatchWithinTheLastDigit(string expected, string actual, bool match) =>
        Assert.Equal(match, TextParity.TokensMatch(expected, actual));

    [Theory]
    [InlineData("0.58553", 1e-5)]
    [InlineData("42", 1)]
    [InlineData("1.25e-3", 1e-5)]
    public void LastDigitUnit(string token, double unit) =>
        Assert.Equal(unit, TextParity.LastDigitUnit(token), 15);
}
