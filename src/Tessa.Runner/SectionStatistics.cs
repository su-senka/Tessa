using Tessa.Crystallography;
using Tessa.Geometry;

namespace Tessa.Runner;

// What a planar section (an EBSD map) of a finished run shows, from its exact nested geometry:
// per grain section its area, equivalent circle diameter and twinned area fraction, and per
// lamella section its apparent thickness (the band's width across its trace in the plane).
// Planes are random: a uniform direction through a uniform point of the core [¼, ¾]³. Grain
// sections touching the cube's faces are flagged (an EBSD map drops grains cut by its edge).
//
// The trace statistics tell the lamella model options apart (docs/03-model-options.md):
//   * where each trace ends: on the grain section's boundary, on a trace of another twin
//     family, or inside the grain (only terminating lamellae end inside);
//   * the coefficient of variation of the gaps between the centres of parallel traces in a
//     grain section (spacing process; all traces of a family are stretched by the same
//     1 / sin of their inclination, so the ratios of the gaps are those in 3D);
//   * the number of traces per twinned section against its size (count law);
//   * the share of twinned sections with traces of two twin families.
public static partial class SectionStatistics
{
    private const double OnWall = 1e-9;

    // Distance below which a trace's end counts as lying on a boundary or another trace.
    private const double OnBoundary = 1e-9;

    // Traces whose centres are this close across the trace are parts of one lamella.
    private const double SameTrace = 1e-9;

    // Traces of lamellae this close to the section plane (sine of the angle) have no ends.
    private const double MinSine = 1e-3;

    // EndsInside: trace ends inside the grain section; EndsAtTwin: ends on a trace of another
    // twin family; TracesEndingInside: traces with at least one end inside; GapCv: the CV of the
    // gaps between the centres of parallel traces (NaN with fewer than three); Families: the
    // twin families with a trace in the section.
    public sealed record GrainSection(int Plane, int Cell, double Area, double EquivalentDiameter,
        double TwinnedFraction, int Lamellae, bool OnEdge)
    {
        public int EndsInside { get; init; }
        public int EndsAtTwin { get; init; }
        public int TracesEndingInside { get; init; }
        public double GapCv { get; init; } = double.NaN;
        public int Families { get; init; }
    }

    // TraceAngle: degrees between the lamella's trace and the plane's U axis (0 … 180);
    // Inclination: degrees between the lamella plane and the section plane (90 = edge-on).
    // Family: the lamella's twin family (1, or 2 for a grain's second variant); EndsInside: how
    // many of the trace's two ends lie inside the grain section.
    public sealed record LamellaSection(int Plane, int Cell, double Area, double ApparentThickness,
        double TrueThickness, double Inclination, bool OnEdge)
    {
        public int Family { get; init; } = 1;
        public int EndsInside { get; init; }
    }

    public sealed record Result(IReadOnlyList<SectionPlane> Planes, IReadOnlyList<GrainSection> Grains,
        IReadOnlyList<LamellaSection> Lamellae)
    {
        // Section adjacency (SectionStatistics.Adjacency.cs): the boundary segments between
        // touching section polygons, per plane the twin-trace summary, and the chains of twin
        // traces connected across grain boundaries.
        public IReadOnlyList<SectionBoundary> Boundaries { get; init; } = [];
        public IReadOnlyList<TraceSummary> Traces { get; init; } = [];
        public IReadOnlyList<TraceChain> Chains { get; init; } = [];
    }

    // Per run, over the grain sections that don't touch the cube's faces:
    //   TracesEndingInside      share of traces with an end inside their grain section
    //   SectionsWithInternalEnd share of twinned sections with at least one such end
    //   MedianGapCv             median gap CV over the sections with three or more parallel traces
    //   CountSizeSlope          least-squares slope of ln(traces) on ln(equivalent diameter)
    //                           over twinned sections (NaN with fewer than three)
    //   TwoFamilyShare          share of twinned sections with traces of two families
    public sealed record Summary(int GrainSections, int TwinnedSections, double TwinnedShare,
        double TracesPerTwinnedSection, double TracesEndingInside, double SectionsWithInternalEnd,
        double MedianGapCv, int SectionsWithGapCv, double CountSizeSlope, double TwoFamilyShare);

