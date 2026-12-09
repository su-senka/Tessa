using Tessa.Crystallography;
using Tessa.Geometry;

namespace Tessa.Runner;

// What a planar section (an EBSD map) of a finished run shows, from its exact nested geometry:
// per grain section its area, equivalent circle diameter and twinned area fraction, and per
// lamella section its apparent thickness (the band's width across its trace in the plane).
// Planes are random: a uniform direction through a uniform point of the core [¼, ¾]³. Grain
// sections touching the cube's faces are flagged (an EBSD map drops grains cut by its edge).
public static partial class SectionStatistics
{
    private const double OnWall = 1e-9;

    public sealed record GrainSection(int Plane, int Cell, double Area, double EquivalentDiameter,
        double TwinnedFraction, int Lamellae, bool OnEdge);

    // TraceAngle: degrees between the lamella's trace and the plane's U axis (0 … 180);
    // Inclination: degrees between the lamella plane and the section plane (90 = edge-on).
    public sealed record LamellaSection(int Plane, int Cell, double Area, double ApparentThickness,
        double TrueThickness, double Inclination, bool OnEdge);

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
            var byGrain = new Dictionary<int, (double Area, double Twinned, int Lamellae, bool OnEdge)>();
            var sections = PlaneSection.Cut(tessellation, plane);
            foreach (var polygon in sections)
            {
                var sub = geometry.SubCells[polygon.Cell];
                var layers = geometry.Grains[sub.Grain];
                double area = PlaneSection.Area(polygon.Points);
                bool onEdge = polygon.Points.Any(OnCubeWall);
                var acc = byGrain.GetValueOrDefault(layers.Cell);
                acc.Area += area;
                acc.OnEdge |= onEdge;
                if (sub.IsLamella)
                {
                    acc.Twinned += area;
                    acc.Lamellae++;
                    var (apparent, inclination) = ApparentThickness(polygon.Points, layers.Normal, plane.Normal);
                    lamellae.Add(new LamellaSection(p, layers.Cell, area, apparent, sub.Upper - sub.Lower, inclination, onEdge));
                }
                byGrain[layers.Cell] = acc;
            }
            foreach (var (cell, acc) in byGrain.OrderBy(kv => kv.Key))
                grains.Add(new GrainSection(p, cell, acc.Area, 2 * Math.Sqrt(acc.Area / Math.PI),
                    acc.Area > 0 ? acc.Twinned / acc.Area : 0, acc.Lamellae, acc.OnEdge));
            adjacency.Add(p, plane, sections);
        }
        return new Result(planes, grains, lamellae)
        {
            Boundaries = adjacency.Boundaries,
            Traces = adjacency.Traces,
            Chains = adjacency.Chains,
        };
    }

    // The band's width across its trace: the extent of the polygon along the in-plane direction
    // perpendicular to the trace (NaN when the lamella lies nearly in the plane).
    private static (double Apparent, double Inclination) ApparentThickness(Vec3[] points, Vec3 lamellaNormal, Vec3 planeNormal)
    {
        var trace = Vec3.Cross(lamellaNormal, planeNormal);
        double sine = trace.Length;
        double inclination = Math.Asin(Math.Min(1, sine)) * 180 / Math.PI;
        if (sine < 1e-3) return (double.NaN, inclination);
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
