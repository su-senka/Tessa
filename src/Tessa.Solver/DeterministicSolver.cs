using Tessa.Infra;
using Tessa.Config;

namespace Tessa.Solver;

// ─── Pure computational helpers (exposed internally for unit tests) ──────────

internal static class DeterministicHelpers
{
    // Mirrors feret_linear_interpolation(): piecewise-linear lookup into the
    // volume-function approximation stored on the cell.
    internal static double FeretLinearInterpolation(Cell cell, double x)
    {
        var values = cell.VolumeFunction;
        int k = values.Count;
        if (k < 2)
            return cell.Volume;

        double alpha = cell.A;
        double beta = cell.B;
        double intervalLength = Math.Abs(beta - alpha);
        double step = intervalLength / (k - 1);
        int index = (int)((x - alpha) / step);

        if (index < 0) return values[0];
        if (index >= k - 1) return cell.Volume;

        double x0 = alpha + index * step;
        double x1 = alpha + (index + 1) * step;
        double y0 = values[index];
        double y1 = values[index + 1];
        return y0 + (y1 - y0) * (x - x0) / (x1 - x0);
    }

    // Mirrors volume_of_lamellae(): total volume contributed by a set of lamellae
    // defined by their centers and widths.
    internal static double VolumeOfLamellae(Cell cell, IReadOnlyList<double> centers, IReadOnlyList<double> widths)
    {
        double total = 0.0;
        for (int i = 0; i < centers.Count; i++)
        {
            double c = centers[i];
            double w = widths[i];
            total += FeretLinearInterpolation(cell, c + w) - FeretLinearInterpolation(cell, c - w);
        }
        return total;
    }

    // Mirrors truncated_poisson(): sample from a Poisson distribution capped at maxValue.
    // Uses the passed RNG instead of np.random so the caller controls reproducibility.
    internal static int TruncatedPoisson(double lambda, int maxValue, Xoshiro256StarStar rng)
    {
        if (maxValue < 1)
            throw new ArgumentException("maxValue must be >= 1", nameof(maxValue));
        if (lambda <= 0)
            return 0;

        var probabilities = new double[maxValue + 1];
        for (int k = 0; k <= maxValue; k++)
            probabilities[k] = PoissonPmf(k, lambda);

        double sum = 0;
        foreach (var p in probabilities) sum += p;

        double u = rng.NextDouble() * sum;
        double cumulative = 0;
        for (int k = 0; k <= maxValue; k++)
        {
            cumulative += probabilities[k];
            if (u < cumulative) return k;
        }
        return maxValue;
    }

    // Mirrors poisson_strategy().
    internal static int PoissonStrategy(Cell cell, int maxLamellae, double maxFeret, Xoshiro256StarStar rng)
    {
        if (maxFeret <= 0) return 1;
        // l_max = 1: the count is 1 (the truncated Poisson on {0} is 0). The original code
        // raised an error here, so no earlier run depends on what happens.
        if (maxLamellae == 1) return 1;

        double rate = cell.VolumeFraction <= 0.5
            ? cell.VolumeFraction / maxFeret
            : 2 * (1 - cell.VolumeFraction);

        int result = TruncatedPoisson(maxLamellae * rate, maxLamellae - 1, rng);
        return result + 1;
    }

    // LamellaOptions.CountLaw SizePower: 1 + a Poisson count with mean
    // mean · (L / medianLength)^exponent − 1 (at least 0), truncated at maxLamellae − 1.
    internal static int SizePowerCount(Cell cell, int maxLamellae, double mean, double exponent, double medianLength,
        Xoshiro256StarStar rng)
    {
        if (maxLamellae == 1) return 1;
        double size = Math.Abs(cell.B - cell.A) / medianLength;
        double extra = Math.Max(0, mean * Math.Pow(size, exponent) - 1);
        return 1 + TruncatedPoisson(extra, maxLamellae - 1, rng);
    }

    // The median Feret length |B − A| of the inner cells (all cells if none is inner).
    internal static double MedianInnerLength(IReadOnlyList<Cell> cells)
    {
        var lengths = cells.Where(c => c.IsInner).Select(c => Math.Abs(c.B - c.A)).ToList();
        if (lengths.Count == 0) lengths = cells.Select(c => Math.Abs(c.B - c.A)).ToList();
        lengths.Sort();
        int n = lengths.Count;
        return n == 0 ? 1 : n % 2 == 1 ? lengths[n / 2] : (lengths[n / 2 - 1] + lengths[n / 2]) / 2;
    }

