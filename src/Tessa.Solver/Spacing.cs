using Tessa.Infra;

namespace Tessa.Solver;

// The spacing processes of LamellaOptions.Spacing other than the reference random sequential
// adsorption: m lamella centres on [lo, hi] with every pair more than minGap apart (the same
// hard core as RSA), sorted. When no configuration is found within the attempt budget they
// fall back, like RSA, to m evenly spaced points on [lo, hi].
internal static class Spacing
{
    // Configurations tried by Regular (each draws m jitters).
    private const int RegularAttempts = 1000;

    // Near-equal spacing: [lo, hi] split into m equal slots, each centre at its slot's middle
    // plus a Gaussian jitter with standard deviation jitter × slot width. A configuration
    // that leaves [lo, hi] or breaks the hard core is drawn again.
    internal static List<double> Regular(
        int m, double lo, double hi, double minGap, double jitter, int maxAttempts, Xoshiro256StarStar rng)
    {
        double slot = (hi - lo) / m;
        var points = new double[m];
        int attempts = Math.Min(RegularAttempts, Math.Max(1, maxAttempts));
        for (int attempt = 0; attempt < attempts; attempt++)
        {
            for (int k = 0; k < m; k++)
                points[k] = lo + (k + 0.5) * slot + jitter * slot * Gaussian(rng);
            Array.Sort(points);
            if (Admissible(points, lo, hi, minGap)) return [.. points];
        }
        return [.. DeterministicHelpers.Linspace(lo, hi, m)];
    }

    // Packets: `clusters` packet centres uniform on [lo, hi]; each lamella joins a packet
    // chosen uniformly and lies at its centre plus a Gaussian offset with standard deviation
    // `spread` (absolute). Centres are added one at a time and kept when they are in [lo, hi]
    // and keep the hard core (RSA within the packets), at most maxAttempts draws.
    internal static List<double> Clustered(
        int m, double lo, double hi, double minGap, int clusters, double spread, int maxAttempts, Xoshiro256StarStar rng,
        Func<Xoshiro256StarStar, double>? packetCentre = null)
    {
        var centres = new double[clusters];
        for (int k = 0; k < clusters; k++)
            centres[k] = packetCentre is null ? lo + rng.NextDouble() * (hi - lo) : packetCentre(rng);
        var points = new List<double>(m);
        for (int attempt = 0; attempt < maxAttempts && points.Count < m; attempt++)
        {
            int k = clusters == 1 ? 0 : rng.Next(0, clusters);
            double candidate = centres[k] + spread * Gaussian(rng);
            if (candidate >= lo && candidate <= hi && DeterministicHelpers.IsFarFromAll(points, candidate, minGap))
                points.Add(candidate);
        }
        if (points.Count < m)
            return [.. DeterministicHelpers.Linspace(lo, hi, m)];
        points.Sort();
        return points;
    }

    // Sorted points inside [lo, hi] with consecutive gaps above minGap.
    private static bool Admissible(double[] sorted, double lo, double hi, double minGap)
    {
        if (sorted[0] < lo || sorted[^1] > hi) return false;
        for (int k = 1; k < sorted.Length; k++)
            if (!(sorted[k] - sorted[k - 1] > minGap)) return false;
        return true;
    }

    // A standard normal draw (Box–Muller, two uniforms per draw).
    internal static double Gaussian(Xoshiro256StarStar rng)
    {
        double u1 = rng.NextDouble(), u2 = rng.NextDouble();
        return Math.Sqrt(-2 * Math.Log(1 - u1)) * Math.Cos(2 * Math.PI * u2);
    }
}
