using Tessa.Crystallography;
using Tessa.Geometry;

namespace Tessa.Runner;

// Section adjacency: which polygons of a planar section touch (SectionAdjacency), along how
// long a segment, and the disorientation across it; and from that what an EBSD map would show
// of twin traces at grain boundaries: do the traces of two grains' lamellae meet on the
// boundary, are they aligned (the angle between the two traces in the plane below a cutoff),
// and how long are the chains of traces connected across boundaries.
public static partial class SectionStatistics
{
    // AlignmentCutoffDegrees: two traces meeting on a boundary are aligned when the angle between
    // them (0 … 90°) is below it. MinSegmentLength: shorter shared segments (in units of the
    // cube's edge; e.g. where two bands only touch at a corner) don't count as meeting.
    public sealed record AdjacencyOptions(double AlignmentCutoffDegrees = 10, double MinSegmentLength = 1e-3);

    public static class BoundaryKinds
    {
        // Across a grain boundary: matrix on both sides, matrix on one side, lamella on both.
        public const string GrainGrain = "grain-grain";
        public const string GrainLamella = "grain-lamella";
        public const string LamellaLamella = "lamella-lamella";

        // Within a grain: between a lamella and the matrix (a twin boundary), or between two
        // layers of the same phase.
        public const string Twin = "twin";
        public const string Layer = "layer";
    }

    // One shared boundary of two section polygons (all of their common segment; SubCellA <
    // SubCellB, ids as NestedGeometry.SubCells, cells as GrainSection.Cell). Disorientation:
    // cubic disorientation of the two sides (degrees; NaN without orientations). TraceAngle:
    // for lamella–lamella, the angle (degrees, 0 … 90) between the two lamellae's traces in the
    // plane (NaN otherwise or when a lamella lies nearly in the plane). OnEdge: the segment
    // reaches the cube's faces.
    public sealed record SectionBoundary(int Plane, int CellA, int CellB, int SubCellA, int SubCellB, string Kind,
        double Length, double Disorientation, double TraceAngle, bool OnEdge)
    {
        public bool AcrossGrains => Kind is BoundaryKinds.GrainGrain or BoundaryKinds.GrainLamella or BoundaryKinds.LamellaLamella;
    }

    // Per plane: lamella sections (twin traces); how many meet a lamella of another grain on
    // a boundary segment at least MinSegmentLength long, and how many meet one aligned; the
    // number of such contacts; and the chains of aligned contacts (count, mean and longest
    // length in traces; a trace meeting nothing is a chain of 1).
    public sealed record TraceSummary(int Plane, int LamellaSections, int Meeting, int MeetingAligned,
        int Contacts, int AlignedContacts, int Chains, double MeanChainLength, int MaxChainLength);

    // A chain: the lamella sections connected by contacts across grain boundaries (Aligned:
    // aligned contacts only, else any contact). Length: traces in it; Grains: distinct grains;
    // Area: their total area; OnEdge: one of them touches the cube's faces.
    public sealed record TraceChain(int Plane, bool Aligned, int Length, int Grains, double Area, bool OnEdge);

    public static Result Compute(string runDirectory, int planes, int seed, AdjacencyOptions options)
    {
        var built = Pipeline.LoadGeometryAndTwinning(runDirectory).Geometry;
        return Compute(built.Geometry, RandomPlanes(planes, seed), SubCellOrientations(built), options);
    }

    // Each sub-cell's orientation matrix: its grain's, or the twin's for a lamella.
    internal static Func<int, double[,]> SubCellOrientations(GeometryStage.Result built)
    {
        var cells = built.Layout.Cells;
        var matrices = built.Geometry.SubCells
            .Select(s => BungeEuler.Matrix(s.IsLamella ? cells[s.Grain].LamellaOrientation : cells[s.Grain].Orientation))
            .ToArray();
        return i => matrices[i];
    }

    private sealed class AdjacencyAccumulator(NestedGeometry geometry, Func<int, double[,]>? orientation, AdjacencyOptions options)
    {
        public List<SectionBoundary> Boundaries { get; } = [];
        public List<TraceSummary> Traces { get; } = [];
        public List<TraceChain> Chains { get; } = [];

