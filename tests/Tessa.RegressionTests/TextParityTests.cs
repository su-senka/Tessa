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

    // A small component of a unit vector: within 1e-14 of the line's largest value (the CI
    // case: 3e-17 apart, 3.5e-14 relative to the component itself).
    [Fact]
    public void SmallComponentsUseTheLineScale()
    {
        string[] line = ["64", "-0.0007940271632508877", "-0.9211450429807139", "0.38921867801137505"];
        double scale = TextParity.LineScale(line);
        Assert.Equal(64, scale);
        Assert.False(TextParity.TokensMatch("-0.0007940271632508877", "-0.00079402716325086"));
        Assert.True(TextParity.TokensMatch("-0.0007940271632508877", "-0.00079402716325086", 0.92));
        Assert.False(TextParity.TokensMatch("-0.0007940271632508877", "-0.00079402716326086", 0.92)); // 1e-14 apart
    }

    [Theory]
    [InlineData("0.58553", 1e-5)]
    [InlineData("42", 1)]
    [InlineData("1.25e-3", 1e-5)]
    public void LastDigitUnit(string token, double unit) =>
        Assert.Equal(unit, TextParity.LastDigitUnit(token), 15);
}
