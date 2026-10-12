using Tessa.Config;

namespace Tessa.Solver;

// ─── Pure computational helpers (exposed internally for unit tests) ──────────

internal static class AnnealingHelpers
{
    // Mirrors initialize_state(): place lamellae evenly or at midpoint for the
    // initial annealing configuration.
    internal static List<AnnealingStateLamella> InitializeState(Cell cell, Xoshiro256StarStar rng)
    {
        // generate_num_of_lamellae without strategy → random.randint(1, 3)
        int m = rng.Next(1, 4);
        double xi = cell.MinDistanceFromEndpoints;
        double eta1 = cell.MinLamellaWidth;
        double alpha = cell.A;
        double beta = cell.B;

        if (m <= 0) return [];

        double[] points = m == 1
            ? [(alpha + beta) / 2.0]
            : DeterministicHelpers.Linspace(alpha + xi + eta1, beta - xi - eta1, m);

        return points.Select(p => new AnnealingStateLamella(p, eta1)).ToList();
    }

    // Mirrors energy(): absolute deviation of current volume from target.
    internal static double Energy(IReadOnlyList<AnnealingStateLamella> state, Cell cell)
    {
        double targetVolume = cell.Volume * cell.VolumeFraction;
        double volume = DeterministicHelpers.VolumeOfLamellae(
            cell,
            state.Select(l => l.Center).ToArray(),
            state.Select(l => l.Width).ToArray());
        return Math.Abs(volume - targetVolume);
    }

    // Mirrors is_als(): admissible lamella set check.
    internal static bool IsAls(IReadOnlyList<AnnealingStateLamella> state, Cell cell)
    {
        if (state.Count == 0) return false;

        var sorted = state.OrderBy(l => l.Center).ToList();
        double xi = cell.MinDistanceFromEndpoints;
        double eta1 = cell.MinLamellaWidth;
        double gamma = cell.MinDistanceAmongLamellae;
        double eta2 = cell.MaxLamellaWidth;

        if (sorted[0].Center - sorted[0].Width < cell.A + xi) return false;
        if (sorted[^1].Center + sorted[^1].Width > cell.B - xi) return false;

        for (int i = 0; i < sorted.Count - 1; i++)
        {
            double gap = (sorted[i + 1].Center - sorted[i + 1].Width) -
                         (sorted[i].Center + sorted[i].Width);
            if (gap < gamma) return false;
        }

        foreach (var lam in sorted)
        {
            if (lam.Width < eta1 || lam.Width > eta2) return false;
        }
        return true;
    }

    // Mirrors neighbor(): perturb all lamellae; return null if no admissible
    // candidate found within max_attempts.
    internal static List<AnnealingStateLamella>? Neighbor(
        IReadOnlyList<AnnealingStateLamella> state, double d, double l, Cell cell, Xoshiro256StarStar rng,
        int maxAttempts = 100)
    {
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            var candidate = state.Select(lam => new AnnealingStateLamella(
                lam.Center + (rng.NextDouble() * 2 * d - d),
                lam.Width + (rng.NextDouble() * 2 * l - l))).ToList();
            if (IsAls(candidate, cell)) return candidate;
        }
        return null;
    }

    // Mirrors acceptance_probability().
    internal static double AcceptanceProbability(double currentEnergy, double newEnergy, double temperature)
    {
        if (newEnergy < currentEnergy) return 1.0;
        if (temperature <= 0) return 0.0;
        return Math.Exp(-(newEnergy - currentEnergy) / temperature);
    }

    // Mirrors temperature(): exponential cooling schedule.
    internal static double Temperature(int step, double initial, double alpha) =>
        initial * Math.Pow(alpha, step);

    // Mirrors is_acceptable(): check whether current energy meets the tolerance.
    internal static bool IsAcceptable(IReadOnlyList<AnnealingStateLamella> state, Cell cell, double tol)
    {
        double accuracy = Energy(state, cell);
        double targetVolume = cell.VolumeFraction * cell.Volume;
        return accuracy < tol * targetVolume;
    }

    // Mirrors simulated_annealing().
    internal static List<AnnealingStateLamella> SimulatedAnnealing(
        Cell cell, Xoshiro256StarStar rng,
        double tol, int n, int m, double d, double l, double t0, double alpha)
    {
        var state = InitializeState(cell, rng);
        if (state.Count == 0) return state;
        if (IsAcceptable(state, cell, tol)) return state;

        for (int step = 1; step <= n; step++)
        {
            double temp = Temperature(step, t0, alpha);
            for (int trial = 0; trial < m; trial++)
            {
                var candidate = Neighbor(state, d, l, cell, rng);
                if (candidate is null) continue;

                double currentEnergy = Energy(state, cell);
                double newEnergy = Energy(candidate, cell);
                if (AcceptanceProbability(currentEnergy, newEnergy, temp) >= rng.NextDouble())
                {
                    state = candidate;
                    if (IsAcceptable(state, cell, tol)) return state;
                }
            }
        }
        return state;
    }

    // Mirrors save_lamellae(): convert AnnealingStateLamella list to Lamella records.
    // Note: annealing widths are per-lamella (not width*theta like deterministic).
    internal static List<Lamella> SaveLamellae(Cell cell, IReadOnlyList<AnnealingStateLamella> state)
    {
        return state.Select(lam =>
        {
            double volume = DeterministicHelpers.FeretLinearInterpolation(cell, lam.Center + lam.Width) -
                            DeterministicHelpers.FeretLinearInterpolation(cell, lam.Center - lam.Width);
            return new Lamella(lam.Center, lam.Width, volume);
        }).ToList();
    }
}

// ─── Solver implementation ───────────────────────────────────────────────────

public sealed class AnnealingSolver : Solver
{
    public override string Backend => "annealing";

    public override SolverResult Solve(SolverRequest request)
    {
        var cells = request.Cells;
        if (cells.Count == 0)
            return new SolverResult(SolverBackend.Annealing, "ok", "Annealing solver: no cells provided");

        int processed = 0;
        int totalLamellae = 0;
        for (int i = 0; i < cells.Count; i++)
        {
            request.CancellationToken.ThrowIfCancellationRequested();
            var cell = cells[i];
            if (!cell.IsInner || cell.TwinningPropensity <= cell.TwinningThreshold)
            {
                cell.Lamellae = [];
            }
            else
            {
                var state = AnnealingHelpers.SimulatedAnnealing(
                    cell,
                    request.Rng,
                    tol: SolverConstants.SaTolerance,
                    n: SolverConstants.SaTemperatureSteps,
                    m: SolverConstants.SaTrialsPerTemperature,
                    d: SolverConstants.SaCenterPerturbation,
                    l: SolverConstants.SaWidthPerturbation,
                    t0: SolverConstants.SaInitialTemperature,
                    alpha: SolverConstants.SaCoolingAlpha);

                cell.Lamellae = AnnealingHelpers.SaveLamellae(cell, state);
                processed++;
                totalLamellae += cell.NumberOfLamellae();
            }
            request.Progress?.Report(i + 1);
        }

        return new SolverResult(
            SolverBackend.Annealing,
            "ok",
            $"Annealing solver completed cells={processed} lamellae={totalLamellae}");
    }
}
