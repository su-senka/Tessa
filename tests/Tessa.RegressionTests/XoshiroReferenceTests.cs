using Tessa.Infra;
using Tessa.Solver;

namespace Tessa.RegressionTests;

// Pins the RNG to the canonical algorithm, independently of any port: the expected
// values were produced by Vigna's public-domain reference C code (xoshiro256starstar.c,
// state seeded with four consecutive splitmix64 outputs), compiled with clang.
public class XoshiroReferenceTests
{
    public static TheoryData<int, ulong[]> ReferenceStreams() => new()
    {
        { 0, [11091344671253066420UL, 13793997310169335082UL, 1900383378846508768UL,
              7684712102626143532UL, 13521403990117723737UL, 18442103541295991498UL] },
        { 1, [12966619160104079557UL, 9600361134598540522UL, 10590380919521690900UL,
              7218738570589545383UL, 12860671823995680371UL, 2648436617965840162UL] },
        { 42, [1546998764402558742UL, 6990951692964543102UL, 12544586762248559009UL,
               17057574109182124193UL, 18295552978065317476UL, 14199186830065750584UL] },
        { int.MaxValue, [4863198673759239759UL, 10175751892565070898UL, 4584245483025814801UL,
                         11864318632724438383UL, 12702304611426546452UL, 3136538893423863598UL] },
    };

    [Theory]
    [MemberData(nameof(ReferenceStreams))]
    public void NextUInt64MatchesReferenceImplementation(int seed, ulong[] expected)
    {
        var rng = new Xoshiro256StarStar(seed);
        var actual = Enumerable.Range(0, expected.Length).Select(_ => rng.NextUInt64()).ToArray();
        Assert.Equal(expected, actual);
    }

    // Reference: seed 42, three draws, jump(), three draws, jump(), three draws.
    [Fact]
    public void JumpMatchesReferenceImplementation()
    {
        var rng = new Xoshiro256StarStar(42);
        ulong[] Draw() => [rng.NextUInt64(), rng.NextUInt64(), rng.NextUInt64()];

        Assert.Equal([1546998764402558742UL, 6990951692964543102UL, 12544586762248559009UL], Draw());
        rng.Jump();
        Assert.Equal([262834286681399601UL, 8590228844810902155UL, 2210021617906878354UL], Draw());
        rng.Jump();
        Assert.Equal([13123924139551986018UL, 7992892484797610731UL, 6098355016714902936UL], Draw());
    }

    [Fact]
    public void CloneContinuesTheSameStreamIndependently()
    {
        var rng = new Xoshiro256StarStar(7);
        rng.NextUInt64();
        var copy = rng.Clone();
        Assert.Equal(rng.NextUInt64(), copy.NextUInt64());
        copy.NextUInt64();
        Assert.NotEqual(rng.NextUInt64(), copy.NextUInt64());
    }

    [Fact]
    public void NextDoubleUsesTop53Bits()
    {
        var rng = new Xoshiro256StarStar(42);
        Assert.Equal((1546998764402558742UL >> 11) * (1.0 / (1UL << 53)), rng.NextDouble());
    }

    [Fact]
    public void NextIntUsesModuloReduction()
    {
        // Modulo reduction (slightly biased) is part of the reference behaviour: the
        // legacy Python port draws integers the same way.
        var rng = new Xoshiro256StarStar(42);
        Assert.Equal(1 + (int)(1546998764402558742UL % 3UL), rng.Next(1, 4));
    }
}
