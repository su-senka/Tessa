using Tessa.Config;
using Tessa.Geometry;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.Runner;

// LamellaOptions.Nucleation: where along its twinning normal a grain's lamellae are drawn.
// Boundary: density ∝ the area of the grain's faces per unit t (the grain-boundary area in a
// thin slab at t); TripleJunction: ∝ the length of its edges per unit t. Measured on the full
// Laguerre cell; faces and edges on the padded domain box (not grain boundaries) don't count.
// The result is Cell.NucleationCdf over Bins equal bins of the cell's Feret interval [A, B].
internal static class NucleationSites
{
    public const int Bins = 128;

    private const double OnBox = 1e-9;

    public static void Assign(SimulationInputs inputs, IReadOnlyList<Cell> cells, LamellaNucleation kind)
    {
        var indices = Enumerable.Range(0, cells.Count).Where(i => cells[i].VolumeFraction > 0).ToList();
        var full = Terminations.FullCells(inputs, indices);
        foreach (int i in indices)
        {
            var c = cells[i];
            c.NucleationCdf = Cdf(full[i], Vec3.From(c.TwinningNormal).Normalized(), Vec3.From(c.Generator), c.A, c.B, kind);
        }
    }

    // The cumulative share of sites below each bin's upper edge (null when there are none).
    public static double[]? Cdf(ConvexPolyhedron grain, Vec3 n, Vec3 g, double a, double b, LamellaNucleation kind,
        double padding = FeretGeometry.DefaultDomainPadding)
    {
        var below = new double[Bins];
        for (int k = 0; k < Bins; k++)
        {
            double t = a + (k + 1) * (b - a) / Bins;
            below[k] = kind == LamellaNucleation.TripleJunction ? EdgeLength(grain, n, g, t, padding) : FaceArea(grain, n, g, t, padding);
        }
        double total = kind == LamellaNucleation.TripleJunction
            ? EdgeLength(grain, n, g, double.PositiveInfinity, padding)
            : FaceArea(grain, n, g, double.PositiveInfinity, padding);
        if (!(total > 0)) return null;
        for (int k = 0; k < Bins; k++) below[k] = Math.Min(1, below[k] / total);
        below[^1] = 1;
        return below;
    }

    // The area of the grain's boundary faces with n · (x − g) ≤ t.
    private static double FaceArea(ConvexPolyhedron grain, Vec3 n, Vec3 g, double t, double padding)
    {
        double area = 0;
        foreach (var face in grain.Faces)
        {
            if (OnSameBoxPlane(face, padding)) continue;
            var part = double.IsPositiveInfinity(t) ? face : ConvexPolyhedron.ClipPolygon(face, n, Vec3.Dot(n, g) + t);
            if (part.Length >= 3) area += Vec3.Newell(part).Length / 2;
        }
        return area;
    }

    // The length of the grain's edges between boundary faces with n · (x − g) ≤ t.
    private static double EdgeLength(ConvexPolyhedron grain, Vec3 n, Vec3 g, double t, double padding)
    {
        double length = 0;
        foreach (var (p, q) in grain.Edges())
        {
            if (OnSameBoxPlane([p, q], padding)) continue;
            double sp = Vec3.Dot(n, p - g), sq = Vec3.Dot(n, q - g);
            double full = (q - p).Length;
            if (double.IsPositiveInfinity(t) || (sp <= t && sq <= t)) length += full;
            else if (sp < t || sq < t)
                length += full * (t - Math.Min(sp, sq)) / Math.Abs(sq - sp);
        }
        return length;
    }

    // All points on one plane of the padded domain box.
    private static bool OnSameBoxPlane(IReadOnlyList<Vec3> points, double padding)
    {
        double lo = -padding, hi = 1 + padding;
        bool On(Func<Vec3, double> c, double v) => points.All(p => Math.Abs(c(p) - v) <= OnBox);
        return On(p => p.X, lo) || On(p => p.X, hi) || On(p => p.Y, lo) || On(p => p.Y, hi) || On(p => p.Z, lo) || On(p => p.Z, hi);
    }
}