    // Mirrors place_lamellar_centers(). `options` chooses the spacing process
    // (LamellaOptions.Spacing); the reference is random sequential adsorption.
    internal static List<double> PlaceLamellarCenters(
        Cell cell, int m, int maxAttempts, Xoshiro256StarStar rng, LamellaOptions? options = null)
    {
        double lo = cell.A + cell.MinDistanceFromEndpoints + cell.MinLamellaWidth;
        double hi = cell.B - cell.MinDistanceFromEndpoints - cell.MinLamellaWidth;
        double intervalLength = Math.Abs(cell.B - cell.A);
        double minGap = cell.MinDistanceAmongLamellae + 2 * cell.MinLamellaWidth;

        double availableSpace = intervalLength - 2 * (cell.MinDistanceFromEndpoints + cell.MinLamellaWidth);
        double minRequired = (m - 1) * minGap;
        if (availableSpace < minRequired)
            return [];

        switch (options?.Spacing ?? LamellaSpacing.Rsa)
        {
            case LamellaSpacing.Regular:
                return Spacing.Regular(m, lo, hi, minGap, options!.SpacingJitter, maxAttempts, rng);
            case LamellaSpacing.Clustered:
                return Spacing.Clustered(m, lo, hi, minGap, options!.ClusterCount, options.ClusterSpread * intervalLength,
                    maxAttempts, rng, cell.NucleationCdf is null ? null : r => Math.Clamp(cell.SampleNucleationSite(r.NextDouble()), lo, hi));
        }

        var points = new List<double>();
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            // Nucleation sites (LamellaOptions.Nucleation): a candidate outside the usable
            // interval is a failed attempt.
            double candidate = cell.NucleationCdf is null ? lo + rng.NextDouble() * (hi - lo) : cell.SampleNucleationSite(rng.NextDouble());
            if (candidate < lo || candidate > hi) continue;
            if (IsFarFromAll(points, candidate, minGap))
                points.Add(candidate);
            if (points.Count == m) break;
        }

        if (points.Count < m)
        {
            // Fallback to evenly-spaced points (mirrors np.linspace fallback).
            points = [.. Linspace(lo, hi, m)];
        }

