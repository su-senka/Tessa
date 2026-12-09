using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.Crystallography;
using Tessa.Geometry;
using Tessa.Solver;

namespace Tessa.Runner;

// LamellaOptions.SecondFamilyProbability: a second twin family. After the solver has placed
// every grain's lamellae (its first variant, the largest Schmid factor), each twinned grain
// gets, with probability p, lamellae of its second-best variant (variant rank 1): parallel
// slabs along that variant's normal n₂ that exist only in the grain's matrix, between the
// first family's lamellae (where they would cross a first-family lamella, the first family
// stays). Every piece is then a matrix layer ∩ a slab along n₂, so it stays convex.
//
// The grain's twinned volume V (the exact volume of its first family in the whole Laguerre
// cell) is shared: the first family's widths shrink by a common factor to hold (1 − share) V,
// and the second family, as many lamellae as the first, centred by random sequential
// adsorption along n₂ with the grain's hard core (min_distance_among_lamellae and
// min_distance_from_endpoints, scaled to the grain's extent along n₂), gets a common
// half-width that holds share · V. If the second family can't hold that much between its
// hard-core limits, the first family takes back the rest, so V is always kept.
//
// Random numbers come from the run seed's generator jumped (cells + 3) times.
internal static class SecondFamilies
{
    private const int Bisections = 50;
    private const int Attempts = 1000;
    private const double Unbounded = 1e3;

    internal sealed record Result(int TwinnedGrains, int Grains, int Lamellae, int GrainsShort, double MeanShare)
    {
        public JsonObject ToJson() => new()
        {
            ["twinned_grains"] = TwinnedGrains,
            ["grains_with_second_family"] = Grains,
            ["second_family_lamellae"] = Lamellae,
            ["grains_short_of_share"] = GrainsShort,
            ["mean_second_family_share"] = Grains > 0 ? MeanShare : null,
        };
    }

    public static Result Apply(SimulationInputs inputs, IReadOnlyList<Cell> cells, LamellaOptions options,
        TwinningParameters second, int seed)
    {
        var rng = Terminations.Stream(seed, cells.Count, 3);
        var twinned = Enumerable.Range(0, cells.Count).Where(i => cells[i].Lamellae.Count > 0).ToList();
        var full = Terminations.FullCells(inputs, twinned);
        int grains = 0, lamellae = 0, shortGrains = 0;
        double shareSum = 0;
        foreach (int i in twinned)
        {
            var cell = cells[i];
            if (rng.NextDouble() >= options.SecondFamilyProbability) continue;
            var grain = full[i];
            var n1 = Vec3.From(cell.TwinningNormal).Normalized();
            var n2 = Vec3.From(second.Normals[i]).Normalized();
            var g = Vec3.From(cell.Generator);
            if (Math.Abs(Vec3.Dot(n1, n2)) > 0.999) continue;

            double total = Terminations.TwinnedVolume(grain, cell);
            if (!(total > 0)) continue;
            var first = cell.Lamellae;
            double First(double s) => first.Sum(l => grain.Slab(n1, g, l.Center - s * l.Width, l.Center + s * l.Width).Volume());

            // Centres along n₂ with the grain's hard core, scaled to its extent along n₂.
            var (a2, b2) = grain.Extent(n2, g);
            double length = Math.Abs(cell.B - cell.A);
            double scale = (b2 - a2) / length;
            double end = cell.MinDistanceFromEndpoints * scale, gap = cell.MinDistanceAmongLamellae * scale;
            int m = first.Count;
            var centres = Centres(m, a2 + end, b2 - end, gap, rng);
            if (centres.Count == 0) continue;
            double wMax = double.PositiveInfinity;
            wMax = Math.Min(wMax, centres[0] - (a2 + end));
            wMax = Math.Min(wMax, b2 - end - centres[^1]);
            for (int k = 1; k < centres.Count; k++)
                wMax = Math.Min(wMax, (centres[k] - centres[k - 1] - gap) / 2);
            if (!(wMax > 0)) continue;

            List<Lamella> Shrunk(double s) => first.Select(l => l with { Width = s * l.Width }).ToList();
            double Second(List<Lamella> firstFamily, double w) =>
                centres.Sum(c => PieceVolume(grain, n1, n2, g, firstFamily, c, w));

            // The first family shrinks to (1 − share) V; the second solves for share · V.
            double target2 = options.SecondFamilyShare * total;
            double s1 = Solve(0, 1, s => First(s) - (total - target2));
            var shrunk = Shrunk(s1);
            double w2;
            if (Second(shrunk, wMax) <= target2)
            {
                // Not enough room: the second family at its limit, the first takes back the rest.
                w2 = wMax;
                s1 = Solve(s1, 1, s => First(s) + Second(Shrunk(s), w2) - total);
                shrunk = Shrunk(s1);
                if (Second(shrunk, w2) < target2 * (1 - 1e-6)) shortGrains++;
            }
            else
                w2 = Solve(0, wMax, w => Second(shrunk, w) - target2);

            cell.Lamellae = shrunk.Select(l => l with { Volume = cell.SlabVolume(l.Center, l.Width) }).ToList();
            var family = centres.Select(c => new Lamella(c, w2, PieceVolume(grain, n1, n2, g, cell.Lamellae, c, w2))).ToList();
            cell.SecondFamily = new SecondTwinFamily(second.Normals[i], second.LamellaOrientations[i], second.Strains[i]) { Lamellae = family };
            grains++;
            lamellae += family.Count;
            shareSum += family.Sum(l => l.Volume) / total;
        }
        return new Result(twinned.Count, grains, lamellae, shortGrains, grains > 0 ? shareSum / grains : 0);
    }

