namespace Tessa.Geometry;

// Pair score of a neighbour-aware lamella model (prototype; NeighbourCoupling): a sum over
// the grain boundaries F of a score s_F of the lamellae on both sides, in units of the mean
// boundary area Ā.
//
//   Positions: s_F = |F ∩ L_A ∩ L_B| / Ā, the area where both grains' lamellae meet the
//              boundary (a lamella continuing across it). θ > 0 favours meeting.
//   Variants:  s_F = −∫_F |χ_A J_A − χ_B J_B|² dA / (Ā m₀), the eigenstrain mismatch of
//              BoundaryMismatch with m₀ a reference mean square. θ > 0 favours compatible
//              neighbours.
//   Continuation: s_F = w_F (|F ∩ L_A ∩ L_B| − |F ∩ L_A| |F ∩ L_B| / |F|) / Ā, the meeting
//              area beyond its value for independent positions, with a pair weight w_F
//              (e.g. falling with the grains' disorientation).
//
// Each grain can take one of several variants (its twinning normal and eigenstrain); L is the
// union of its lamella slabs along the variant's normal (MismatchEnergy).
public sealed class CouplingEnergy
{
    public enum Kind { Positions, Variants, Continuation }

    private sealed record Face(int A, int B, Vec3[] Polygon, double Area, (double, double, double)[] JA, (double, double, double)[] JB, double Weight);

    private readonly IReadOnlyList<MismatchEnergy.Grain[]?> _grains;
    private readonly List<Face> _faces = [];
    private readonly List<int>[] _facesOf;

    // grains[cell][variant]: null for cells without boundary faces. faces: each boundary once.
    // reference: m₀ for Variants (ignored otherwise). weight(A, B): Continuation's pair weight
    // (1 when null).
    public CouplingEnergy(Kind kind, IReadOnlyList<MismatchEnergy.Grain[]?> grains,
        IEnumerable<(int A, int B, Vec3[] Polygon)> faces, double reference = 1, Func<int, int, double>? weight = null)
    {
        if (kind == Kind.Variants && !(reference > 0)) throw new ArgumentOutOfRangeException(nameof(reference));
        Type = kind;
        Reference = reference;
        _grains = grains;
        _facesOf = new List<int>[grains.Count];
        for (int i = 0; i < grains.Count; i++) _facesOf[i] = [];
        foreach (var (a, b, polygon) in faces)
        {
            if (grains[a] is null || grains[b] is null) continue;
            var newell = Vec3.Newell(polygon);
            double area = newell.Length / 2;
            if (area <= 0) continue;
            var (t1, t2) = BoundaryMismatch.PlaneBasis(newell.Normalized());
            _faces.Add(new Face(a, b, polygon, area,
                grains[a]!.Select(g => InPlane(g.Eigenstrain, t1, t2)).ToArray(),
                grains[b]!.Select(g => InPlane(g.Eigenstrain, t1, t2)).ToArray(),
                kind == Kind.Continuation && weight is not null ? weight(a, b) : 1));
            _facesOf[a].Add(_faces.Count - 1);
            _facesOf[b].Add(_faces.Count - 1);
        }
        MeanArea = _faces.Count == 0 ? 1 : _faces.Average(f => f.Area);
    }

    public Kind Type { get; }

    public double Reference { get; }

    public double MeanArea { get; }

    public int FaceCount => _faces.Count;

    public double BoundaryArea => _faces.Sum(f => f.Area);

    // Σ_F s_F for the variants and slabs of every cell.
    public double Score(IReadOnlyList<int> variants, IReadOnlyList<IReadOnlyList<MismatchEnergy.Slab>> slabs)
    {
        double total = 0;
        for (int f = 0; f < _faces.Count; f++)
        {
            var face = _faces[f];
            total += FaceScore(f, variants[face.A], slabs[face.A], variants[face.B], slabs[face.B]);
        }
        return total;
    }

    // The change of Score when `cell` takes `variant` and `replacement` slabs.
    public double Change(int cell, int variant, IReadOnlyList<MismatchEnergy.Slab> replacement,
        IReadOnlyList<int> variants, IReadOnlyList<IReadOnlyList<MismatchEnergy.Slab>> slabs)
    {
        double change = 0;
        foreach (int f in _facesOf[cell])
        {
            var face = _faces[f];
            double before = FaceScore(f, variants[face.A], slabs[face.A], variants[face.B], slabs[face.B]);
            double after = face.A == cell
                ? FaceScore(f, variant, replacement, variants[face.B], slabs[face.B])
                : FaceScore(f, variants[face.A], slabs[face.A], variant, replacement);
            change += after - before;
        }
        return change;
    }

