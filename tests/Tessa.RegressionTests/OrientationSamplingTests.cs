using System.Globalization;
using Tessa.RegressionTests.Support;
using Tessa.Texture;

namespace Tessa.RegressionTests;

// The orientation sampler (port of utils/osamp.py). Fixtures/texture/*.ori were written by
// the original osamp.main() (NumPy seeded with 42 on import) for the synthetic neighbour
// matrix M60. Sampled orientations must match byte for byte. The moving average agrees to
// within 1e-14: NumPy normalises the quaternions with np.linalg.norm, whose BLAS dot sums
// the four squares in a platform-specific order; the port sums them left to right.
public class OrientationSamplingTests
{
    private static readonly int[,] M60 = OrientationSampling.ReadNeighborMatrix(RepoPaths.Fixture("texture", "M60"));

    private static string Expected(string name) => File.ReadAllText(RepoPaths.Fixture("texture", name + ".ori"));

    [Fact]
    public void NumpyRandomMatchesNumpyLegacyStream()
    {
        // np.random.RandomState(42).random_sample(4) and RandomState(0).random_sample(2)
        var r = new NumpyRandom(42);
        Assert.Equal(0.3745401188473625, r.NextDouble());
        Assert.Equal(0.9507143064099162, r.NextDouble());
        Assert.Equal(0.7319939418114051, r.NextDouble());
        Assert.Equal(0.5986584841970366, r.NextDouble());
        Assert.Equal(0.5488135039273248, new NumpyRandom(0).NextDouble());
    }

    public static TheoryData<string, TextureComponent[]> Samples() => new()
    {
        { "uniform", [new(0, [0, 0, 1], [1, 1, 1])] },
        { "k20", [new(20, [0, 0, 1], [1, 1, 1])] },
        { "two", [new(20, [0, 0, 1], [1, 1, 1]), new(10, [1, 0, 0], [1, 1, 0])] },
    };

    [Theory]
    [MemberData(nameof(Samples))]
    public void PreferentialSampleMatchesOriginalByteForByte(string name, TextureComponent[] components)
    {
        var sample = OrientationSampling.Run(new SamplingRequest { Components = components, Neighbors = M60 });
        TextParity.AssertMatches(Expected(name), OrientationSampling.Format(sample), $"texture/{name}.ori");
    }

    [Fact]
    public void MovingAverageOfTexturedSampleMatchesOriginal()
    {
        var sample = OrientationSampling.Run(new SamplingRequest
        {
            Components = [new(10, [0, 0, 1], [1, 1, 1])],
            Neighbors = M60,
            MovingAverage = true,
        });
        AssertClose(Expected("ma_k10"), sample);
    }

    [Fact]
    public void MovingAverageOfGivenSampleMatchesOriginal()
    {
        var input = OrientationSampling.ReadSample(RepoPaths.Fixture("texture", "uniform.ori"));
        var sample = OrientationSampling.Run(new SamplingRequest
        {
            Neighbors = M60,
            MovingAverage = true,
            InputSample = input,
        });
        AssertClose(Expected("ma_file"), sample);
    }

    [Theory]
    [InlineData(7.0, 6.283185307179586, 0.7168146928204138)]
    [InlineData(-1.0, 6.283185307179586, 5.283185307179586)]
    [InlineData(0.0, 6.283185307179586, 0.0)]
    public void NumpyRemainderUsesFlooredModulo(double a, double b, double expected) =>
        Assert.Equal(expected, OrientationSampler.NumpyRemainder(a, b), 15);

    private static void AssertClose(string expectedText, List<double[]> actual)
    {
        var expected = expectedText.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray())
            .ToList();
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        for (int k = 0; k < 3; k++)
            Assert.True(Math.Abs(expected[i][k] - actual[i][k]) <= 1e-14,
                $"orientation {i}[{k}]: expected {expected[i][k]:R}, actual {actual[i][k]:R}");
    }
}