        points.Sort();
        return points;
    }

    // points.All(p => |candidate − p| > minGap), without allocating per draw.
    internal static bool IsFarFromAll(List<double> points, double candidate, double minGap)
    {
        foreach (double p in points)
            if (!(Math.Abs(candidate - p) > minGap)) return false;
        return true;
    }

    // Mirrors _compute_max_width().
    internal static double ComputeMaxWidth(IReadOnlyList<double> points, IReadOnlyList<double> theta, double gamma, double initialMaxWidth)
    {
        if (points.Count < 2) return initialMaxWidth;
        double maxWidth = initialMaxWidth;
        for (int i = 1; i < points.Count; i++)
        {
            double numerator = points[i] - points[i - 1] - gamma;
            double denominator = theta[i] + theta[i - 1];
            maxWidth = Math.Min(maxWidth, numerator / denominator);
        }
        return maxWidth;
    }

    // Mirrors _find_optimal_width(): grid search over TARGET_VOLUME_PARTITION widths.
    internal static (double Width, double Error) FindOptimalWidth(
        Cell cell, IReadOnlyList<double> points, double minWidth, double maxWidth, double targetVolume)
    {
        var widths = Linspace(minWidth, maxWidth, SolverConstants.TargetVolumePartition);
        double bestError = double.MaxValue;
        double bestWidth = minWidth;
        var scaledWidths = new double[cell.GrowthRates.Count];
        foreach (var w in widths)
        {
            for (int i = 0; i < scaledWidths.Length; i++)
                scaledWidths[i] = cell.GrowthRates[i] * w;
            double volume = VolumeOfLamellae(cell, points, scaledWidths);
            double error = Math.Abs(volume - targetVolume);
            if (error < bestError)
            {
                bestError = error;
                bestWidth = w;
            }
        }
        return (bestWidth, bestError);
    }

    // Mirrors _generate_lamellae().
    internal static List<Lamella> GenerateLamellae(Cell cell, IReadOnlyList<double> points, double width)
    {
        var lamellae = new List<Lamella>();
        for (int i = 0; i < points.Count; i++)
        {
            double center = points[i];
            double theta = cell.GrowthRates[i];
            double lw = width * theta;
            double volume = FeretLinearInterpolation(cell, center + lw) -
                            FeretLinearInterpolation(cell, center - lw);
            lamellae.Add(new Lamella(center, lw, volume));
        }
        return lamellae;
    }

    // Mirrors grow(): the main deterministic lamellar placement loop. Tries up to
    // maxAttempts placements of m lamellae (m from the Poisson strategy), then falls back to
    // a single lamella. The random draws happen in exactly the order of the original code.
    internal static List<Lamella> Grow(
        Cell cell,
        Xoshiro256StarStar rng,
        int maxAttempts,
        int maxLamellae,
        double maxFeret,
        double solutionTolerance,
        bool fixedNumPoints = false,
        PlacementRules rules = PlacementRules.Tessa,
        LamellaOptions? options = null,
        Func<Cell, Xoshiro256StarStar, int>? countLaw = null)
    {
        double targetVolume = cell.Volume * cell.VolumeFraction;
        int pointAttempts = rules == PlacementRules.Tessa
            ? SolverConstants.MaxAttemptsToPlacePoints
            : SolverConstants.Lamella22MaxAttemptsToPlacePoints;
        var best = new Candidate([], 0.0, double.PositiveInfinity);

        int Count() => countLaw is null ? PoissonStrategy(cell, maxLamellae, maxFeret, rng) : countLaw(cell, rng);
        int m = fixedNumPoints ? Count() : 0;

        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            if (!fixedNumPoints)
                m = Count();

            if (TryPlacement(cell, m, pointAttempts, targetVolume, rules, rng, options) is not { } candidate)
                continue;
            if (candidate.Error < best.Error)
                best = candidate;
            if (candidate.Error <= solutionTolerance * targetVolume)
                return GenerateLamellae(cell, candidate.Points, candidate.Width);
        }

        if (best.Points.Count > 0)
            return GenerateLamellae(cell, best.Points, best.Width);

        // Fallback: try a single lamella.
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            if (TryPlacement(cell, 1, pointAttempts, targetVolume, rules, rng, options) is not { } candidate)
                continue;
            if (candidate.Error < best.Error)
                best = candidate;
            if (candidate.Error <= solutionTolerance * targetVolume)
                return GenerateLamellae(cell, candidate.Points, candidate.Width);
        }

        // D3: Tessa keeps the best out-of-tolerance single lamella; Lamella-2.2 places none.
        return rules == PlacementRules.Tessa && best.Points.Count > 0
            ? GenerateLamellae(cell, best.Points, best.Width)
            : [];
    }

    private sealed record Candidate(List<double> Points, double Width, double Error);

    // One placement attempt: m centres, then the common half-width (scaled per lamella by
    // its growth rate) whose total volume is closest to the target. Null when the centres
    // don't fit or the target volume is outside the reachable range.
    private static Candidate? TryPlacement(
        Cell cell, int m, int pointAttempts, double targetVolume, PlacementRules rules, Xoshiro256StarStar rng,
        LamellaOptions? options)
    {
        var points = PlaceLamellarCenters(cell, m, pointAttempts, rng, options);
        if (points.Count == 0) return null;

        double minWidth = cell.MinLamellaWidth;
        double maxWidth = Math.Min(Math.Min(
            FirstLamellaBound(cell, points, rules), LastLamellaBound(cell, points, rules)), cell.MaxLamellaWidth);
        maxWidth = ComputeMaxWidth(points, cell.GrowthRates, cell.MinDistanceAmongLamellae, maxWidth);

        // The reachable volume range. The lamellae get half-widths θ_j·w, so the Tessa rules
        // check it on those (the paper's Υ); Lamella-2.2 checked it on w alone.
        var minWidths = ReachableWidths(cell, points.Count, minWidth, rules);
        var maxWidths = ReachableWidths(cell, points.Count, maxWidth, rules);

        if (!(VolumeOfLamellae(cell, points, minWidths) <= targetVolume &&
              targetVolume <= VolumeOfLamellae(cell, points, maxWidths)))
            return null;

        var (width, error) = FindOptimalWidth(cell, points, minWidth, maxWidth, targetVolume);
        return new Candidate(points, width, error);
    }

    // D1: upper bounds on the common half-width w from the Feret interval ends. The end
    // lamellae have half-widths θ₀·w and θ_last·w, so keeping them ξ from the ends needs
    // w ≤ (p0 − a − ξ)/θ₀ and w ≤ (b − ξ − p_last)/θ_last. Lamella-2.2 does not divide by
    // the growth rates, so with θ > 1 its end lamellae can come closer than ξ.
    internal static double FirstLamellaBound(Cell cell, List<double> points, PlacementRules rules) =>
        rules == PlacementRules.Tessa
            ? (points[0] - cell.A - cell.MinDistanceFromEndpoints) / cell.GrowthRates[0]
            : points[0] - cell.A - cell.MinDistanceFromEndpoints;

    internal static double LastLamellaBound(Cell cell, List<double> points, PlacementRules rules) =>
        rules == PlacementRules.Tessa
            ? (cell.B - cell.MinDistanceFromEndpoints - points[^1]) / cell.GrowthRates[points.Count - 1]
            : cell.B - cell.MinDistanceFromEndpoints - points[^1];

    private static double[] ReachableWidths(Cell cell, int count, double width, PlacementRules rules) =>
        rules == PlacementRules.Tessa
            ? Enumerable.Range(0, count).Select(i => cell.GrowthRates[i] * width).ToArray()
            : Enumerable.Repeat(width, count).ToArray();

    // ── Private utilities ────────────────────────────────────────────────────

    // Poisson PMF computed in log-space to avoid overflow for large k.
    private static double PoissonPmf(int k, double lambda)
    {
        if (lambda <= 0) return k == 0 ? 1.0 : 0.0;
        double logPmf = -lambda + k * Math.Log(lambda) - LogFactorial(k);
        return Math.Exp(logPmf);
    }

    private static double LogFactorial(int n)
    {
        double result = 0;
        for (int i = 2; i <= n; i++)
            result += Math.Log(i);
        return result;
    }

    // Equivalent to np.linspace(start, end, count) — includes both endpoints.
    internal static double[] Linspace(double start, double end, int count)
    {
        if (count < 2) return [start];
        var result = new double[count];
        for (int i = 0; i < count; i++)
            result[i] = start + (end - start) * i / (count - 1);
        return result;
    }
}

