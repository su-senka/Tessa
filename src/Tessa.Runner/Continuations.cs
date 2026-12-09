using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.Crystallography;
using Tessa.Geometry;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.Runner;

// LamellaOptions.ContinuationProbability: lamellae that continue across grain boundaries.
// After the solver has placed every grain's lamellae, the boundaries between two twinned grains
// whose cubic disorientation is below ContinuationMaxDisorientation are visited in random
// order. With probability p, one grain's lamella with the largest trace on the shared face is
// continued into the other grain: the other grain's lamella nearest to it moves (centre only)
// so that its slab passes through the centre of that trace, and the moved grain's widths are
// rescaled by a common factor (bisection on the solver's volume function) to hold its twinned
// volume again. A move that breaks the grain's hard core (min_distance_among_lamellae between
// lamellae, min_distance_from_endpoints to its ends) or can't hold the volume is rejected.
// Each grain takes part in one continuation at most, so a later move doesn't undo an earlier
// one. The boundaries are those of CellPolyhedra (inside the cube), the disorientation the one
// the neighbour-coupling prototypes use. Lamellae stay slabs, so the Neper export is unchanged.
//
// Random numbers come from the run seed's generator jumped (cells + 4) times.
internal static class Continuations
{
    private const int Bisections = 50;

    internal sealed record Result(int EligibleBoundaries, int Drawn, int Continued, int Rejected)
    {
        public JsonObject ToJson() => new()
        {
            ["eligible_boundaries"] = EligibleBoundaries,
            ["drawn"] = Drawn,
            ["continued"] = Continued,
            ["rejected"] = Rejected,
        };
    }

    public static Result Apply(SimulationInputs inputs, IReadOnlyList<Cell> cells, LamellaOptions options, int seed)
    {
        var rng = Terminations.Stream(seed, cells.Count, 4);
        var polyhedra = CellPolyhedra.Compute(inputs.Generators, inputs.Radii);
        var matrices = inputs.Orientations.Select(CubicDisorientation.Matrix).ToArray();
        var faces = new List<(int A, int B, Vec3[] Polygon)>();
        for (int i = 0; i < cells.Count; i++)
        {
            if (cells[i].Lamellae.Count == 0 || polyhedra.IsEmpty(i)) continue;
            var vertices = polyhedra.VerticesOf(i);
            foreach (var (neighbor, local) in polyhedra.FacesOf(i))
            {
                if (neighbor <= i || cells[neighbor].Lamellae.Count == 0) continue;
                double angle = CubicDisorientation.Angle(matrices[i], matrices[neighbor]) * 180 / Math.PI;
                if (angle >= options.ContinuationMaxDisorientation) continue;
                var polygon = new Vec3[local.Length];
                for (int v = 0; v < local.Length; v++)
                    polygon[v] = new Vec3(vertices[3 * local[v]], vertices[3 * local[v] + 1], vertices[3 * local[v] + 2]);
                faces.Add((i, neighbor, polygon));
            }
        }
        // Random order (Fisher–Yates).
        for (int k = faces.Count - 1; k > 0; k--)
        {
            int r = (int)(rng.NextDouble() * (k + 1));
            (faces[k], faces[r]) = (faces[r], faces[k]);
        }

        var used = new bool[cells.Count];
        int drawn = 0, continued = 0, rejected = 0;
        foreach (var (a, b, polygon) in faces)
        {
            if (used[a] || used[b]) continue;
            if (rng.NextDouble() >= options.ContinuationProbability) continue;
            drawn++;
            // The lamella to continue is on the side drawn first; the other grain moves.
            bool fromA = rng.NextDouble() < 0.5;
            int source = fromA ? a : b, target = fromA ? b : a;
            var trace = LargestTrace(cells[source], polygon);
            if (trace is null || !Continue(cells[target], trace.Value))
            {
                rejected++;
                continue;
            }
            used[a] = used[b] = true;
            continued++;
        }
        return new Result(faces.Count, drawn, continued, rejected);
    }

    // The centre of the largest trace of the grain's lamellae on the face (null when none crosses it).
    private static Vec3? LargestTrace(Cell cell, Vec3[] face)
    {
        var n = Vec3.From(cell.TwinningNormal).Normalized();
        double origin = Vec3.Dot(n, Vec3.From(cell.Generator));
        double best = 0;
        Vec3? centre = null;
        foreach (var l in cell.Lamellae)
        {
            var part = ConvexPolyhedron.ClipPolygon(face, n, origin + l.Center + l.Width);
            if (part.Length >= 3) part = ConvexPolyhedron.ClipPolygon(part, -n, -(origin + l.Center - l.Width));
            if (part.Length < 3) continue;
            double area = Vec3.Newell(part).Length / 2;
            if (area <= best) continue;
            best = area;
            centre = part.Aggregate(Vec3.Zero, (s, p) => s + p) / part.Length;
        }
        return centre;
    }

    // Moves the grain's lamella nearest to the point so its slab passes through it, and rescales
    // the widths to keep the twinned volume. False (and nothing changed) when the hard core or
    // the volume can't be kept.
    internal static bool Continue(Cell cell, Vec3 point)
    {
        double t = Vec3.Dot(Vec3.From(cell.TwinningNormal).Normalized(), point - Vec3.From(cell.Generator));
        int nearest = Enumerable.Range(0, cell.Lamellae.Count).MinBy(j => Math.Abs(cell.Lamellae[j].Center - t));
        var moved = cell.Lamellae.Select((l, j) => j == nearest ? l with { Center = t } : l).OrderBy(l => l.Center).ToList();
        double target = cell.Lamellae.Sum(l => l.Volume);
        double max = MaxScale(cell, moved);
        double Held(double s) => moved.Sum(l => cell.SlabVolume(l.Center, s * l.Width));
        if (!(max >= 1e-9) || Held(max) < target) return false;
        double lo = 0, hi = max;
        for (int k = 0; k < Bisections; k++)
        {
            double mid = (lo + hi) / 2;
            if (Held(mid) < target) lo = mid;
            else hi = mid;
        }
        double scale = (lo + hi) / 2;
        cell.Lamellae = moved.Select(l => new Lamella(l.Center, scale * l.Width, cell.SlabVolume(l.Center, scale * l.Width))).ToList();
        return true;
    }

    // The largest common width factor that keeps the hard core (0 when the centres break it).
    private static double MaxScale(Cell cell, List<Lamella> sorted)
    {
        double max = Math.Min(
            (sorted[0].Center - cell.A - cell.MinDistanceFromEndpoints) / sorted[0].Width,
            (cell.B - cell.MinDistanceFromEndpoints - sorted[^1].Center) / sorted[^1].Width);
        for (int k = 1; k < sorted.Count; k++)
            max = Math.Min(max, (sorted[k].Center - sorted[k - 1].Center - cell.MinDistanceAmongLamellae) / (sorted[k].Width + sorted[k - 1].Width));
        if (cell.MaxLamellaWidth > 0)
            max = Math.Min(max, cell.MaxLamellaWidth / sorted.Max(l => l.Width));
        return Math.Max(0, max);
    }
}