    public static Result Compute(string runDirectory, int planes, int seed) =>
        Compute(runDirectory, planes, seed, new AdjacencyOptions());

    public static IReadOnlyList<SectionPlane> RandomPlanes(int count, int seed)
    {
        var random = new Random(seed);
        var result = new List<SectionPlane>(count);
        for (int i = 0; i < count; i++)
        {
            // Uniform on the sphere (Archimedes): z uniform in [−1, 1], azimuth uniform.
            double z = 2 * random.NextDouble() - 1, phi = 2 * Math.PI * random.NextDouble(), r = Math.Sqrt(1 - z * z);
            var normal = new Vec3(r * Math.Cos(phi), r * Math.Sin(phi), z);
            var point = new Vec3(0.25 + 0.5 * random.NextDouble(), 0.25 + 0.5 * random.NextDouble(), 0.25 + 0.5 * random.NextDouble());
            result.Add(new SectionPlane(normal, Vec3.Dot(normal, point)));
        }
        return result;
    }

    public static Result Compute(NestedGeometry geometry, IReadOnlyList<SectionPlane> planes) =>
        Compute(geometry, planes, null, new AdjacencyOptions());

    // With each sub-cell's orientation (passive Bunge matrix, sample → crystal) for the
    // disorientations across section boundaries (NaN without).
    public static Result Compute(NestedGeometry geometry, IReadOnlyList<SectionPlane> planes,
        Func<int, double[,]>? subCellOrientation, AdjacencyOptions options)
    {
        var tessellation = new Tessellation(
            geometry.Vertices,
            geometry.Faces.Select(f => f.Vertices).ToList(),
            geometry.SubCellFaces.Select(l => l.Select(x => (x.Face, x.Front)).ToArray()).ToList(),
            null, null, null);
        var grains = new List<GrainSection>();
        var lamellae = new List<LamellaSection>();
        var adjacency = new AdjacencyAccumulator(geometry, subCellOrientation, options);
        for (int p = 0; p < planes.Count; p++)
        {
            var plane = planes[p];
            var byGrain = new Dictionary<int, List<(SubCell Sub, Vec3[] Points)>>();
            var sections = PlaneSection.Cut(tessellation, plane);
            foreach (var polygon in sections)
            {
                var sub = geometry.SubCells[polygon.Cell];
                int cell = geometry.Grains[sub.Grain].Cell;
                if (!byGrain.TryGetValue(cell, out var list)) byGrain[cell] = list = [];
                list.Add((sub, polygon.Points));
            }
            foreach (var (cell, pieces) in byGrain.OrderBy(kv => kv.Key))
            {
                var grain = SectionOfGrain(geometry, plane, p, cell, pieces, lamellae);
                grains.Add(grain);
            }
            adjacency.Add(p, plane, sections);
        }
        return new Result(planes, grains, lamellae)
        {
            Boundaries = adjacency.Boundaries,
            Traces = adjacency.Traces,
            Chains = adjacency.Chains,
        };
    }