// ─── Solver implementation ───────────────────────────────────────────────────

public sealed class DeterministicSolver : Solver
{
    public override string Backend => "deterministic";

    public override Func<Cell, Xoshiro256StarStar, List<Lamella>> Placement(IReadOnlyList<Cell> cells, SolverSettings settings)
    {
        double maxFeret = cells.Count == 0 ? 0 : cells.Max(c => c.VolumeFraction);
        // D2: outer attempt budget.
        int maxAttempts = settings.PlacementRules == PlacementRules.Tessa
            ? settings.MaxLamellaePerCell * 100
            : SolverConstants.Lamella22MaxIteration;
        var o = settings.LamellaModel;
        Func<Cell, Xoshiro256StarStar, int>? countLaw = null;
        if (o.CountLaw == LamellaCountLaw.SizePower)
        {
            double median = DeterministicHelpers.MedianInnerLength(cells);
            countLaw = (cell, rng) => DeterministicHelpers.SizePowerCount(
                cell, settings.MaxLamellaePerCell, o.CountMean, o.CountSizeExponent, median, rng);
        }
        return Bands.Wrap(o, (cell, rng) => !Twins(cell)
            ? []
            : DeterministicHelpers.Grow(
                cell,
                rng,
                maxAttempts: maxAttempts,
                maxLamellae: settings.MaxLamellaePerCell,
                maxFeret: maxFeret,
                solutionTolerance: 0.05,
                fixedNumPoints: true,
                rules: settings.PlacementRules,
                options: settings.Lamellae,
                countLaw: countLaw));
    }

    public override SolverResult Solve(SolverRequest request)
    {
        var cells = request.Cells;
        if (cells.Count == 0)
            return new SolverResult(SolverBackend.Deterministic, "ok", "Deterministic solver: no cells provided");

        var place = Placement(cells, request.Settings);
        PlaceAll(request, (cell, rng) => cell.Lamellae = place(cell, rng));

        int totalLamellae = cells.Sum(c => c.NumberOfLamellae());
        return new SolverResult(
            SolverBackend.Deterministic,
            "ok",
            $"Deterministic solver completed cells={cells.Count} lamellae={totalLamellae}");
    }
}
