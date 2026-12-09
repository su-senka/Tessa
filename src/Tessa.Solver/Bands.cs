using Tessa.Config;
using Tessa.Infra;

namespace Tessa.Solver;

// LamellaOptions.BandCount: each placed lamella becomes a band of k thin parallel twins of
// equal thickness 2t, separated by matrix gaps of gapRatio × 2t, centred on the lamella, with
// the same twinned volume (measured like the solver measures it, with the grain's volume
// function). A band may spread into half of the free space on either side (towards the
// neighbouring lamellae or the grain's ends); a band that doesn't fit with the requested
// ratio gets the largest ratio that fits. With ratio 0 the band is the lamella itself, so
// one always fits.
public static class Bands
{
    private const int Bisections = 60;

    // The placement with every lamella split into a band (the placement itself when k = 1).
    public static Func<Cell, Xoshiro256StarStar, List<Lamella>> Wrap(
        LamellaOptions options, Func<Cell, Xoshiro256StarStar, List<Lamella>> place) =>
        options.BandCount <= 1 ? place : (cell, rng) => Split(cell, place(cell, rng), options.BandCount, options.BandGapRatio);

    public static List<Lamella> Split(Cell cell, IReadOnlyList<Lamella> lamellae, int k, double gapRatio)
    {
        if (k <= 1 || lamellae.Count == 0) return [.. lamellae];
        var sorted = lamellae.OrderBy(l => l.Center).ToList();
        var result = new List<Lamella>(k * sorted.Count);
        for (int j = 0; j < sorted.Count; j++)
        {
            var l = sorted[j];
            double below = j == 0 ? cell.A : sorted[j - 1].Center + sorted[j - 1].Width;
            double above = j == sorted.Count - 1 ? cell.B : sorted[j + 1].Center - sorted[j + 1].Width;
            double lo = (below + l.Center - l.Width) / 2, hi = (above + l.Center + l.Width) / 2;
            result.AddRange(Band(cell, l, k, gapRatio, lo, hi));
        }
        return result;
    }

    // The twins of one band inside [lo, hi].
    internal static List<Lamella> Band(Cell cell, Lamella lamella, int k, double gapRatio, double lo, double hi)
    {
        double target = lamella.Volume;
        var (t, ratio) = (HalfThickness(cell, lamella, k, gapRatio, target), gapRatio);
        if (!Fits(lamella.Center, t, k, ratio, lo, hi))
        {
            // The largest ratio that fits (ratio 0 is the lamella itself).
            double a = 0, b = gapRatio;
            for (int i = 0; i < Bisections; i++)
            {
                double mid = (a + b) / 2;
                if (Fits(lamella.Center, HalfThickness(cell, lamella, k, mid, target), k, mid, lo, hi)) a = mid;
                else b = mid;
            }
            ratio = a;
            t = HalfThickness(cell, lamella, k, ratio, target);
        }
        return Centres(lamella.Center, t, k, ratio)
            .Select(c => new Lamella(c, t, Volume(cell, c, t)))
            .ToList();
    }

    private static IEnumerable<double> Centres(double centre, double t, int k, double ratio) =>
        Enumerable.Range(0, k).Select(i => centre + (i - (k - 1) / 2.0) * 2 * t * (1 + ratio));

    private static bool Fits(double centre, double t, int k, double ratio, double lo, double hi)
    {
        double half = (k - 1) * t * (1 + ratio) + t;
        return centre - half >= lo && centre + half <= hi;
    }

    private static double Volume(Cell cell, double c, double t) =>
        DeterministicHelpers.FeretLinearInterpolation(cell, c + t) - DeterministicHelpers.FeretLinearInterpolation(cell, c - t);

    // The half-thickness t whose k twins hold the target volume (bisection on t ∈ [0, w]).
    private static double HalfThickness(Cell cell, Lamella lamella, int k, double ratio, double target)
    {
        double a = 0, b = lamella.Width;
        for (int i = 0; i < Bisections; i++)
        {
            double mid = (a + b) / 2;
            double v = Centres(lamella.Center, mid, k, ratio).Sum(c => Volume(cell, c, mid));
            if (v < target) a = mid;
            else b = mid;
        }
        return (a + b) / 2;
    }
}
