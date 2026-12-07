using Tessa.Voronoi;

namespace Tessa.Microstructure;

public sealed record LaguerreFitReport(int Iterations, double MaxRelativeError);

public sealed record LaguerreFitProgress(int Iteration, double MaxRelativeError);

// Radii of a Laguerre tessellation of Q with prescribed cell volumes (thesis, Theorem 7).
//
// With weights wᵢ = rᵢ², cell i is {x : |x − pᵢ|² − wᵢ ≤ |x − pⱼ|² − wⱼ for all j}. The map
// w ↦ (cell volumes) has the Jacobian L, the weighted graph Laplacian of the cell adjacency
// with Lᵢⱼ = −area(Fᵢⱼ) / (2 |pᵢ − pⱼ|) for neighbours i ≠ j. The fit is the damped Newton
// method of Kitagawa, Mérigot and Thibert (J. Eur. Math. Soc. 21, 2019): solve L δ = V − vol(w)
// with δ₀ = 0 (weights are unique up to a constant), then halve the step until every cell keeps
// at least half of the smallest initial volume and the residual shrinks enough. It converges
// quadratically near the solution. Weights are shifted so the smallest radius is 0.
// The error of cell i is |vol − Vᵢ| / max(Vᵢ, SmallVolume).
public static class LaguerreFit
{
    public static (double[] Radii, LaguerreCells Cells, LaguerreFitReport Report) Fit(
        IReadOnlyList<double[]> generators,
        IReadOnlyList<double> targetVolumes,
        double tolerance,
        int maxIterations,
        IProgress<LaguerreFitProgress>? progress = null,
        double domainPadding = FeretGeometry.DefaultDomainPadding,
        CancellationToken cancellationToken = default)
    {
        int n = generators.Count;
        if (targetVolumes.Count != n)
            throw new ArgumentException($"{targetVolumes.Count} volumes for {n} generators.", nameof(targetVolumes));
        if (targetVolumes.Any(v => !(v > 0)))
            throw new ArgumentException("Prescribed volumes must be positive.", nameof(targetVolumes));

        var weights = new double[n];
        var radii = Radii(weights);
        var cells = Cells(generators, radii, domainPadding);
        var residual = Residual(cells, targetVolumes);
        double floor = 0.5 * Math.Min(targetVolumes.Min(), cells.Volumes.Min());
        if (!(floor > 0))
            throw new MicrostructureException("A Voronoi cell of the generators is empty (duplicate generators?).");

        for (int iteration = 0; ; iteration++)
        {
            double error = MaxRelativeError(residual, targetVolumes);
            progress?.Report(new LaguerreFitProgress(iteration, error));
            if (error <= tolerance)
                return (radii, cells, new LaguerreFitReport(iteration, error));
            if (iteration == maxIterations)
                throw new MicrostructureException(
                    $"The radii fit did not reach a relative volume error of {tolerance:g3} in {maxIterations} " +
                    $"iterations (error {error:g3}).");

            var step = NewtonStep(generators, cells, residual);
            double norm = Norm(residual);
            for (double alpha = 1; ; alpha /= 2)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (alpha < 1e-12)
                    throw new MicrostructureException($"The radii fit stalled at a relative volume error of {error:g3}.");

                var trialWeights = weights.Select((w, i) => w + alpha * step[i]).ToArray();
                var trialRadii = Radii(trialWeights);
                var trialCells = Cells(generators, trialRadii, domainPadding);
                if (trialCells.Volumes.Min() < floor) continue;
                var trialResidual = Residual(trialCells, targetVolumes);
                if (Norm(trialResidual) > (1 - alpha / 2) * norm) continue;

                (weights, radii, cells, residual) = (trialWeights, trialRadii, trialCells, trialResidual);
                break;
            }
        }
    }

    private static LaguerreCells Cells(IReadOnlyList<double[]> generators, double[] radii, double padding) =>
        LaguerreCells.Compute(generators, radii, padding);

    private static double[] Radii(double[] weights)
    {
        double min = weights.Min();
        return weights.Select(w => Math.Sqrt(w - min)).ToArray();
    }

    // vol(w) − V
    private static double[] Residual(LaguerreCells cells, IReadOnlyList<double> targets) =>
        cells.Volumes.Select((v, i) => v - targets[i]).ToArray();

    // Volumes below this are measured against it: double-precision cell volumes can't reach a
    // relative accuracy for cells of ~10⁻¹⁵ of the domain, which the truncated Gaussian very
    // rarely prescribes (X ≈ 0).
    public static double SmallVolume => 1e-9 * PglParameters.DomainVolume;

    private static double MaxRelativeError(double[] residual, IReadOnlyList<double> targets) =>
        residual.Select((r, i) => Math.Abs(r) / Math.Max(targets[i], SmallVolume)).Max();

    private static double Norm(double[] values) => Math.Sqrt(values.Sum(v => v * v));

    // Solves L δ = −residual with δ₀ = 0 by Jacobi-preconditioned conjugate gradients.
    private static double[] NewtonStep(IReadOnlyList<double[]> generators, LaguerreCells cells, double[] residual)
    {
        var laplacian = Laplacian.Build(generators, cells);
        var b = residual.Select(r => -r).ToArray();
        b[0] = 0;
        return laplacian.SolvePinned(b, pinned: 0);
    }
}
