using Tessa.Crystallography;
using Tessa.Infra;
using Tessa.Microstructure;
using Tessa.Texture;
using Tessa.Voronoi;

namespace Tessa.UnitTests;

// The pairwise interaction model of Karafiátová et al. (2023): pair weights from the clipped
// tessellation and the Metropolis-within-Gibbs sampler.
public class InteractionModelTests
{
    private static readonly TextureComponent[] Uniform = [new(0, [0, 0, 1], [1, 1, 1])];

    // Two cells splitting the cube at x = split: one pair, weights in closed form.
    [Theory]
    [InlineData(0.5, 1.0, 1.0 / 4.0)]
    [InlineData(0.4, 0.4 / 0.6, 1.0 / 3.6)] // surfaces 2 + 4·0.4 = 3.6 and 2 + 4·0.6 = 4.4
    public void WeightsOfTwoHalves(double split, double w1, double w2)
    {
        var cells = CellPolyhedra.Compute([[split - 0.2, 0.5, 0.5], [split + 0.2, 0.5, 0.5]], [0.0, 0.0]);
        var unit = Assert.Single(InteractionWeights.Compute(cells, InteractionWeighting.Unit));
        Assert.Equal((0, 1, 1.0), (unit.I, unit.J, unit.Weight));
        Assert.Equal(w1, Assert.Single(InteractionWeights.Compute(cells, InteractionWeighting.VolumeRatio)).Weight, 10);
        Assert.Equal(w2, Assert.Single(InteractionWeights.Compute(cells, InteractionWeighting.SharedArea)).Weight, 10);
    }

    // A 3 × 3 × 3 lattice of equal cubes: 54 face pairs, each face 1/9 of a surface of 6/9.
    [Fact]
    public void WeightsOfALattice()
    {
        var generators = new List<IReadOnlyList<double>>();
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                for (int k = 0; k < 3; k++)
                    generators.Add([(i + 0.5) / 3, (j + 0.5) / 3, (k + 0.5) / 3]);
        var cells = CellPolyhedra.Compute(generators, new double[27]);
        var pairs = InteractionWeights.Compute(cells, InteractionWeighting.SharedArea);
        Assert.Equal(54, pairs.Count);
        Assert.All(pairs, p => Assert.True(p.I < p.J));
        Assert.All(pairs, p => Assert.Equal(1.0 / 6.0, p.Weight, 10));
        Assert.All(InteractionWeights.Compute(cells, InteractionWeighting.VolumeRatio), p => Assert.Equal(1.0, p.Weight, 10));
        Assert.Equal(InteractionWeighting.SharedArea, InteractionWeights.Parse("w2"));
        Assert.Equal("w1", InteractionWeights.Name(InteractionWeights.Parse("volume")));
        Assert.Throws<ArgumentException>(() => InteractionWeights.Parse("w3"));
    }

    // Two grains and one pair under a uniform f_s: E_θ[inn] = E₀[inn e^{θ inn}] / E₀[e^{θ inn}]
    // over independent uniform pairs. The sampler's long-run mean must match it.
    [Theory]
    [InlineData(3.0)]
    [InlineData(-3.0)]
    public void TwoGrainsMatchTheExactExpectation(double theta)
    {
        var random = new Random(7);
        double num = 0, den = 0;
        for (int k = 0; k < 400_000; k++)
        {
            double inn = CubicDisorientation.InnerProduct(CubicDisorientation.RandomRotation(random), CubicDisorientation.RandomRotation(random));
            double e = Math.Exp(theta * inn);
            num += inn * e;
            den += e;
        }
        double exact = num / den;

        var model = new InteractionModel(theta, [new InteractionPair(0, 1, 1)]) { Sweeps = 80_000 };
        var result = InteractionSampler.Sample(Uniform, 2, model, new NumpyRandom(11));
        double mcmc = result.MeanInnerProduct.Skip(1000).Average();
        Assert.True(Math.Abs(mcmc - exact) < 0.015, $"θ = {theta}: sampler {mcmc:0.0000}, exact {exact:0.0000}");
        Assert.True(theta > 0 ? exact > 0.1 : exact < -0.05); // the sign of θ as in Eq. (11)
        Assert.InRange(result.AcceptanceRate, 0.05, 0.99);
    }

    [Fact]
    public void ZeroThetaIsIndependentMarking()
    {
        var pairs = Enumerable.Range(0, 49).Select(i => new InteractionPair(i, i + 1, 1)).ToList();
        var result = InteractionSampler.Sample(Uniform, 50, new InteractionModel(0, pairs) { Sweeps = 200 }, new NumpyRandom(3));
        Assert.Equal(1, result.AcceptanceRate);
        Assert.Equal(50, result.Orientations.Count);
        Assert.Equal(201, result.MeanInnerProduct.Length);
        Assert.InRange(result.MeanInnerProduct.Skip(1).Average(), -0.03, 0.03); // inn has mean 0 for independent uniform pairs

        Assert.Throws<ArgumentException>(() => InteractionSampler.Sample(Uniform, 2, new InteractionModel(1, [new(0, 2, 1)]), new NumpyRandom(1)));
        Assert.Throws<ArgumentException>(() => InteractionSampler.Sample(Uniform, 2, new InteractionModel(1, [new(1, 1, 1)]), new NumpyRandom(1)));
        Assert.Throws<ArgumentException>(() => InteractionSampler.Sample(Uniform, 2, new InteractionModel(double.NaN, []), new NumpyRandom(1)));
    }
}