    // The matrix layers of a grain along n (between its lamellae), as (lower, upper) in t.
    internal static List<(double Lower, double Upper)> MatrixLayers(IReadOnlyList<Lamella> lamellae)
    {
        var sorted = lamellae.OrderBy(l => l.Center).ToList();
        var layers = new List<(double, double)>(sorted.Count + 1);
        double lower = -Unbounded;
        foreach (var l in sorted)
        {
            layers.Add((lower, l.Center - l.Width));
            lower = l.Center + l.Width;
        }
        layers.Add((lower, Unbounded));
        return layers;
    }

    // The volume of a second-family lamella (centre c, half-width w along n₂) in the grain's
    // matrix (outside the first family's lamellae along n₁).
    internal static double PieceVolume(ConvexPolyhedron grain, Vec3 n1, Vec3 n2, Vec3 g, IReadOnlyList<Lamella> firstFamily, double c, double w)
    {
        var slab = grain.Slab(n2, g, c - w, c + w);
        if (slab.IsEmpty) return 0;
        return MatrixLayers(firstFamily).Sum(m => slab.Slab(n1, g, m.Lower, m.Upper).Volume());
    }

    // The second family's twinned volume in the polyhedron (the whole grain or its part in the cube).
    internal static double Volume(ConvexPolyhedron grain, Cell cell)
    {
        if (cell.SecondFamily is not { } f) return 0;
        var n1 = Vec3.From(cell.TwinningNormal).Normalized();
        var n2 = Vec3.From(f.Normal).Normalized();
        var g = Vec3.From(cell.Generator);
        return f.Lamellae.Sum(l => PieceVolume(grain, n1, n2, g, cell.Lamellae, l.Center, l.Width));
    }

    // m centres in [lo, hi] more than gap apart: random sequential adsorption, evenly spaced
    // when that fails; empty when they don't fit.
    private static List<double> Centres(int m, double lo, double hi, double gap, Tessa.Infra.Xoshiro256StarStar rng)
    {
        if (hi - lo < (m - 1) * gap || hi <= lo) return [];
        var points = new List<double>(m);
        for (int attempt = 0; attempt < Attempts && points.Count < m; attempt++)
        {
            double candidate = lo + rng.NextDouble() * (hi - lo);
            if (points.All(p => Math.Abs(candidate - p) > gap)) points.Add(candidate);
        }
        if (points.Count < m)
            points = Enumerable.Range(0, m).Select(k => m == 1 ? (lo + hi) / 2 : lo + k * (hi - lo) / (m - 1)).ToList();
        points.Sort();
        return points;
    }

    // The root of an increasing f in [a, b] by bisection (b when f(b) ≤ 0, a when f(a) ≥ 0).
    private static double Solve(double a, double b, Func<double, double> f)
    {
        if (f(b) <= 0) return b;
        if (f(a) >= 0) return a;
        for (int k = 0; k < Bisections; k++)
        {
            double mid = (a + b) / 2;
            if (f(mid) < 0) a = mid;
            else b = mid;
        }
        return (a + b) / 2;
    }
}