    // One grain's section: its pieces in the plane, with the lamella sections added to `lamellae`.
    private static GrainSection SectionOfGrain(NestedGeometry geometry, SectionPlane plane, int p, int cell,
        List<(SubCell Sub, Vec3[] Points)> pieces, List<LamellaSection> lamellae)
    {
        var (u, v) = plane.Basis;
        (double, double) In(Vec3 q) => (Vec3.Dot(q, u), Vec3.Dot(q, v));
        double area = 0, twinned = 0;
        bool onEdge = false;
        foreach (var (_, points) in pieces)
        {
            area += PlaneSection.Area(points);
            onEdge |= points.Any(OnCubeWall);
        }
        var hull = ConvexHull(pieces.SelectMany(x => x.Points).Select(In).ToList());

        var traces = pieces.Where(x => x.Sub.IsLamella).ToList();
        int endsInside = 0, endsAtTwin = 0, tracesEndingInside = 0;
        var offsets = new Dictionary<int, List<double>>();
        foreach (var (sub, points) in traces)
        {
            double a = PlaneSection.Area(points);
            twinned += a;
            var normal = sub.Normal ?? geometry.Grains[sub.Grain].Normal;
            bool pieceOnEdge = points.Any(OnCubeWall);
            var (apparent, inclination) = ApparentThickness(points, normal, plane.Normal);
            int inside = 0;
            var trace = Vec3.Cross(normal, plane.Normal);
            if (trace.Length >= MinSine)
            {
                trace /= trace.Length;
                foreach (var end in Ends(points, trace))
                {
                    var q = In(end);
                    if (DistanceToBoundary(hull, q) <= OnBoundary) continue;
                    if (traces.Any(o => o.Sub.Family != sub.Family && DistanceToBoundary(o.Points.Select(In).ToList(), q) <= OnBoundary))
                        endsAtTwin++;
                    else
                        inside++;
                }
                var across = Vec3.Cross(plane.Normal, trace);
                var centre = points.Aggregate(Vec3.Zero, (s, x) => s + x) / points.Length;
                if (!offsets.TryGetValue(sub.Family, out var list)) offsets[sub.Family] = list = [];
                list.Add(Vec3.Dot(centre, across));
            }
            endsInside += inside;
            if (inside > 0) tracesEndingInside++;
            lamellae.Add(new LamellaSection(p, cell, a, apparent, sub.Thickness, inclination, pieceOnEdge)
            {
                Family = sub.Family,
                EndsInside = inside,
            });
        }

        // The gap CV of the family with the most distinct traces.
        double gapCv = double.NaN;
        int most = 0;
        foreach (var list in offsets.Values)
        {
            var lines = DistinctSorted(list);
            if (lines.Count < 3 || lines.Count <= most) continue;
            most = lines.Count;
            var gaps = lines.Zip(lines.Skip(1), (x, y) => y - x).ToList();
            double mean = gaps.Average();
            double sd = Math.Sqrt(gaps.Sum(g => (g - mean) * (g - mean)) / gaps.Count);
            gapCv = mean > 0 ? sd / mean : double.NaN;
        }

        return new GrainSection(p, cell, area, 2 * Math.Sqrt(area / Math.PI), area > 0 ? twinned / area : 0, traces.Count, onEdge)
        {
            EndsInside = endsInside,
            EndsAtTwin = endsAtTwin,
            TracesEndingInside = tracesEndingInside,
            GapCv = gapCv,
            Families = traces.Select(t => t.Sub.Family).Distinct().Count(),
        };
    }

    public static Summary Summarize(Result result)
    {
        var sections = result.Grains.Where(g => !g.OnEdge).ToList();
        var twinned = sections.Where(g => g.Lamellae > 0).ToList();
        int traces = twinned.Sum(g => g.Lamellae);
        var cvs = twinned.Where(g => !double.IsNaN(g.GapCv)).Select(g => g.GapCv).Order().ToList();
        double Share(int part, int whole) => whole == 0 ? double.NaN : (double)part / whole;
        return new Summary(
            sections.Count, twinned.Count, Share(twinned.Count, sections.Count),
            Share(traces, twinned.Count),
            Share(twinned.Sum(g => g.TracesEndingInside), traces),
            Share(twinned.Count(g => g.EndsInside > 0), twinned.Count),
            cvs.Count == 0 ? double.NaN : cvs.Count % 2 == 1 ? cvs[cvs.Count / 2] : (cvs[cvs.Count / 2 - 1] + cvs[cvs.Count / 2]) / 2,
            cvs.Count,
            Slope(twinned.Select(g => (Math.Log(g.EquivalentDiameter), Math.Log(g.Lamellae))).ToList()),
            Share(twinned.Count(g => g.Families >= 2), twinned.Count));
    }

