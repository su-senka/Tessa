namespace Tessa.Crystallography;

// Tests of independent and conditionally independent marking of a tessellation by crystal
// orientations (Pawlas, Karafiátová & Heller, Spatial Statistics 39 (2020) 100469).
//
// For neighbouring cells i ~ j with disorientation δ_ij and weight w_ij:
//   Δ̄ = Σ w δ / Σ w                       weighted mean disorientation (Eq. 1)
//   F̄(β) = Σ w 1{δ ≤ β} / Σ w            weighted disorientation distribution (Eq. 2),
//                                           on 51 equally spaced β in [0, δ_max]
// with the weights binary (w = 1), volume ratio (w = min(|Ξ_i|/|Ξ_j|, |Ξ_j|/|Ξ_i|)) or face
// area (w = √|Ξ_i ∩ Ξ_j|). The null model keeps the tessellation and permutes the
// orientations: among all cells (independent marking, Section 3.1) or within k groups of
// almost equal size formed by cell volume (random labelling restricted to k groups, Section
// 3.2). With s permutations:
//   avg  two-sided Monte Carlo test of Δ̄: p = min(1, 2 (1 + min(#{T* ≤ T}, #{T* ≥ T})) / (s + 1))
//   erl  global envelope test of F̄ with the extreme rank length ordering (Myllymäki et al.,
//        J. R. Stat. Soc. B 79 (2017)), pointwise ranks with ties given the maximum rank,
//        p = #{i: R_i ⪯ R_1} / (s + 1), R_1 the observed function's ranks (Section 3.1).
public static class MarkingTests
{
    public enum Weight { Binary, VolumeRatio, FaceArea }

    public const int GridPoints = 51;

    public sealed record Pair(int I, int J, double FaceArea);

    public sealed record Result(
        Weight Weight, int Groups, int Permutations,
        double MeanDisorientation, double NullMean, double NullSd, double AvgPValue, double ErlPValue,
        double[] Distribution, // observed F̄ on the grid
        double[] NullDistribution, // mean of the permuted F̄
        double[] EnvelopeLower, double[] EnvelopeUpper); // 95 % global ERL envelope of the permuted F̄

    // Grid of β (degrees) on which F̄ is evaluated.
    public static double[] Grid { get; } =
        Enumerable.Range(0, GridPoints).Select(k => CubicDisorientation.MaxDegrees * k / (GridPoints - 1)).ToArray();

    // orientations: per cell (sample → crystal matrices); volumes: per cell; pairs: neighbours.
    // groups = 1 tests independent marking, k > 1 random labelling restricted to k volume groups.
    public static IReadOnlyList<Result> Run(
        IReadOnlyList<double[,]> orientations, IReadOnlyList<double> volumes, IReadOnlyList<Pair> pairs,
        int permutations, int seed, int groups = 1)
    {
        int n = orientations.Count;
        if (groups < 1 || groups > n) throw new ArgumentOutOfRangeException(nameof(groups));
        var weights = Enum.GetValues<Weight>().Select(w => pairs.Select(p => w switch
        {
            Weight.Binary => 1.0,
            Weight.VolumeRatio => Math.Min(volumes[p.I] / volumes[p.J], volumes[p.J] / volumes[p.I]),
            _ => Math.Sqrt(p.FaceArea),
        }).ToArray()).ToArray();

        // The groups: cells ordered by volume, split into k runs of ⌊n/k⌋ or ⌈n/k⌉ cells.
        var byVolume = Enumerable.Range(0, n).OrderBy(i => volumes[i]).ThenBy(i => i).ToArray();
        var members = Enumerable.Range(0, groups)
            .Select(g => byVolume[(int)((long)g * n / groups)..(int)((long)(g + 1) * n / groups)])
            .ToArray();

        var random = new Random(seed);
        var labels = Enumerable.Range(0, n).ToArray();
        // Statistics per weight: [0] observed, [1..s] permutations.
        var means = weights.Select(_ => new double[permutations + 1]).ToArray();
        var functions = weights.Select(_ => new double[permutations + 1][]).ToArray();
        var angles = new double[pairs.Count];
        for (int k = 0; k <= permutations; k++)
        {
            if (k > 0)
            {
                // Permute the orientations within each group.
                foreach (var group in members)
                {
                    var values = group.Select(i => labels[i]).ToArray();
                    random.Shuffle(values);
                    for (int m = 0; m < group.Length; m++) labels[group[m]] = values[m];
                }
            }
            for (int p = 0; p < pairs.Count; p++)
                angles[p] = CubicDisorientation.Angle(orientations[labels[pairs[p].I]], orientations[labels[pairs[p].J]]) * 180 / Math.PI;
            for (int w = 0; w < weights.Length; w++)
                (means[w][k], functions[w][k]) = Statistics(angles, weights[w]);
        }

        return Enumerable.Range(0, weights.Length).Select(w =>
        {
            var t = means[w];
            var nulls = t[1..];
            double mean = nulls.Length > 0 ? nulls.Average() : double.NaN;
            double sd = nulls.Length > 1 ? Math.Sqrt(nulls.Sum(v => (v - mean) * (v - mean)) / (nulls.Length - 1)) : double.NaN;
            int below = nulls.Count(v => v <= t[0]), above = nulls.Count(v => v >= t[0]);
            double avg = Math.Min(1, 2 * (1.0 + Math.Min(below, above)) / (1.0 + nulls.Length));
            var (nullMean, lower, upper) = Envelope(functions[w], 0.05);
            return new Result((Weight)w, groups, permutations, t[0], mean, sd, avg, ErlPValue(functions[w]), functions[w][0],
                nullMean, lower, upper);
        }).ToList();
    }

