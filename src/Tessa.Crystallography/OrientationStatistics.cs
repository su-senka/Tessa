namespace Tessa.Crystallography;

// Statistics of grain orientations on a tessellation: disorientations between neighbouring
// grains against (i) random pairs of the same grains — the texture's own, uncorrelated
// misorientation distribution — and (ii) Mackenzie's distribution for uniform orientations;
// and a random-labelling permutation test of whether neighbours are more alike (or less)
// than the texture alone explains.
//
// The random-labelling test: under the null hypothesis the orientations are exchangeable
// among the grains given the tessellation (independent marking). The observed statistic is
// compared with its values after random permutations of the orientations among the grains;
// p = (1 + #{T* at least as extreme}) / (1 + permutations), two-sided by doubling the
// smaller tail (capped at 1).
public static class OrientationStatistics
{
    public sealed record Test(string Statistic, double Observed, double NullMean, double NullSd, double PValue, int Permutations);

    // Disorientation angles (radians) of the given pairs.
    public static double[] PairAngles(IReadOnlyList<double[,]> g, IReadOnlyList<(int I, int J)> pairs) =>
        pairs.Select(p => CubicDisorientation.Angle(g[p.I], g[p.J])).ToArray();

    // Disorientation angles of random distinct pairs of grains (the uncorrelated distribution).
    public static double[] RandomPairAngles(IReadOnlyList<double[,]> g, int count, int seed)
    {
        if (g.Count < 2) return [];
        var random = new Random(seed);
        var angles = new double[count];
        for (int k = 0; k < count; k++)
        {
            int i = random.Next(g.Count), j = random.Next(g.Count - 1);
            if (j >= i) j++;
            angles[k] = CubicDisorientation.Angle(g[i], g[j]);
        }
        return angles;
    }

    // Mean neighbour disorientation (radians) and mean inner product (Karafiátová et al. 2023,
    // Eq. 7) under random labelling.
    public static IReadOnlyList<Test> RandomLabelling(IReadOnlyList<double[,]> g, IReadOnlyList<(int I, int J)> pairs,
        int permutations, int seed)
    {
        var statistics = new (string Name, Func<double[,], double[,], double> F)[]
        {
            ("mean neighbour disorientation (degrees)", (a, b) => CubicDisorientation.Angle(a, b) * 180 / Math.PI),
            ("mean neighbour inner product inn", CubicDisorientation.InnerProduct),
        };
        var labels = Enumerable.Range(0, g.Count).ToArray();
        double Mean(Func<double[,], double[,], double> f, int[] l) =>
            pairs.Count == 0 ? double.NaN : pairs.Average(p => f(g[l[p.I]], g[l[p.J]]));

        var observed = statistics.Select(s => Mean(s.F, labels)).ToArray();
        var nulls = statistics.Select(_ => new double[permutations]).ToArray();
        var random = new Random(seed);
        var perm = (int[])labels.Clone();
        for (int k = 0; k < permutations; k++)
        {
            random.Shuffle(perm);
            for (int s = 0; s < statistics.Length; s++) nulls[s][k] = Mean(statistics[s].F, perm);
        }
        return statistics.Select((s, i) =>
        {
            var n = nulls[i];
            double mean = n.Length > 0 ? n.Average() : double.NaN;
            double sd = n.Length > 1 ? Math.Sqrt(n.Sum(v => (v - mean) * (v - mean)) / (n.Length - 1)) : double.NaN;
            int below = n.Count(v => v <= observed[i]), above = n.Count(v => v >= observed[i]);
            double p = Math.Min(1, 2 * (1.0 + Math.Min(below, above)) / (1.0 + n.Length));
            return new Test(s.Name, observed[i], mean, sd, p, permutations);
        }).ToList();
    }
}
