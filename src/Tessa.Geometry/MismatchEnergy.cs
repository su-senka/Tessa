namespace Tessa.Geometry;

// The boundary mismatch of BoundaryMismatch, summed over all grain boundaries, evaluated
// directly from the grains' lamella slabs instead of the nested geometry, so that one grain's
// lamellae can be changed cheaply (MismatchSearch).
//
// On a boundary face F between grains A and B with in-plane eigenstrains J_A = P ε_A P and
// J_B = P ε_B P (P projects onto F's plane),
//   ∫_F |χ_A J_A − χ_B J_B|² dA = |J_A|² |F ∩ L_A| + |J_B|² |F ∩ L_B| − 2 J_A:J_B |F ∩ L_A ∩ L_B|
// with L the union of a grain's lamella slabs. A grain's slab is the set of points with
// lower ≤ (p − g)·n ≤ upper (g the grain's generator, n its unit twinning normal); its
// slabs don't overlap. The total is Σ_F ∫_F |J|² dA; divided by the boundary area it is the
// pooled mean square of BoundaryMismatch.
//
// A face can pair grain A with a translated copy of grain B (offset: B's points are A's plus
// the offset), for boundaries across a periodic cell: patches of opposite cube walls.
public sealed class MismatchEnergy
{
    public readonly record struct Slab(double Lower, double Upper);

    // Size: a length for the grain (MismatchSearch uses the cube root of its clipped volume);
    // only Components uses it.
    public sealed record Grain(Vec3 Generator, Vec3 Normal, BoundaryMismatch.Sym3 Eigenstrain)
    {
        public double Size { get; init; } = 1;
    }

    // The total split per face F into its uniform part |∫_F J dA|² / |F| (the mismatch of a
    // homogeneous twinned fraction on each side) and the fluctuation, the rest; each also
    // weighted by a length: the uniform part by the mean size of the two grains, the
    // fluctuation by the mean thickness of the lamellae on F (area-weighted over both sides).
    // Candidate terms for a proxy of the elastic energy: a uniform mismatch relaxes over the
    // grain, a fluctuating one over about a lamella thickness.
    public sealed record Parts(double Uniform, double Fluctuation, double UniformTimesSize, double FluctuationTimesThickness);

    private sealed record Face(int A, int B, Vec3[] Polygon, double Area, double SquareA, double SquareB, double Cross, Grain? ShiftedB);

    private readonly IReadOnlyList<Grain?> _grains;
    private readonly List<Face> _faces = [];
    private readonly List<int>[] _facesOf;

    // grains: per cell index, null for cells without boundary faces. faces: the planar
    // boundary polygons between cells A and B (each boundary once).
    // fluctuationScale ℓ = 0: Total and Change are Σ_F ∫|J|² dA. ℓ > 0: Σ_F (U_F + Φ_F h_F / ℓ),
    // with U_F and Φ_F the uniform and fluctuating parts of face F (see Parts) and h_F the mean
    // thickness of the lamellae on F.
    public MismatchEnergy(IReadOnlyList<Grain?> grains, IEnumerable<(int A, int B, Vec3[] Polygon)> faces, double fluctuationScale = 0)
        : this(grains, faces.Select(f => (f.A, f.B, f.Polygon, default(Vec3))), fluctuationScale)
    {
    }

    // faces with offsets: polygon in A's position, B translated by −offset to meet it there.
    // A face of a grain with itself (A = B) is not allowed.
    public MismatchEnergy(IReadOnlyList<Grain?> grains, IEnumerable<(int A, int B, Vec3[] Polygon, Vec3 OffsetB)> faces, double fluctuationScale = 0)
    {
        if (!(fluctuationScale >= 0)) throw new ArgumentOutOfRangeException(nameof(fluctuationScale));
        FluctuationScale = fluctuationScale;
        _grains = grains;
        _facesOf = new List<int>[grains.Count];
        for (int i = 0; i < grains.Count; i++) _facesOf[i] = [];
        foreach (var (a, b, polygon, offset) in faces)
        {
            if (a == b) throw new ArgumentException("A face needs two different grains.", nameof(faces));
            var newell = Vec3.Newell(polygon);
            double area = newell.Length / 2;
            if (area <= 0) continue;
            var (t1, t2) = BoundaryMismatch.PlaneBasis(newell.Normalized());
            var ja = InPlane(grains[a]!.Eigenstrain, t1, t2);
            var jb = InPlane(grains[b]!.Eigenstrain, t1, t2);
            var shifted = offset == default ? null : grains[b]! with { Generator = grains[b]!.Generator - offset };
            _faces.Add(new Face(a, b, polygon, area, Dot(ja, ja), Dot(jb, jb), Dot(ja, jb), shifted));
            _facesOf[a].Add(_faces.Count - 1);
            _facesOf[b].Add(_faces.Count - 1);
        }
    }

    public double FluctuationScale { get; }

    public double BoundaryArea => _faces.Sum(f => f.Area);

    public int FaceCount => _faces.Count;

    // The energy over all faces (Σ_F ∫_F |J|² dA without a fluctuation scale), with
    // slabs[cell] each cell's lamella slabs.
    public double Total(IReadOnlyList<IReadOnlyList<Slab>> slabs)
    {
        double total = 0;
        for (int f = 0; f < _faces.Count; f++)
            total += FaceEnergy(f, slabs[_faces[f].A], slabs[_faces[f].B]);
        return total;
    }

