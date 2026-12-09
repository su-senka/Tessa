using Tessa.Crystallography;
using Tessa.Geometry;
using Tessa.Runner;

namespace Tessa.UnitTests;

// Section adjacency (SectionAdjacency, SectionStatistics' boundaries, traces and chains) on
// hand-made nested tessellations of boxes: grains side by side along x, each split into layers
// along y, so the section z = 0.5 shows them as rectangles with known shared segments.
public sealed class SectionAdjacencyTests
{
    private static readonly SectionPlane Z = new(new Vec3(0, 0, 1), 0.5);

    // A grain: its x range, layers along y (bounds and which are lamellae) and twin normal.
    private sealed record Grain(double X0, double X1, double[] Bounds, bool[] Lamella, Vec3 Normal);

    private static NestedGeometry Boxes(params Grain[] grains)
    {
        var boxes = new List<(Vec3 Min, Vec3 Max)>();
        var subCells = new List<SubCell>();
        var layers = new List<GrainLayers>();
        for (int g = 0; g < grains.Length; g++)
        {
            var grain = grains[g];
            int n = grain.Lamella.Length;
            layers.Add(new GrainLayers(g, grain.Normal, Vec3.Zero, grain.Bounds[..n], grain.Bounds[1..], grain.Lamella));
            for (int k = 0; k < n; k++)
            {
                subCells.Add(new SubCell(subCells.Count, g, k, grain.Lamella[k], grain.Bounds[k], grain.Bounds[k + 1]));
                boxes.Add((new Vec3(grain.X0, grain.Bounds[k], 0), new Vec3(grain.X1, grain.Bounds[k + 1], 1)));
            }
        }

        var vertices = new List<Vec3>();
        var faces = new List<GeometryFace>();
        var cellFaces = subCells.Select(_ => new List<(int, bool)>()).ToList();
        double C(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
        Vec3 P(int axis, double a, double b, double c) => axis switch
        {
            0 => new Vec3(a, b, c),
            1 => new Vec3(c, a, b),
            _ => new Vec3(b, c, a),
        };
        // The rectangle of plane axis = at, spanning [b0, b1] × [d0, d1] in the next two axes
        // (cyclic), its normal along +axis.
        void Add(int axis, double at, double b0, double b1, double d0, double d1, int front, int back, FaceKind kind)
        {
            int v = vertices.Count;
            vertices.AddRange([P(axis, at, b0, d0), P(axis, at, b1, d0), P(axis, at, b1, d1), P(axis, at, b0, d1)]);
            faces.Add(new GeometryFace([v, v + 1, v + 2, v + 3], front, back, kind, 0));
            cellFaces[front].Add((faces.Count - 1, true));
            if (back >= 0) cellFaces[back].Add((faces.Count - 1, false));
        }

        for (int i = 0; i < boxes.Count; i++)
            for (int axis = 0; axis < 3; axis++)
            {
                int b = (axis + 1) % 3, d = (axis + 2) % 3;
                var (min, max) = boxes[i];
                // Walls: the box's sides on the cube's faces.
                if (C(min, axis) == 0) Add(axis, 0, C(max, b), C(min, b), C(min, d), C(max, d), i, -1, FaceKind.Wall);
                if (C(max, axis) == 1) Add(axis, 1, C(min, b), C(max, b), C(min, d), C(max, d), i, -1, FaceKind.Wall);
                // Shared faces: the overlap of this box's + side with a neighbour's − side.
                for (int j = 0; j < boxes.Count; j++)
                {
                    if (C(max, axis) != C(boxes[j].Min, axis)) continue;
                    double b0 = Math.Max(C(min, b), C(boxes[j].Min, b)), b1 = Math.Min(C(max, b), C(boxes[j].Max, b));
                    double d0 = Math.Max(C(min, d), C(boxes[j].Min, d)), d1 = Math.Min(C(max, d), C(boxes[j].Max, d));
                    if (b1 <= b0 || d1 <= d0) continue;
                    var kind = subCells[i].Grain == subCells[j].Grain ? FaceKind.Layer : FaceKind.GrainBoundary;
                    Add(axis, C(max, axis), b0, b1, d0, d1, i, j, kind);
                }
            }

        return new NestedGeometry
        {
            Vertices = vertices,
            Grains = layers,
            SubCells = subCells,
            Faces = faces,
            SubCellFaces = cellFaces.Select(l => (IReadOnlyList<(int, bool)>)l).ToList(),
            Report = new GeometryReport
            {
                WeldTolerance = 0, MaxWeldDistance = 0, MinVertexSeparation = 0, SubCells = subCells.Count,
                Faces = faces.Count, Vertices = vertices.Count, EmptySubCells = 0, OpenSubCells = 0,
                UnpairedGrainFaces = 0, MaxSubCellVolumeError = 0, MaxGrainVolumeError = 0, ThinnestLayer = 0,
                ShortestEdge = 0, SmallestFaceArea = 0, SmallestDihedralDegrees = 0,
            },
        };
    }

    private static readonly Vec3 AlongY = new(0, 1, 0);

    // Two grains, lamellae at y ∈ [0.4, 0.6] and [0.5, 0.7]: they overlap by 0.1 on the boundary.
    private static NestedGeometry TwoGrains(Vec3? secondNormal = null) => Boxes(
        new Grain(0, 0.5, [0, 0.4, 0.6, 1], [false, true, false], AlongY),
        new Grain(0.5, 1, [0, 0.5, 0.7, 1], [false, true, false], secondNormal ?? AlongY));

    [Fact]
    public void SegmentsAreTheFacesTheSectionCrosses()
    {
        var geometry = TwoGrains();
        var segments = SectionAdjacency.Compute(geometry, Z);
        // Within grains: 2 + 2 layer faces; on the boundary: 5 pieces. No walls.
        Assert.Equal(4, segments.Count(s => s.Kind == FaceKind.Layer));
        Assert.Equal(5, segments.Count(s => s.Kind == FaceKind.GrainBoundary));
        Assert.All(segments, s => Assert.Equal(0.5, s.A.Z, 12));
        Assert.Equal(1.0, segments.Where(s => s.Kind == FaceKind.GrainBoundary).Sum(s => s.Length), 12);
        Assert.Equal(2.0, segments.Where(s => s.Kind == FaceKind.Layer).Sum(s => s.Length), 12);

        // A plane parallel to the layer faces crosses only the grain boundary.
        var alongY = SectionAdjacency.Compute(geometry, new SectionPlane(new Vec3(0, 1, 0), 0.45));
        Assert.All(alongY, s => Assert.Equal(FaceKind.GrainBoundary, s.Kind));
        Assert.Equal(1.0, alongY.Sum(s => s.Length), 12);
    }

    [Fact]
    public void BoundariesHaveKindsLengthsAndDisorientations()
    {
        var geometry = TwoGrains();
        // Grain 0 matrix: identity; grain 1 matrix: 30° about z; lamellae 50° about x.
        var identity = BungeEuler.Matrix(0, 0, 0);
        var rotated = BungeEuler.Matrix(30 * Math.PI / 180, 0, 0);
        var twin = BungeEuler.Matrix(0, 50 * Math.PI / 180, 0);
        double[,] Orientation(int s) => geometry.SubCells[s].IsLamella ? twin : geometry.SubCells[s].Grain == 0 ? identity : rotated;

        var r = SectionStatistics.Compute(geometry, [Z], Orientation, new SectionStatistics.AdjacencyOptions());
        var byKind = r.Boundaries.GroupBy(b => b.Kind).ToDictionary(g => g.Key, g => g.ToList());

        Assert.Equal([0.4, 0.3], byKind["grain-grain"].Select(b => b.Length).OrderDescending().ToArray(), new Tolerance());
        Assert.All(byKind["grain-grain"], b => Assert.Equal(30, b.Disorientation, 9));
        Assert.Equal([0.1, 0.1], byKind["grain-lamella"].Select(b => b.Length).ToArray(), new Tolerance());
        var ll = Assert.Single(byKind["lamella-lamella"]);
        Assert.Equal(0.1, ll.Length, 12);
        Assert.Equal(0, ll.Disorientation, 6);
        Assert.Equal(0, ll.TraceAngle, 9);
        Assert.Equal((0, 1), (ll.CellA, ll.CellB));
        Assert.Equal(4, byKind["twin"].Count);
        Assert.All(byKind["twin"], b =>
        {
            Assert.Equal(0.5, b.Length, 12);
            Assert.Equal(b.CellA, b.CellB);
        });
        // Matrix–twin across the boundary: 50° about x against 30° about z.
        Assert.All(byKind["grain-lamella"], b => Assert.True(b.Disorientation > 0));
        Assert.True(Assert.Single(r.Boundaries, b => b.Kind == "grain-grain" && b.Length < 0.35).OnEdge); // reaches y = 1
        Assert.False(ll.OnEdge);
        Assert.All(r.Boundaries, b => Assert.True(b.SubCellA < b.SubCellB));
        Assert.Equal(5, r.Boundaries.Count(b => b.AcrossGrains));
    }

    [Fact]
    public void AlignedTracesFormAChain()
    {
        var r = SectionStatistics.Compute(TwoGrains(), [Z], null, new SectionStatistics.AdjacencyOptions());
        var t = Assert.Single(r.Traces);
        Assert.Equal(new SectionStatistics.TraceSummary(0, 2, 2, 2, 1, 1, 1, 2, 2), t);
        var aligned = Assert.Single(r.Chains, c => c.Aligned);
        Assert.Equal((2, 2), (aligned.Length, aligned.Grains));
        Assert.Equal(0.5 * 0.2 + 0.5 * 0.2, aligned.Area, 12);
        Assert.True(double.IsNaN(r.Boundaries[0].Disorientation));
    }

    [Fact]
    public void ShortContactsDoNotCount()
    {
        var r = SectionStatistics.Compute(TwoGrains(), [Z], null, new SectionStatistics.AdjacencyOptions(MinSegmentLength: 0.15));
        var t = Assert.Single(r.Traces);
        Assert.Equal((0, 0, 2, 1), (t.Contacts, t.Meeting, t.Chains, t.MaxChainLength));
        Assert.All(r.Chains, c => Assert.Equal(1, c.Length));
    }

    // Grain 1's twin plane (declared) at 45° to grain 0's in the section: the traces meet but
    // aren't aligned at 10°; at a 50° cutoff they are.
    [Fact]
    public void MisalignedTracesMeetWithoutChaining()
    {
        var geometry = TwoGrains(new Vec3(1, 1, 0).Normalized());
        var r = SectionStatistics.Compute(geometry, [Z], null, new SectionStatistics.AdjacencyOptions());
        Assert.Equal(45, Assert.Single(r.Boundaries, b => b.Kind == "lamella-lamella").TraceAngle, 9);
        var t = Assert.Single(r.Traces);
        Assert.Equal((1, 0, 2, 0, 2, 1), (t.Contacts, t.AlignedContacts, t.Meeting, t.MeetingAligned, t.Chains, t.MaxChainLength));
        Assert.Single(r.Chains, c => !c.Aligned && c.Length == 2);

        var wide = SectionStatistics.Compute(geometry, [Z], null, new SectionStatistics.AdjacencyOptions(AlignmentCutoffDegrees: 50));
        Assert.Equal(2, Assert.Single(wide.Traces).MaxChainLength);
    }

    // Three grains in a row with lamellae at the same height: one chain through all three; a
    // second lamella in the middle grain that touches nothing stays a chain of its own.
    [Fact]
    public void ChainsRunAcrossSeveralBoundaries()
    {
        var geometry = Boxes(
            new Grain(0, 0.3, [0, 0.4, 0.6, 1], [false, true, false], AlongY),
            new Grain(0.3, 0.6, [0, 0.1, 0.2, 0.4, 0.6, 1], [false, true, false, true, false], AlongY),
            new Grain(0.6, 1, [0, 0.45, 0.55, 1], [false, true, false], AlongY));
        var r = SectionStatistics.Compute(geometry, [Z], null, new SectionStatistics.AdjacencyOptions());
        var aligned = r.Chains.Where(c => c.Aligned).OrderByDescending(c => c.Length).ToList();
        Assert.Equal([3, 1], aligned.Select(c => c.Length));
        Assert.Equal(3, aligned[0].Grains);
        var t = Assert.Single(r.Traces);
        Assert.Equal((4, 3, 2), (t.LamellaSections, t.Meeting, t.Contacts));
        Assert.Equal(2, t.MeanChainLength, 12);
    }

    [Fact]
    public void TraceAngleIsBetweenTheTwoTracesInThePlane()
    {
        var n = new Vec3(0, 0, 1);
        Assert.Equal(0, SectionStatistics.TraceAngle(new Vec3(0, 1, 0), new Vec3(0, -1, 0), n), 12);
        Assert.Equal(90, SectionStatistics.TraceAngle(new Vec3(0, 1, 0), new Vec3(1, 0, 0), n), 12);
        // The out-of-plane tilt doesn't matter, only the trace.
        Assert.Equal(0, SectionStatistics.TraceAngle(new Vec3(0, 1, 0), new Vec3(0, 1, 1).Normalized(), n), 9);
        Assert.True(double.IsNaN(SectionStatistics.TraceAngle(new Vec3(0, 0, 1), new Vec3(0, 1, 0), n)));
    }

    private sealed class Tolerance : IEqualityComparer<double>
    {
        public bool Equals(double a, double b) => Math.Abs(a - b) < 1e-12;
        public int GetHashCode(double v) => 0;
    }
}