    // The pooled mean square of the eigenstrain jump, Σ_F ∫|J|² dA / Σ_F |F| (for m₀).
    public double MeanSquare(IReadOnlyList<int> variants, IReadOnlyList<IReadOnlyList<MismatchEnergy.Slab>> slabs)
    {
        double total = 0;
        for (int f = 0; f < _faces.Count; f++)
        {
            var face = _faces[f];
            total += Mismatch(f, variants[face.A], slabs[face.A], variants[face.B], slabs[face.B]);
        }
        return _faces.Count == 0 ? 0 : total / BoundaryArea;
    }

    // The share of the boundary area where both sides' lamellae meet.
    public double MeetingShare(IReadOnlyList<int> variants, IReadOnlyList<IReadOnlyList<MismatchEnergy.Slab>> slabs)
    {
        double both = 0;
        for (int f = 0; f < _faces.Count; f++)
        {
            var face = _faces[f];
            both += Measure(f, variants[face.A], slabs[face.A], variants[face.B], slabs[face.B]).Both;
        }
        return _faces.Count == 0 ? 0 : both / BoundaryArea;
    }

    // Meeting area over its value for independent positions on each face,
    // Σ_F |F ∩ L_A ∩ L_B| / Σ_F |F ∩ L_A| |F ∩ L_B| / |F| (1 = chance; faces with lamellae on both sides).
    public double MeetingVsChance(IReadOnlyList<int> variants, IReadOnlyList<IReadOnlyList<MismatchEnergy.Slab>> slabs)
    {
        double both = 0, chance = 0;
        for (int f = 0; f < _faces.Count; f++)
        {
            var face = _faces[f];
            if (slabs[face.A].Count == 0 || slabs[face.B].Count == 0) continue;
            var m = Measure(f, variants[face.A], slabs[face.A], variants[face.B], slabs[face.B]);
            both += m.Both;
            chance += m.AreaA * m.AreaB / face.Area;
        }
        return chance > 0 ? both / chance : double.NaN;
    }

    private double FaceScore(int f, int va, IReadOnlyList<MismatchEnergy.Slab> sa, int vb, IReadOnlyList<MismatchEnergy.Slab> sb)
    {
        if (sa.Count == 0 && sb.Count == 0) return 0;
        switch (Type)
        {
            case Kind.Positions:
                return Measure(f, va, sa, vb, sb).Both / MeanArea;
            case Kind.Continuation:
                var face = _faces[f];
                if (face.Weight == 0 || sa.Count == 0 || sb.Count == 0) return 0;
                var (areaA, areaB, both) = Measure(f, va, sa, vb, sb);
                return face.Weight * (both - areaA * areaB / face.Area) / MeanArea;
            default:
                return -Mismatch(f, va, sa, vb, sb) / (MeanArea * Reference);
        }
    }

    // ∫_F |χ_A J_A − χ_B J_B|² dA.
    private double Mismatch(int f, int va, IReadOnlyList<MismatchEnergy.Slab> sa, int vb, IReadOnlyList<MismatchEnergy.Slab> sb)
    {
        if (sa.Count == 0 && sb.Count == 0) return 0;
        var face = _faces[f];
        var (areaA, areaB, both) = Measure(f, va, sa, vb, sb);
        var ja = face.JA[va];
        var jb = face.JB[vb];
        return Dot(ja, ja) * areaA + Dot(jb, jb) * areaB - 2 * Dot(ja, jb) * both;
    }

    // Areas of F covered by A's lamellae, by B's, and by both.
    private (double AreaA, double AreaB, double Both) Measure(int f, int va, IReadOnlyList<MismatchEnergy.Slab> sa, int vb, IReadOnlyList<MismatchEnergy.Slab> sb)
    {
        var face = _faces[f];
        var ga = _grains[face.A]![va];
        var gb = _grains[face.B]![vb];
        double areaA = 0, areaB = 0, both = 0;
        foreach (var slab in sa)
        {
            var pa = MismatchEnergy.ClipToSlab(face.Polygon, ga, slab);
            if (pa.Length < 3) continue;
            areaA += Area(pa);
            foreach (var other in sb)
            {
                var pab = MismatchEnergy.ClipToSlab(pa, gb, other);
                if (pab.Length >= 3) both += Area(pab);
            }
        }
        foreach (var slab in sb)
        {
            var pb = MismatchEnergy.ClipToSlab(face.Polygon, gb, slab);
            if (pb.Length >= 3) areaB += Area(pb);
        }
        return (areaA, areaB, both);
    }

    private static double Area(Vec3[] polygon) => Vec3.Newell(polygon).Length / 2;

    private static (double, double, double) InPlane(BoundaryMismatch.Sym3 e, Vec3 t1, Vec3 t2) =>
        (e.Quadratic(t1, t1), e.Quadratic(t2, t2), e.Quadratic(t1, t2));

    private static double Dot((double, double, double) a, (double, double, double) b) =>
        a.Item1 * b.Item1 + a.Item2 * b.Item2 + 2 * a.Item3 * b.Item3;
}
