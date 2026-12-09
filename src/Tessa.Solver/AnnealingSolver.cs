using Tessa.Infra;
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

    // The annealing loop below works on a state held in two arrays (centres and widths, in
    // lamella order) instead of lists of AnnealingStateLamella. The arithmetic and the
    // random draws are the same, in the same order, as in the original functions it mirrors.

    // Mirrors energy(): absolute deviation of the lamellae's volume from the target.
    private static double Energy(Cell cell, double[] centers, double[] widths)
    {
        double targetVolume = cell.Volume * cell.VolumeFraction;
        double volume = DeterministicHelpers.VolumeOfLamellae(cell, centers, widths);
        return Math.Abs(volume - targetVolume);
    }

    // Mirrors is_als(): admissible lamella set check.
    internal static bool IsAls(IReadOnlyList<AnnealingStateLamella> state, Cell cell) =>
        IsAls(cell, state.Select(l => l.Center).ToArray(), state.Select(l => l.Width).ToArray(),
            new int[state.Count]);

    // `order` is scratch space for the lamellae sorted by centre (a stable insertion sort,
    // like OrderBy; states hold a handful of lamellae).
    private static bool IsAls(Cell cell, double[] centers, double[] widths, int[] order)
    {
        int count = centers.Length;
        if (count == 0) return false;

        for (int i = 0; i < count; i++)
        {
            int j = i;
            for (; j > 0 && centers[order[j - 1]] > centers[i]; j--)
                order[j] = order[j - 1];
            order[j] = i;
        }

        double xi = cell.MinDistanceFromEndpoints;
        double eta1 = cell.MinLamellaWidth;
        double gamma = cell.MinDistanceAmongLamellae;
        double eta2 = cell.MaxLamellaWidth;

        int first = order[0], last = order[count - 1];
        if (centers[first] - widths[first] < cell.A + xi) return false;
        if (centers[last] + widths[last] > cell.B - xi) return false;

        for (int i = 0; i < count - 1; i++)
        {
            int lo = order[i], hi = order[i + 1];
            double gap = (centers[hi] - widths[hi]) - (centers[lo] + widths[lo]);
            if (gap < gamma) return false;
        }

        for (int i = 0; i < count; i++)
        {
            double width = widths[order[i]];
            if (width < eta1 || width > eta2) return false;
        }
        return true;
    }

    // Mirrors neighbor(): perturbs every lamella (centre, then width) until the result is
    // admissible; writes it to the candidate arrays. False if no admissible candidate was
    // found within maxAttempts.
    private static bool Neighbor(
        Cell cell, double[] centers, double[] widths, double d, double l, Xoshiro256StarStar rng,
        double[] candidateCenters, double[] candidateWidths, int[] order, int maxAttempts = 100)
    {
        for (int attempt = 0; attempt < maxAttempts; attempt++)
        {
            for (int i = 0; i < centers.Length; i++)
            {
                candidateCenters[i] = centers[i] + (rng.NextDouble() * 2 * d - d);
                candidateWidths[i] = widths[i] + (rng.NextDouble() * 2 * l - l);
            }
            if (IsAls(cell, candidateCenters, candidateWidths, order)) return true;
        }
        return false;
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

    // Mirrors simulated_annealing(). is_acceptable() compares the energy with
    // tol × target volume; the energy of the current state is kept rather than recomputed
    // for every trial (it is a pure function of the state, so the values are the same).
    internal static List<AnnealingStateLamella> SimulatedAnnealing(
        Cell cell, Xoshiro256StarStar rng,
        double tol, int n, int m, double d, double l, double t0, double alpha)
    {
        var initial = InitializeState(cell, rng);
        if (initial.Count == 0) return initial;

        var centers = initial.Select(lam => lam.Center).ToArray();
        var widths = initial.Select(lam => lam.Width).ToArray();
        var candidateCenters = new double[centers.Length];
        var candidateWidths = new double[centers.Length];
        var order = new int[centers.Length];

        double acceptable = tol * (cell.VolumeFraction * cell.Volume);
        double currentEnergy = Energy(cell, centers, widths);
        if (currentEnergy < acceptable) return initial;

        for (int step = 1; step <= n; step++)
        {
            double temp = Temperature(step, t0, alpha);
            for (int trial = 0; trial < m; trial++)
            {
                if (!Neighbor(cell, centers, widths, d, l, rng, candidateCenters, candidateWidths, order))
                    continue;

                double newEnergy = Energy(cell, candidateCenters, candidateWidths);
                if (AcceptanceProbability(currentEnergy, newEnergy, temp) >= rng.NextDouble())
                {
                    (centers, candidateCenters) = (candidateCenters, centers);
                    (widths, candidateWidths) = (candidateWidths, widths);
                    currentEnergy = newEnergy;
                    if (currentEnergy < acceptable) return State(centers, widths);
                }
            }
        }
        return State(centers, widths);
    }

    private static List<AnnealingStateLamella> State(double[] centers, double[] widths) =>
        centers.Select((center, i) => new AnnealingStateLamella(center, widths[i])).ToList();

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

    public override Func<Cell, Xoshiro256StarStar, List<Lamella>> Placement(IReadOnlyList<Cell> cells, SolverSettings settings) =>
        Bands.Wrap(settings.LamellaModel, (cell, rng) => !Twins(cell)
            ? []
            : AnnealingHelpers.SaveLamellae(cell, AnnealingHelpers.SimulatedAnnealing(
                cell,
                rng,
                tol: SolverConstants.SaTolerance,
                n: SolverConstants.SaTemperatureSteps,
                m: SolverConstants.SaTrialsPerTemperature,
                d: SolverConstants.SaCenterPerturbation,
                l: SolverConstants.SaWidthPerturbation,
                t0: SolverConstants.SaInitialTemperature,
                alpha: SolverConstants.SaCoolingAlpha)));

    public override SolverResult Solve(SolverRequest request)
    {
        var cells = request.Cells;
        if (cells.Count == 0)
            return new SolverResult(SolverBackend.Annealing, "ok", "Annealing solver: no cells provided");

        var place = Placement(cells, request.Settings);
        PlaceAll(request, (cell, rng) => cell.Lamellae = place(cell, rng));

        var placed = cells.Where(Twins).ToList();
        int processed = placed.Count;
        int totalLamellae = placed.Sum(c => c.NumberOfLamellae());
        return new SolverResult(
            SolverBackend.Annealing,
            "ok",
            $"Annealing solver completed cells={processed} lamellae={totalLamellae}");
    }
}