    internal static (double Mean, double[] Distribution) Statistics(double[] angles, double[] weights)
    {
        double total = 0, sum = 0;
        var mass = new double[GridPoints];
        double step = CubicDisorientation.MaxDegrees / (GridPoints - 1);
        for (int p = 0; p < angles.Length; p++)
        {
            total += weights[p];
            sum += weights[p] * angles[p];
            // 1{δ ≤ β_m} holds from the first grid point m with β_m ≥ δ.
            int first = (int)Math.Ceiling(angles[p] / step - 1e-12);
            if (first < GridPoints) mass[Math.Max(first, 0)] += weights[p];
        }
        var f = new double[GridPoints];
        double cumulative = 0;
        for (int m = 0; m < GridPoints; m++)
        {
            cumulative += mass[m];
            f[m] = total > 0 ? cumulative / total : double.NaN;
        }
        // Angles above the last grid point (rounding at δ_max) still count at δ_max.
        if (total > 0) f[^1] = 1;
        return (total > 0 ? sum / total : double.NaN, f);
    }

    // p-value of the extreme rank length envelope test; functions[0] is the observed one.
    internal static double ErlPValue(double[][] functions)
    {
        var ranks = SortedRanks(functions);
        int extreme = 0;
        for (int i = 0; i < ranks.Length; i++)
            if (Compare(ranks[i], ranks[0]) <= 0) extreme++;
        return (double)extreme / ranks.Length;
    }

    // The pointwise mean of the permuted functions (functions[1..]) and their 100(1 − α) %
    // global envelope for the ERL measure (Myllymäki et al. 2017, Section 3): the threshold
    // e_α is the least extreme ERL value with #{i: e_i more extreme than e_α} ≤ α (s + 1),
    // and the envelope spans the permuted functions not more extreme than e_α.
    internal static (double[] Mean, double[] Lower, double[] Upper) Envelope(double[][] functions, double alpha)
    {
        int count = functions.Length, points = functions[0].Length;
        var mean = new double[points];
        for (int i = 1; i < count; i++)
            for (int r = 0; r < points; r++) mean[r] += functions[i][r] / (count - 1);
        var ranks = SortedRanks(functions);
        var order = Enumerable.Range(0, count).ToArray();
        Array.Sort(order, (a, b) => Compare(ranks[a], ranks[b])); // most extreme first
        double limit = alpha * count;
        int threshold = 0; // index in `order` of e_α
        for (int j = 0; j < count; j++)
        {
            if (j > 0 && Compare(ranks[order[j]], ranks[order[j - 1]]) == 0) continue; // ties: first index
            if (j <= limit) threshold = j; else break;
        }
        var lower = Enumerable.Repeat(double.PositiveInfinity, points).ToArray();
        var upper = Enumerable.Repeat(double.NegativeInfinity, points).ToArray();
        for (int j = threshold; j < count; j++)
        {
            int i = order[j];
            if (i == 0) continue;
            for (int r = 0; r < points; r++)
            {
                lower[r] = Math.Min(lower[r], functions[i][r]);
                upper[r] = Math.Max(upper[r], functions[i][r]);
            }
        }
        return (mean, lower, upper);
    }

    // Per function, its pointwise ranks (ties get the maximum rank; the rank of a value is the
    // smaller of #{≤} and #{≥}), sorted ascending: the extreme rank length vector.
    private static int[][] SortedRanks(double[][] functions)
    {
        int count = functions.Length, points = functions[0].Length;
        var ranks = new int[count][];
        for (int i = 0; i < count; i++) ranks[i] = new int[points];
        var column = new double[count];
        for (int r = 0; r < points; r++)
        {
            for (int i = 0; i < count; i++) column[i] = functions[i][r];
            var sorted = (double[])column.Clone();
            Array.Sort(sorted);
            for (int i = 0; i < count; i++)
            {
                int atMost = UpperBound(sorted, column[i]);
                int atLeast = count - LowerBound(sorted, column[i]);
                ranks[i][r] = Math.Min(atMost, atLeast);
            }
        }
        foreach (var rank in ranks) Array.Sort(rank);
        return ranks;
    }

    // Lexicographic comparison of sorted rank vectors: smaller is more extreme.
    private static int Compare(int[] a, int[] b)
    {
        for (int k = 0; k < a.Length; k++)
            if (a[k] != b[k]) return a[k].CompareTo(b[k]);
        return 0;
    }

    private static int LowerBound(double[] sorted, double value)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (sorted[mid] < value) lo = mid + 1; else hi = mid;
        }
        return lo;
    }

    private static int UpperBound(double[] sorted, double value)
    {
        int lo = 0, hi = sorted.Length;
        while (lo < hi)
        {
            int mid = (lo + hi) >>> 1;
            if (sorted[mid] <= value) lo = mid + 1; else hi = mid;
        }
        return lo;
    }
}