    public Parts Components(IReadOnlyList<IReadOnlyList<Slab>> slabs)
    {
        double uniform = 0, fluctuation = 0, uniformSize = 0, fluctuationThickness = 0;
        for (int f = 0; f < _faces.Count; f++)
        {
            var face = _faces[f];
            var m = Measure(f, slabs[face.A], slabs[face.B]);
            double total = face.SquareA * m.AreaA + face.SquareB * m.AreaB - 2 * face.Cross * m.Both;
            double u = Uniform(face, m.AreaA, m.AreaB);
            double size = (_grains[face.A]!.Size + _grains[face.B]!.Size) / 2;
            double covered = m.AreaA + m.AreaB;
            double thickness = covered > 0 ? m.ThicknessArea / covered : 0;
            uniform += u;
            fluctuation += total - u;
            uniformSize += u * size;
            fluctuationThickness += (total - u) * thickness;
        }
        return new Parts(uniform, fluctuation, uniformSize, fluctuationThickness);
    }

    // The change of Total when `cell`'s slabs change from slabs[cell] to `replacement`.
    public double Change(int cell, IReadOnlyList<Slab> replacement, IReadOnlyList<IReadOnlyList<Slab>> slabs)
    {
        double change = 0;
        foreach (int f in _facesOf[cell])
        {
            var face = _faces[f];
            var (a, b) = face.A == cell ? (replacement, slabs[face.B]) : (slabs[face.A], replacement);
            change += FaceEnergy(f, a, b) - FaceEnergy(f, slabs[face.A], slabs[face.B]);
        }
        return change;
    }

    private double FaceEnergy(int f, IReadOnlyList<Slab> slabsA, IReadOnlyList<Slab> slabsB)
    {
        if (slabsA.Count == 0 && slabsB.Count == 0) return 0;
        var face = _faces[f];
        var m = Measure(f, slabsA, slabsB);
        double total = face.SquareA * m.AreaA + face.SquareB * m.AreaB - 2 * face.Cross * m.Both;
        if (FluctuationScale <= 0) return total;
        double uniform = Uniform(face, m.AreaA, m.AreaB);
        double covered = m.AreaA + m.AreaB;
        double thickness = covered > 0 ? m.ThicknessArea / covered : 0;
        return uniform + (total - uniform) * thickness / FluctuationScale;
    }

    // |∫_F J dA|² / |F| = |J_A a_A − J_B a_B|² / |F|.
    private static double Uniform(Face face, double areaA, double areaB) =>
        (face.SquareA * areaA * areaA + face.SquareB * areaB * areaB - 2 * face.Cross * areaA * areaB) / face.Area;

    // Areas of F covered by A's lamellae, by B's, by both, and Σ (slab area × slab thickness).
    private (double AreaA, double AreaB, double Both, double ThicknessArea) Measure(int f, IReadOnlyList<Slab> slabsA, IReadOnlyList<Slab> slabsB)
    {
        var face = _faces[f];
        var ga = _grains[face.A]!;
        var gb = face.ShiftedB ?? _grains[face.B]!;
        double areaA = 0, areaB = 0, both = 0, thicknessArea = 0;
        foreach (var sa in slabsA)
        {
            var pa = ClipToSlab(face.Polygon, ga, sa);
            if (pa.Length < 3) continue;
            double a = Area(pa);
            areaA += a;
            thicknessArea += a * (sa.Upper - sa.Lower);
            foreach (var sb in slabsB)
            {
                var pab = ClipToSlab(pa, gb, sb);
                if (pab.Length >= 3) both += Area(pab);
            }
        }
        foreach (var sb in slabsB)
        {
            var pb = ClipToSlab(face.Polygon, gb, sb);
            if (pb.Length < 3) continue;
            double b = Area(pb);
            areaB += b;
            thicknessArea += b * (sb.Upper - sb.Lower);
        }
        return (areaA, areaB, both, thicknessArea);
    }

    private static double Area(Vec3[] polygon) => Vec3.Newell(polygon).Length / 2;

    // The part of a convex polygon with lower ≤ (p − g)·n ≤ upper.
    internal static Vec3[] ClipToSlab(Vec3[] polygon, Grain grain, Slab slab)
    {
        var lowerCut = ClipHalf(polygon, p => Vec3.Dot(p - grain.Generator, grain.Normal) - slab.Lower);
        return lowerCut.Length < 3 ? lowerCut : ClipHalf(lowerCut, p => slab.Upper - Vec3.Dot(p - grain.Generator, grain.Normal));
    }

    // Sutherland–Hodgman: keeps the part where side(p) ≥ 0.
    internal static Vec3[] ClipHalf(Vec3[] polygon, Func<Vec3, double> side)
    {
        var result = new List<Vec3>(polygon.Length + 2);
        for (int i = 0; i < polygon.Length; i++)
        {
            var p = polygon[i];
            var q = polygon[(i + 1) % polygon.Length];
            double sp = side(p), sq = side(q);
            if (sp >= 0) result.Add(p);
            if ((sp >= 0) != (sq >= 0))
                result.Add(p + (sp / (sp - sq)) * (q - p));
        }
        return [.. result];
    }

    private static (double, double, double) InPlane(BoundaryMismatch.Sym3 e, Vec3 t1, Vec3 t2) =>
        (e.Quadratic(t1, t1), e.Quadratic(t2, t2), e.Quadratic(t1, t2));

    // Frobenius inner product of two in-plane symmetric tensors (11, 22, 12).
    private static double Dot((double, double, double) a, (double, double, double) b) =>
        a.Item1 * b.Item1 + a.Item2 * b.Item2 + 2 * a.Item3 * b.Item3;
}
