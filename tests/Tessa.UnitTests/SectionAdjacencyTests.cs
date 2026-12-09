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


    private static readonly Vec3 AlongY = new(0, 1, 0);

    // Two grains, lamellae at y ∈ [0.4, 0.6] and [0.5, 0.7]: they overlap by 0.1 on the boundary.
    private static NestedGeometry TwoGrains(Vec3? secondNormal = null) => BoxGeometry.Build(
        new BoxGeometry.Grain(0, 0.5, [0, 0.4, 0.6, 1], [false, true, false], AlongY),
        new BoxGeometry.Grain(0.5, 1, [0, 0.5, 0.7, 1], [false, true, false], secondNormal ?? AlongY));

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
        var geometry = BoxGeometry.Build(
            new BoxGeometry.Grain(0, 0.3, [0, 0.4, 0.6, 1], [false, true, false], AlongY),
            new BoxGeometry.Grain(0.3, 0.6, [0, 0.1, 0.2, 0.4, 0.6, 1], [false, true, false, true, false], AlongY),
            new BoxGeometry.Grain(0.6, 1, [0, 0.45, 0.55, 1], [false, true, false], AlongY));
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
