using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.Geometry;
using Tessa.Infra;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.Runner;

// LamellaOptions.TerminationShare: lamellae that end inside their grain. After the solver has
// placed every grain's slabs, each lamella terminates with probability q: it keeps the part of
// its slab with t · (x − g) ≤ τ, t a random unit vector in the lamella plane and τ at a fraction
// λ ~ U(min, max) of the slab's extent along t in the grain (the lamella grew from the grain
// boundary at the low end and stopped).
//
// Compensation "widen" restores the grain's twinned volume (the exact volume the uncut slabs
// had in the whole grain) in two stages, each solved by bisection:
//   1. the terminated lamellae widen, each end moving a common fraction of the way to its
//      bound: the middle of the free space to the neighbouring lamella (after
//      min_distance_among_lamellae) or the grain's end less min_distance_from_endpoints; the
//      other lamellae keep their place and width;
//   2. if fully widened lamellae still hold too little, their ends move a common fraction of
//      the way to the far side of the grain (the realised length fraction then exceeds the
//      drawn λ; run.json reports grains_with_ends_moved and mean_length_fraction).
// At the end of stage 2 the lamellae are whole slabs at least as wide as before, so the target
// is always met. Compensation "none" keeps the solver's widths and loses the cut-off volume.
//
// Random numbers come from the run seed's generator jumped (cells + 2) times, so the solver's
// draws are those of the reference model and a seed reproduces the run.
internal static class Terminations
{
    private const int Bisections = 50;

    internal sealed record Result(int Lamellae, int Terminated, int GrainsWidened, int GrainsExtended, int GrainsShort,
        double MaxShortfall, double MaxWidening, double MeanLength)
    {
        public JsonObject ToJson() => new()
        {
            ["lamellae"] = Lamellae,
            ["terminated"] = Terminated,
            ["grains_widened"] = GrainsWidened,
            ["grains_with_ends_moved"] = GrainsExtended,
            ["grains_short_of_volume"] = GrainsShort,
            ["max_relative_shortfall"] = MaxShortfall,
            ["max_widening"] = MaxWidening,
            ["mean_length_fraction"] = double.IsNaN(MeanLength) ? null : MeanLength,
        };
    }

    // The full Laguerre cells of the given grains (not clipped to the cube).
    internal static Dictionary<int, ConvexPolyhedron> FullCells(SimulationInputs inputs, IEnumerable<int> indices)
    {
        var laguerre = LaguerreCells.Compute(inputs.Generators, inputs.Radii);
        var generators = inputs.Generators.Select(g => (IReadOnlyList<double>)g).ToList();
        return indices.Distinct().ToDictionary(i => i,
            i => ConvexPolyhedron.LaguerreCell(generators, inputs.Radii, i, laguerre.NeighborsOf(i).ToArray()));
    }

    internal static Xoshiro256StarStar Stream(int seed, int cells, int offset)
    {
        var rng = new Xoshiro256StarStar(seed);
        for (int i = 0; i < cells + offset; i++) rng.Jump();
        return rng;
    }

    public static Result Apply(SimulationInputs inputs, IReadOnlyList<Cell> cells, LamellaOptions options, int seed)
    {
        var rng = Stream(seed, cells.Count, 2);
        var twinned = Enumerable.Range(0, cells.Count).Where(i => cells[i].Lamellae.Count > 0).ToList();
        var full = FullCells(inputs, twinned);
        int lamellae = 0, terminated = 0, widened = 0, extended = 0, shortGrains = 0;
        double maxShort = 0, maxWidening = 1, lengthSum = 0;
        foreach (int i in twinned)
        {
            var cell = cells[i];
            var grain = full[i];
            var n = Vec3.From(cell.TwinningNormal).Normalized();
            var g = Vec3.From(cell.Generator);
            var (e1, e2) = PlaneBasis(n);
            var cuts = new LamellaTermination?[cell.Lamellae.Count];
            for (int j = 0; j < cell.Lamellae.Count; j++)
            {
                var l = cell.Lamellae[j];
                if (rng.NextDouble() >= options.TerminationShare) continue;
                double phi = 2 * Math.PI * rng.NextDouble();
                double lambda = options.TerminationMinLength + (options.TerminationMaxLength - options.TerminationMinLength) * rng.NextDouble();
                var t = Math.Cos(phi) * e1 + Math.Sin(phi) * e2;
                var (lo, hi) = grain.Slab(n, g, l.Center - l.Width, l.Center + l.Width).Extent(t, g);
                if (double.IsNaN(lo)) continue;
                cuts[j] = new LamellaTermination([t.X, t.Y, t.Z], lo + lambda * (hi - lo));
            }
            lamellae += cell.Lamellae.Count;
            int cutCount = cuts.Count(c => c is not null);
            if (cutCount == 0) continue;
            terminated += cutCount;

            double target = cell.Lamellae.Sum(l => grain.Slab(n, g, l.Center - l.Width, l.Center + l.Width).Volume());
            var (lower, upper) = Bounds(cell);
            // Stage 1: the terminated lamellae grow, each end the fraction s of the way to its
            // bound. Stage 2 (when that isn't enough): at their bounds, their ends move the
            // fraction s of the way to the far side of the widened slab. At s = 1 they are whole
            // slabs wider than before, so the target is always reached.
            Lamella Grown(int j, int stage, double s)
            {
                var l = cell.Lamellae[j];
                if (cuts[j] is not { } cut) return l;
                if (stage == 1 && s == 0) return l with { Termination = cut };
                double f = stage == 1 ? s : 1;
                double a = l.Center - l.Width + f * (lower[j] - (l.Center - l.Width));
                double b = l.Center + l.Width + f * (upper[j] - (l.Center + l.Width));
                double offset = cut.Offset;
                if (stage == 2)
                {
                    var (_, far) = grain.Slab(n, g, a, b).Extent(Vec3.From(cut.Direction), g);
                    offset += s * (far - offset);
                }
                return new Lamella((a + b) / 2, (b - a) / 2, 0) { Termination = cut with { Offset = offset } };
            }
            double Held(int stage, double s) => cell.Lamellae.Select((_, j) =>
            {
                var l = Grown(j, stage, s);
                return PieceVolume(grain, n, g, l.Center, l.Width, l.Termination);
            }).Sum();
            int stageUsed = 1;
            double growth = 0;
            if (options.TerminationCompensation == TerminationCompensation.Widen && Held(1, 0) < target)
            {
                widened++;
                if (Held(1, 1) >= target) growth = Solve(x => Held(1, x) - target);
                else
                {
                    stageUsed = 2;
                    extended++;
                    growth = Held(2, 1) <= target ? 1 : Solve(x => Held(2, x) - target);
                }
            }
            double held = Held(stageUsed, growth);
            double shortfall = target > 0 ? (target - held) / target : 0;
            if (shortfall > 1e-6)
            {
                shortGrains++;
                maxShort = Math.Max(maxShort, shortfall);
            }
            cell.Lamellae = cell.Lamellae.Select((l, j) =>
            {
                if (cuts[j] is null) return l;
                var grown = Grown(j, stageUsed, growth);
                maxWidening = Math.Max(maxWidening, grown.Width / l.Width);
                var t = Vec3.From(grown.Termination!.Direction);
                var (lo, hi) = grain.Slab(n, g, grown.Center - grown.Width, grown.Center + grown.Width).Extent(t, g);
                lengthSum += hi > lo ? (grown.Termination.Offset - lo) / (hi - lo) : 1;
                return grown with { Volume = PieceVolume(grain, n, g, grown.Center, grown.Width, grown.Termination) };
            }).ToList();
        }
        return new Result(lamellae, terminated, widened, extended, shortGrains, maxShort, maxWidening,
            terminated > 0 ? lengthSum / terminated : double.NaN);
    }

