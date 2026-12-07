using Tessa.Crystallography;

namespace Tessa.Texture;

// Two neighbouring grains i ~ j (indices into the sample) and the weight w_ij of their pair.
public sealed record InteractionPair(int I, int J, double Weight);

// The pairwise interaction model of Karafiátová et al., "Fitting the grain orientation
// distribution of a polycrystalline material conditioned on a Laguerre tessellation",
// Spatial Statistics 55 (2023) 100747, Eq. (11):
//
//   f(g_1, …, g_n | C) ∝ Π_i f_s(g_i) · exp{θ Σ_{i~j} w_ij inn(g_i, g_j)}
//
// over the pairs of neighbouring cells, with inn the inner product of their Eq. (7)
// (CubicDisorientation.InnerProduct: high for similar orientations, at most 6/5). As written,
// θ > 0 favours similar neighbours and θ < 0 dissimilar ones; θ = 0 is independent marking.
//
// f_s, the single-grain density, is Tessa's independent marking of the texture components
// (∝ exp Σ κ tilt(g; v, u), uniform for κ = 0) — Tessa's choice: the paper fits its own f_s to
// its data. The weights come from the tessellation (InteractionWeights in Tessa.Microstructure).
public sealed record InteractionModel(double Theta, IReadOnlyList<InteractionPair> Pairs)
{
    // The paper found 1 000 sweeps sufficient.
    public int Sweeps { get; init; } = 1000;
}

// The sample after the last sweep, the mean inn over the pairs after every sweep (a trace to
// check convergence; index 0 is the initial independent sample) and the share of accepted
// proposals.
public sealed record InteractionResult(List<double[]> Orientations, double[] MeanInnerProduct, double AcceptanceRate);

public static class InteractionSampler
{
    // Metropolis-within-Gibbs as in the paper (Section 5): starting from an independent sample
    // from f_s, each sweep visits the grains in order; grain i's proposal g' is drawn from f_s
    // and accepted with probability min{1, exp(θ Σ_{j~i} w_ij [inn(g', g_j) − inn(g_i, g_j)])}
    // (f_s cancels, the proposal being independent). Orientations are Bunge Euler angles in
    // radians, as everywhere in Tessa.Texture.
    public static InteractionResult Sample(
        IReadOnlyList<TextureComponent> components, int grains, InteractionModel model, NumpyRandom random,
        IProgress<int>? sweepsDone = null, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(grains);
        ArgumentOutOfRangeException.ThrowIfNegative(model.Sweeps);
        if (!double.IsFinite(model.Theta)) throw new ArgumentException($"θ must be a finite number, got {model.Theta}.");
        var neighbours = new List<(int J, double W)>[grains];
        for (int i = 0; i < grains; i++) neighbours[i] = [];
        foreach (var (i, j, w) in model.Pairs)
        {
            if (i < 0 || j < 0 || i >= grains || j >= grains || i == j)
                throw new ArgumentException($"Pair ({i}, {j}) is not a pair of two of the {grains} grains.");
            if (!double.IsFinite(w)) throw new ArgumentException($"Pair ({i}, {j}) has weight {w}.");
            neighbours[i].Add((j, w));
            neighbours[j].Add((i, w));
        }

        var euler = OrientationSampler.PreferentialSample(components, grains, random);
        var g = euler.Select(OrientationSampler.EulerToMatrix).ToArray();
        var trace = new double[model.Sweeps + 1];
        trace[0] = MeanInnerProduct(g, model.Pairs);
        long proposed = 0, accepted = 0;

        for (int sweep = 1; sweep <= model.Sweeps; sweep++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int i = 0; i < grains; i++)
            {
                var candidate = OrientationSampler.PreferentialSample(components, 1, random)[0];
                var gc = OrientationSampler.EulerToMatrix(candidate);
                double delta = 0;
                foreach (var (j, w) in neighbours[i])
                    delta += w * (CubicDisorientation.InnerProduct(gc, g[j]) - CubicDisorientation.InnerProduct(g[i], g[j]));
                double log = model.Theta * delta;
                proposed++;
                if (log >= 0 || random.NextDouble() < Math.Exp(log))
                {
                    euler[i] = candidate;
                    g[i] = gc;
                    accepted++;
                }
            }
            trace[sweep] = MeanInnerProduct(g, model.Pairs);
            sweepsDone?.Report(sweep);
        }
        return new InteractionResult(euler, trace, proposed == 0 ? 1 : (double)accepted / proposed);
    }

    private static double MeanInnerProduct(double[][,] g, IReadOnlyList<InteractionPair> pairs) =>
        pairs.Count == 0 ? 0 : pairs.Average(p => CubicDisorientation.InnerProduct(g[p.I], g[p.J]));
}
