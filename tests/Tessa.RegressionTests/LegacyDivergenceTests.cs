using Tessa.Infra;
using Tessa.Solver;

namespace Tessa.RegressionTests;

// The C# solver intentionally keeps three behaviours inherited from the python-legacy
// port that differ from the original Lamella-2.2_ code (decision of 2026-10-11: the
// current C# behaviour is the reference). These tests pin each one explicitly so they
// can only change on purpose.
//
//   D1  max-width bound divides by growth rates: p0 − a − ξ/θ₀ and b − ξ − p_last/θ_last
//       (original: p0 − a − ξ and b − ξ − p_last). Pinned by the "variant" snapshots,
//       which use θ₀ = 1.3 and θ_last = 1.2.
//   D2  attempt budgets: 100 × max_lamellae_per_cell outer attempts and 100 000 point
//       placement attempts (original: 10 000 and 10 000). Pinned below and by snapshots.
//   D3  when only the single-lamella fallback finds candidates, the best one is returned
//       even outside the tolerance (original: returns no lamellae).
public class LegacyDivergenceTests
{
    [Fact]
    public void D2_PointPlacementBudgetIs100000()
    {
        Assert.Equal(100_000, SolverConstants.MaxAttemptsToPlacePoints);
    }

    [Fact]
    public void D3_FallbackReturnsBestSingleLamellaEvenOutsideTolerance()
    {
        // Volume function with a sharp step at the middle of the Feret interval: a single
        // lamella's volume is (almost) either 0 or the whole cell, so the 50 % target can
        // never be met within the 5 % tolerance.
        var values = Enumerable.Range(0, 1000).Select(i => i < 500 ? 0.0 : 1.0).ToArray();
        var cell = new Cell(
            cid: 1, generator: [0.5, 0.5, 0.5], radius: 0.1, a: 0.0, b: 1.0,
            volumeFraction: 0.5, twinningNormal: [0, 0, 1], twinningPropensity: 1.0,
            volumeFunction: values)
        {
            MinDistanceFromEndpoints = 0.1,
            MinLamellaWidth = 0.1,
            MinDistanceAmongLamellae = 0.5, // leaves room for one lamella only
            MaxLamellaWidth = 0.3,
            GrowthRates = [1.0, 1.0, 1.0],
            IsInner = true,
        };

        // A vanishing maxFeret drives the Poisson rate to infinity, so the main loop
        // always asks for max_lamellae = 3 lamellae, which never fit: only the
        // single-lamella fallback can produce candidates.
        var lamellae = DeterministicHelpers.Grow(
            cell, new Xoshiro256StarStar(3), maxAttempts: 5, maxLamellae: 3,
            maxFeret: 1e-9, solutionTolerance: 0.05, fixedNumPoints: true);

        var lamella = Assert.Single(lamellae);
        double target = cell.Volume * cell.VolumeFraction;
        Assert.True(Math.Abs(lamella.Volume - target) > 0.05 * target,
            $"expected an out-of-tolerance fallback, got volume {lamella.Volume} for target {target}");
    }
}
