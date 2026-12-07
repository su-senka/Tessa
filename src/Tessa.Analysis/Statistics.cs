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

// Tukey's fences: a value is an outlier when it lies below Q1 − k·IQR or above Q3 + k·IQR
// (k = 1.5), with the quartiles of R's default quantile (type 7). Fewer than four values
// give no fences.
public sealed record TukeyFences(double Q1, double Median, double Q3, double Lower, double Upper)
{
    public const double K = 1.5;
    public const int MinCount = 4;

    public bool IsOutlier(double value) => !double.IsNaN(value) && (value < Lower || value > Upper);

    public static TukeyFences? Of(IEnumerable<double> values, double k = K)
    {
        var x = values.Where(v => !double.IsNaN(v)).Order().ToArray();
        if (x.Length < MinCount) return null;
        double q1 = Quantile(x, 0.25), q3 = Quantile(x, 0.75), iqr = q3 - q1;
        return new TukeyFences(q1, Quantile(x, 0.5), q3, q1 - k * iqr, q3 + k * iqr);
    }

    // R's quantile type 7 on sorted values: linear between order statistics at (n − 1)p.
    public static double Quantile(IReadOnlyList<double> sorted, double p)
    {
        double h = (sorted.Count - 1) * p;
        int lo = (int)Math.Floor(h);
        int hi = Math.Min(lo + 1, sorted.Count - 1);
        return sorted[lo] + (h - lo) * (sorted[hi] - sorted[lo]);
    }
}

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
