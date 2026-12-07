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
public sealed class MismatchEnergy
{
    public readonly record struct Slab(double Lower, double Upper);

    public sealed record Grain(Vec3 Generator, Vec3 Normal, BoundaryMismatch.Sym3 Eigenstrain);

    private sealed record Face(int A, int B, Vec3[] Polygon, double Area, double SquareA, double SquareB, double Cross);

    private readonly IReadOnlyList<Grain?> _grains;
    private readonly List<Face> _faces = [];
    private readonly List<int>[] _facesOf;

    // grains: per cell index, null for cells without boundary faces. faces: the planar
    // boundary polygons between cells A and B (each boundary once).
    public MismatchEnergy(IReadOnlyList<Grain?> grains, IEnumerable<(int A, int B, Vec3[] Polygon)> faces)
    {
        _grains = grains;
        _facesOf = new List<int>[grains.Count];
        for (int i = 0; i < grains.Count; i++) _facesOf[i] = [];
        foreach (var (a, b, polygon) in faces)
        {
            var newell = Vec3.Newell(polygon);
            double area = newell.Length / 2;
            if (area <= 0) continue;
            var (t1, t2) = BoundaryMismatch.PlaneBasis(newell.Normalized());
            var ja = InPlane(grains[a]!.Eigenstrain, t1, t2);
            var jb = InPlane(grains[b]!.Eigenstrain, t1, t2);
            _faces.Add(new Face(a, b, polygon, area, Dot(ja, ja), Dot(jb, jb), Dot(ja, jb)));
            _facesOf[a].Add(_faces.Count - 1);
            _facesOf[b].Add(_faces.Count - 1);
        }
    }

    public double BoundaryArea => _faces.Sum(f => f.Area);

    public int FaceCount => _faces.Count;

    // Σ_F ∫_F |J|² dA over all faces, with slabs[cell] each cell's lamella slabs.
    public double Total(IReadOnlyList<IReadOnlyList<Slab>> slabs)
    {
        double total = 0;
        for (int f = 0; f < _faces.Count; f++)
            total += FaceEnergy(f, slabs[_faces[f].A], slabs[_faces[f].B]);
        return total;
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
        var ga = _grains[face.A]!;
        var gb = _grains[face.B]!;
        double areaA = 0, areaB = 0, both = 0;
        foreach (var sa in slabsA)
        {
            var pa = ClipToSlab(face.Polygon, ga, sa);
            if (pa.Length < 3) continue;
            areaA += Area(pa);
            foreach (var sb in slabsB)
            {
                var pab = ClipToSlab(pa, gb, sb);
                if (pab.Length >= 3) both += Area(pab);
            }
        }
        foreach (var sb in slabsB)
        {
            var pb = ClipToSlab(face.Polygon, gb, sb);
            if (pb.Length >= 3) areaB += Area(pb);
        }
        return face.SquareA * areaA + face.SquareB * areaB - 2 * face.Cross * both;
    }

    private static double Area(Vec3[] polygon) => Vec3.Newell(polygon).Length / 2;

    // The part of a convex polygon with lower ≤ (p − g)·n ≤ upper.
    internal static Vec3[] ClipToSlab(Vec3[] polygon, Grain grain, Slab slab)
    {
        var lowerCut = ClipHalf(polygon, p => Vec3.Dot(p - grain.Generator, grain.Normal) - slab.Lower);
        return lowerCut.Length < 3 ? lowerCut : ClipHalf(lowerCut, p => slab.Upper - Vec3.Dot(p - grain.Generator, grain.Normal));
    }

    // Sutherland–Hodgman: keeps the part where side(p) ≥ 0.
    private static Vec3[] ClipHalf(Vec3[] polygon, Func<Vec3, double> side)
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
