namespace Tessa.Analysis;

public static class Statistics
{
    // Twinned volume fraction of a set of grains: total lamella volume over total grain
    // volume (VL_from_results in the thesis tables).
    public static double LamellaVolumeFraction(IReadOnlyCollection<CellRecord> cells)
    {
        double lamellae = cells.Sum(c => c.Lamellae.Sum(l => l.Volume));
        double grains = cells.Sum(c => c.Volume);
        return grains == 0 ? double.NaN : lamellae / grains;
    }

    // Mean, sample standard deviation and the confidence interval for the mean from
    // Student's t with n − 1 degrees of freedom: mean ± t(1 − α/2, n − 1)·SD/√n (as in the
    // paper's tables). NaN values are left out; fewer than two values give no SD or interval.
    public static MeanSummary Summarize(IEnumerable<double> values, double confidence = 0.95)
    {
        var x = values.Where(v => !double.IsNaN(v)).ToArray();
        int n = x.Length;
        if (n == 0) return new MeanSummary(0, double.NaN, double.NaN, double.NaN, double.NaN);
        double mean = x.Average();
        if (n == 1) return new MeanSummary(1, mean, double.NaN, double.NaN, double.NaN);
        double sd = Math.Sqrt(x.Sum(v => (v - mean) * (v - mean)) / (n - 1));
        double half = MathNet.Numerics.Distributions.StudentT.InvCDF(0, 1, n - 1, 1 - (1 - confidence) / 2) * sd / Math.Sqrt(n);
        return new MeanSummary(n, mean, sd, mean - half, mean + half);
    }
}

public sealed record MeanSummary(int N, double Mean, double StandardDeviation, double Low, double High);

// Histogram with NumPy's binning rules (np.histogram / plt.hist): `bins` equal-width bins
// over [min, max]; every bin is half-open except the last, which includes max.
public sealed record Histogram(double[] Edges, double[] Counts)
{
    public static Histogram Compute(IReadOnlyList<double> values, int bins, double? min = null, double? max = null,
        bool density = false)
    {
        double lo = min ?? (values.Count > 0 ? values.Min() : 0);
        double hi = max ?? (values.Count > 0 ? values.Max() : 1);
        if (lo == hi) { lo -= 0.5; hi += 0.5; }

        var edges = new double[bins + 1];
        for (int i = 0; i <= bins; i++)
            edges[i] = lo + (hi - lo) * i / bins;

        var counts = new double[bins];
        int inside = 0;
        foreach (double v in values)
        {
            if (v < lo || v > hi || double.IsNaN(v)) continue;
            int bin = v == hi ? bins - 1 : (int)((v - lo) / (hi - lo) * bins);
            // Guard against rounding at the edges, as NumPy does.
            if (bin < bins - 1 && v >= edges[bin + 1]) bin++;
            if (bin > 0 && v < edges[bin]) bin--;
            counts[bin]++;
            inside++;
        }

        if (density && inside > 0)
            for (int i = 0; i < bins; i++)
                counts[i] /= inside * (edges[i + 1] - edges[i]);

        return new Histogram(edges, counts);
    }
}
