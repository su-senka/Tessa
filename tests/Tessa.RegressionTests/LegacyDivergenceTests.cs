using Tessa.Config;
using Tessa.Infra;
using Tessa.Solver;

namespace Tessa.RegressionTests;

// The C# solver intentionally keeps three behaviours inherited from the python-legacy
// port that differ from the original Lamella-2.2_ code (decision of 2026-10-11: the
// current C# behaviour is the reference). These tests pin each one explicitly so they
// can only change on purpose.
//
//   D1  max-width bound divides the end distances by the growth rates: (p0 − a − ξ)/θ₀ and
//       (b − ξ − p_last)/θ_last (original: p0 − a − ξ and b − ξ − p_last). python-legacy
//       had p0 − a − ξ/θ₀ and b − ξ − p_last/θ_last, an operator-precedence slip fixed on
//       2026-12-31. Pinned by D1_EndLamellaeKeepTheMinimumDistance and the "variant"
//       snapshots, which use θ₀ = 1.3 and θ_last = 1.2. The reachable-volume check likewise uses
//       the half-widths θ_j·w (original: w), pinned by D1_ReachableVolumeUsesTheGrowthRates.
//   D2  attempt budgets: 100 × max_lamellae_per_cell outer attempts and 100 000 point
//       placement attempts (original: 10 000 and 10 000). Pinned below and by snapshots.
//   D3  when only the single-lamella fallback finds candidates, the best one is returned
//       even outside the tolerance (original: returns no lamellae).
public class LegacyDivergenceTests
{
    [Fact]
    public void D1_EndLamellaeKeepTheMinimumDistance()
    {
        // Linear volume function on a Feret interval away from the origin, as in a real
        // tessellation: the python-legacy bound b − ξ − p_last/θ_last depends on where the
        // interval lies and here lets the last lamella reach the cell end.
        var values = Enumerable.Range(0, 1000).Select(i => i / 999.0).ToArray();
        const double a = 2.0, b = 3.0, xi = 0.05;

        for (int seed = 1; seed <= 20; seed++)
        {
            var cell = new Cell(
                cid: 1, generator: [2.5, 0.5, 0.5], radius: 0.1, a: a, b: b,
                volumeFraction: 0.3, twinningNormal: [1, 0, 0], twinningPropensity: 1.0,
                volumeFunction: values)
            {
                MinDistanceFromEndpoints = xi,
                MinLamellaWidth = 0.01,
                MinDistanceAmongLamellae = 0.05,
                MaxLamellaWidth = 0.3,
                GrowthRates = [1.3, 1.0, 1.2],
                IsInner = true,
            };

            var lamellae = DeterministicHelpers.Grow(
                cell, new Xoshiro256StarStar(seed), maxAttempts: 50, maxLamellae: 3,
                maxFeret: 0.3, solutionTolerance: 0.05, fixedNumPoints: true);

            Assert.NotEmpty(lamellae);
            var first = lamellae.MinBy(l => l.Center)!;
            var last = lamellae.MaxBy(l => l.Center)!;
            Assert.True(first.Center - first.Width >= a + xi - 1e-12,
                $"seed {seed}: first lamella starts at {first.Center - first.Width}, below {a + xi}");
            Assert.True(last.Center + last.Width <= b - xi + 1e-12,
                $"seed {seed}: last lamella ends at {last.Center + last.Width}, above {b - xi}");
        }
    }

    // Three lamellae with θ = 1.5 need at least 3 · 2 · 1.5 · 0.03 = 0.27 of the grain, more
    // than the 0.2 target. Checked on w alone (Lamella-2.2) the range seems to reach 0.18, so
    // the attempt is accepted and its best width misses the target by 35 %; checked on θ·w it
    // is rejected and the single-lamella fallback meets the tolerance.
    [Theory]
    [InlineData(PlacementRules.Tessa)]
    [InlineData(PlacementRules.Lamella22)]
    public void D1_ReachableVolumeUsesTheGrowthRates(PlacementRules rules)
    {
        var values = Enumerable.Range(0, 1000).Select(i => i / 999.0).ToArray();
        for (int seed = 1; seed <= 10; seed++)
        {
            var cell = new Cell(
                cid: 1, generator: [0.5, 0.5, 0.5], radius: 0.1, a: 0.0, b: 1.0,
                volumeFraction: 0.2, twinningNormal: [1, 0, 0], twinningPropensity: 1.0,
                volumeFunction: values)
            {
                MinDistanceFromEndpoints = 0.05,
                MinLamellaWidth = 0.03,
                MinDistanceAmongLamellae = 0.05,
                MaxLamellaWidth = 0.3,
                GrowthRates = [1.5, 1.5, 1.5],
                IsInner = true,
            };

            var lamellae = DeterministicHelpers.Grow(
                cell, new Xoshiro256StarStar(seed), maxAttempts: 20, maxLamellae: 3,
                maxFeret: 1.0, solutionTolerance: 0.05, rules: rules, countLaw: (_, _) => 3);

            double volume = DeterministicHelpers.VolumeOfLamellae(
                cell, lamellae.Select(l => l.Center).ToList(), lamellae.Select(l => l.Width).ToList());
            if (rules == PlacementRules.Tessa)
            {
                Assert.Single(lamellae);
                Assert.InRange(volume, 0.2 * 0.95, 0.2 * 1.05);
            }
            else
            {
                Assert.Equal(3, lamellae.Count);
                Assert.True(volume > 0.2 * 1.3, $"seed {seed}: {volume}");
            }
        }
    }

    [Theory]
    [InlineData(1, 1.0)] // a single lamella is the first one: θ₁ = 1, not the list's last 1.2
    [InlineData(2, 1.2)]
    [InlineData(3, 1.2)]
    public void D1_EndBoundsUseTheRatesOfTheOuterLamellae(int m, double thetaLast)
    {
        var cell = new Cell(
            cid: 1, generator: [0.5, 0.5, 0.5], radius: 0.1, a: 0.0, b: 1.0,
            volumeFraction: 0.3, twinningNormal: [1, 0, 0], twinningPropensity: 1.0,
            volumeFunction: Enumerable.Range(0, 101).Select(i => i / 100.0).ToArray())
        {
            MinDistanceFromEndpoints = 0.05,
            GrowthRates = [1.0, 1.2, 1.2],
        };
        var points = Enumerable.Range(0, m).Select(i => 0.2 + 0.3 * i).ToList();

        Assert.Equal((points[0] - 0.05) / 1.0,
            DeterministicHelpers.FirstLamellaBound(cell, points, PlacementRules.Tessa), 12);
        Assert.Equal((1.0 - 0.05 - points[^1]) / thetaLast,
            DeterministicHelpers.LastLamellaBound(cell, points, PlacementRules.Tessa), 12);
    }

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