    // Least-squares slope of y on x (NaN with fewer than three points or no spread in x).
    internal static double Slope(IReadOnlyList<(double X, double Y)> points)
    {
        if (points.Count < 3) return double.NaN;
        double mx = points.Average(q => q.X), my = points.Average(q => q.Y);
        double sxx = points.Sum(q => (q.X - mx) * (q.X - mx)), sxy = points.Sum(q => (q.X - mx) * (q.Y - my));
        return sxx > 0 ? sxy / sxx : double.NaN;
    }

    // The trace's two ends: the polygon's vertices farthest along and against the trace.
    private static Vec3[] Ends(Vec3[] points, Vec3 trace)
    {
        Vec3 lo = points[0], hi = points[0];
        foreach (var q in points)
        {
            if (Vec3.Dot(q, trace) < Vec3.Dot(lo, trace)) lo = q;
            if (Vec3.Dot(q, trace) > Vec3.Dot(hi, trace)) hi = q;
        }
        return [lo, hi];
    }

    private static List<double> DistinctSorted(List<double> values)
    {
        var sorted = values.Order().ToList();
        var result = new List<double>(sorted.Count);
        foreach (var x in sorted)
            if (result.Count == 0 || x - result[^1] > SameTrace) result.Add(x);
        return result;
    }

    // Convex hull of points in the plane (Andrew's monotone chain), counter-clockwise.
    internal static List<(double X, double Y)> ConvexHull(List<(double X, double Y)> points)
    {
        var sorted = points.Distinct().OrderBy(q => q.X).ThenBy(q => q.Y).ToList();
        if (sorted.Count < 3) return sorted;
        static double Cross((double X, double Y) o, (double X, double Y) a, (double X, double Y) b) =>
            (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var hull = new List<(double X, double Y)>();
        foreach (var pass in new[] { sorted, Enumerable.Reverse(sorted).ToList() })
        {
            int start = hull.Count;
            foreach (var q in pass)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], q) <= 0) hull.RemoveAt(hull.Count - 1);
                hull.Add(q);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        return hull;
    }

    // Distance from a point to the boundary of a polygon (its closed edge chain).
    private static double DistanceToBoundary(IReadOnlyList<(double X, double Y)> polygon, (double X, double Y) q)
    {
        double best = double.MaxValue;
        for (int i = 0; i < polygon.Count; i++)
        {
            var a = polygon[i];
            var b = polygon[(i + 1) % polygon.Count];
            double dx = b.X - a.X, dy = b.Y - a.Y, len2 = dx * dx + dy * dy;
            double t = len2 == 0 ? 0 : Math.Clamp(((q.X - a.X) * dx + (q.Y - a.Y) * dy) / len2, 0, 1);
            double ex = a.X + t * dx - q.X, ey = a.Y + t * dy - q.Y;
            best = Math.Min(best, Math.Sqrt(ex * ex + ey * ey));
        }
        return best;
    }

    // The band's width across its trace: the extent of the polygon along the in-plane direction
    // perpendicular to the trace (NaN when the lamella lies nearly in the plane).
    private static (double Apparent, double Inclination) ApparentThickness(Vec3[] points, Vec3 lamellaNormal, Vec3 planeNormal)
    {
        var trace = Vec3.Cross(lamellaNormal, planeNormal);
        double sine = trace.Length;
        double inclination = Math.Asin(Math.Min(1, sine)) * 180 / Math.PI;
        if (sine < MinSine) return (double.NaN, inclination);
        var across = Vec3.Cross(planeNormal, trace / sine);
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (var q in points)
        {
            double s = Vec3.Dot(q, across);
            lo = Math.Min(lo, s);
            hi = Math.Max(hi, s);
        }
        return (hi - lo, inclination);
    }

    private static bool OnCubeWall(Vec3 p) =>
        p.X < OnWall || p.X > 1 - OnWall || p.Y < OnWall || p.Y > 1 - OnWall || p.Z < OnWall || p.Z > 1 - OnWall;
}