        public void Add(int p, SectionPlane plane, IReadOnlyList<SectionPolygon> sections)
        {
            // Shared segments, summed per pair of sub-cells.
            var pairs = new Dictionary<(int, int), (double Length, bool OnEdge)>();
            foreach (var s in SectionAdjacency.Compute(geometry, plane))
            {
                var key = (Math.Min(s.Front, s.Back), Math.Max(s.Front, s.Back));
                var acc = pairs.GetValueOrDefault(key);
                pairs[key] = (acc.Length + s.Length, acc.OnEdge || OnCubeWall(s.A) || OnCubeWall(s.B));
            }

            var boundaries = new List<SectionBoundary>(pairs.Count);
            foreach (var ((a, b), (length, onEdge)) in pairs.OrderBy(kv => kv.Key))
            {
                var sa = geometry.SubCells[a];
                var sb = geometry.SubCells[b];
                var ga = geometry.Grains[sa.Grain];
                var gb = geometry.Grains[sb.Grain];
                string kind = sa.Grain == sb.Grain
                    ? sa.IsLamella != sb.IsLamella ? BoundaryKinds.Twin : BoundaryKinds.Layer
                    : sa.IsLamella && sb.IsLamella ? BoundaryKinds.LamellaLamella
                    : sa.IsLamella || sb.IsLamella ? BoundaryKinds.GrainLamella : BoundaryKinds.GrainGrain;
                double disorientation = orientation is null ? double.NaN
                    : CubicDisorientation.Angle(orientation(a), orientation(b)) * 180 / Math.PI;
                double traceAngle = kind == BoundaryKinds.LamellaLamella ? TraceAngle(ga.Normal, gb.Normal, plane.Normal) : double.NaN;
                boundaries.Add(new SectionBoundary(p, ga.Cell, gb.Cell, a, b, kind, length, disorientation, traceAngle, onEdge));
            }
            Boundaries.AddRange(boundaries);

            // Twin traces and their contacts across grain boundaries.
            var traces = sections.Where(s => geometry.SubCells[s.Cell].IsLamella).ToDictionary(s => s.Cell);
            var contacts = boundaries
                .Where(b => b.Kind == BoundaryKinds.LamellaLamella && b.Length >= options.MinSegmentLength
                            && traces.ContainsKey(b.SubCellA) && traces.ContainsKey(b.SubCellB))
                .ToList();
            var aligned = contacts.Where(b => b.TraceAngle < options.AlignmentCutoffDegrees).ToList();

            var alignedChains = ChainsOf(p, traces, aligned, true);
            Chains.AddRange(ChainsOf(p, traces, contacts, false));
            Chains.AddRange(alignedChains);
            Traces.Add(new TraceSummary(p, traces.Count,
                Touched(contacts).Count, Touched(aligned).Count, contacts.Count, aligned.Count,
                alignedChains.Count, alignedChains.Count > 0 ? alignedChains.Average(c => c.Length) : double.NaN,
                alignedChains.Count > 0 ? alignedChains.Max(c => c.Length) : 0));
        }

        private static HashSet<int> Touched(IEnumerable<SectionBoundary> contacts) =>
            contacts.SelectMany(c => new[] { c.SubCellA, c.SubCellB }).ToHashSet();

        // Connected components of the traces (union–find), in order of their first sub-cell.
        private List<TraceChain> ChainsOf(int p, Dictionary<int, SectionPolygon> traces, List<SectionBoundary> links, bool aligned)
        {
            var parent = traces.Keys.ToDictionary(k => k, k => k);
            int Find(int x)
            {
                while (parent[x] != x) x = parent[x] = parent[parent[x]];
                return x;
            }
            foreach (var l in links)
            {
                int ra = Find(l.SubCellA), rb = Find(l.SubCellB);
                if (ra != rb) parent[Math.Max(ra, rb)] = Math.Min(ra, rb);
            }
            return traces.Keys.GroupBy(Find).OrderBy(g => g.Key).Select(g =>
            {
                var members = g.ToList();
                return new TraceChain(p, aligned, members.Count,
                    members.Select(m => geometry.SubCells[m].Grain).Distinct().Count(),
                    members.Sum(m => PlaneSection.Area(traces[m].Points)),
                    members.Any(m => traces[m].Points.Any(OnCubeWall)));
            }).ToList();
        }
    }

    // Angle (degrees, 0 … 90) between the traces n_a × N and n_b × N of two planes in the
    // section plane with normal N; NaN when either plane lies nearly in the section plane.
    internal static double TraceAngle(Vec3 normalA, Vec3 normalB, Vec3 planeNormal)
    {
        var ta = Vec3.Cross(normalA, planeNormal);
        var tb = Vec3.Cross(normalB, planeNormal);
        if (ta.Length < 1e-3 || tb.Length < 1e-3) return double.NaN;
        return Math.Acos(Math.Clamp(Math.Abs(Vec3.Dot(ta.Normalized(), tb.Normalized())), 0, 1)) * 180 / Math.PI;
    }
}