    // The exact volume of a lamella (slab |n · (x − g) − c| ≤ w, cut by its termination) in the grain.
    internal static double PieceVolume(ConvexPolyhedron grain, Vec3 n, Vec3 g, double c, double w, LamellaTermination? cut)
    {
        var slab = grain.Slab(n, g, c - w, c + w);
        if (cut is not null) slab = slab.Below(Vec3.From(cut.Direction), g, cut.Offset);
        return slab.Volume();
    }

    // The twinned volume of a grain's lamellae in the polyhedron (the whole grain or its part in
    // the cube), lamellae assumed disjoint.
    internal static double TwinnedVolume(ConvexPolyhedron grain, Cell cell) =>
        cell.Lamellae.Sum(l => PieceVolume(grain, Vec3.From(cell.TwinningNormal).Normalized(), Vec3.From(cell.Generator), l.Center, l.Width, l.Termination));

    // How far each lamella may grow: to the middle of the free space to its neighbours (after
    // min_distance_among_lamellae) and to the grain's ends less min_distance_from_endpoints.
    private static (double[] Lower, double[] Upper) Bounds(Cell cell)
    {
        var ls = cell.Lamellae;
        var order = Enumerable.Range(0, ls.Count).OrderBy(j => ls[j].Center).ToArray();
        var lower = new double[ls.Count];
        var upper = new double[ls.Count];
        for (int k = 0; k < order.Length; k++)
        {
            var l = ls[order[k]];
            double lo = l.Center - l.Width, hi = l.Center + l.Width;
            if (k == 0) lower[order[k]] = Math.Min(lo, cell.A + cell.MinDistanceFromEndpoints);
            else
            {
                var p = ls[order[k - 1]];
                double free = Math.Max(0, lo - (p.Center + p.Width) - cell.MinDistanceAmongLamellae);
                lower[order[k]] = lo - free / 2;
            }
            if (k == order.Length - 1) upper[order[k]] = Math.Max(hi, cell.B - cell.MinDistanceFromEndpoints);
            else
            {
                var q = ls[order[k + 1]];
                double free = Math.Max(0, (q.Center - q.Width) - hi - cell.MinDistanceAmongLamellae);
                upper[order[k]] = hi + free / 2;
            }
        }
        return (lower, upper);
    }

    // The root in [0, 1] of an increasing f with f(0) < 0 ≤ f(1), by bisection.
    private static double Solve(Func<double, double> f)
    {
        double a = 0, b = 1;
        for (int k = 0; k < Bisections; k++)
        {
            double mid = (a + b) / 2;
            if (f(mid) < 0) a = mid;
            else b = mid;
        }
        return (a + b) / 2;
    }

    // An orthonormal basis of the plane perpendicular to n.
    internal static (Vec3, Vec3) PlaneBasis(Vec3 n)
    {
        var e1 = (Math.Abs(n.X) < 0.9 ? Vec3.Cross(n, new Vec3(1, 0, 0)) : Vec3.Cross(n, new Vec3(0, 1, 0))).Normalized();
        return (e1, Vec3.Cross(n, e1));
    }
}
