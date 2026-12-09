namespace Tessa.Geometry;

// How incompatible the lamella eigenstrains of neighbouring grains are on their shared
// boundary, from the exact nested geometry. A diagnostic: the reference model doesn't use it.
//
// A lamella's eigenstrain sym(b ⊗ n) is compatible across its own twinning plane but, in
// general, not across a grain boundary. A piecewise-constant eigenstrain field is compatible
// across a plane with normal m exactly when its jump Δε satisfies the Hadamard condition
// Δε = sym(c ⊗ m) for some c, i.e. when the in-plane part P Δε P (P = I − m⊗m) vanishes.
// On every piece of a grain boundary,
//   Δε = χ_A ε_A − χ_B ε_B      (χ = 1 on a lamella, 0 on the matrix)
// and the in-plane jump J = P Δε P (a 2×2 symmetric tensor in a basis of the boundary plane)
// is what can't be accommodated without elastic strain. Per pair of grains:
//   MeanSquare   area-weighted mean of |J|² over the boundary (Frobenius norm)
//   Uniform      |mean J|²: the part a homogeneous twinned fraction on each side gives
//   Fluctuation  MeanSquare − Uniform: the part from where lamellae end on the boundary,
//                which the neighbour's lamellae could match or not
// All are dimensionless (strain²). Turning them into an energy needs a stiffness and a length
// scale; that calibration is left to a solver.
public static class BoundaryMismatch
{
    // A symmetric tensor [xx, yy, zz, yz, zx, xy].
    public readonly record struct Sym3(double XX, double YY, double ZZ, double YZ, double ZX, double XY)
    {
        public static Sym3 From(IReadOnlyList<double> v) => new(v[0], v[1], v[2], v[3], v[4], v[5]);

        public Vec3 Times(Vec3 v) => new(
            XX * v.X + XY * v.Y + ZX * v.Z,
            XY * v.X + YY * v.Y + YZ * v.Z,
            ZX * v.X + YZ * v.Y + ZZ * v.Z);

        public double Quadratic(Vec3 u, Vec3 v) => Vec3.Dot(u, Times(v));

        public static Sym3 operator -(Sym3 a, Sym3 b) =>
            new(a.XX - b.XX, a.YY - b.YY, a.ZZ - b.ZZ, a.YZ - b.YZ, a.ZX - b.ZX, a.XY - b.XY);
    }

    public sealed record Contact(int CellA, int CellB, double Area, double MeanSquare, double Uniform)
    {
        public double Fluctuation => Math.Max(MeanSquare - Uniform, 0);
    }

    // eigenstrainOfCell: a grain's lamella eigenstrain (sample frame) by its cell index.
    public static IReadOnlyList<Contact> Compute(NestedGeometry geometry, Func<int, Sym3> eigenstrainOfCell)
    {
        var pieces = new Dictionary<(int, int), List<(double Area, Sym3 Jump, Vec3 Normal)>>();
        var zero = default(Sym3);
        for (int f = 0; f < geometry.Faces.Count; f++)
        {
            var face = geometry.Faces[f];
            if (face.Kind != FaceKind.GrainBoundary || face.Back < 0) continue;
            var front = geometry.SubCells[face.Front];
            var back = geometry.SubCells[face.Back];
            if (front.Grain == back.Grain) continue;
            var newell = Vec3.Newell(geometry.Polygon(f));
            bool swap = front.Grain > back.Grain;
            var (a, b) = swap ? (back, front) : (front, back);
            Sym3 Strain(SubCell s) => s.IsLamella ? eigenstrainOfCell(geometry.Grains[s.Grain].Cell) : zero;
            var key = (a.Grain, b.Grain);
            if (!pieces.TryGetValue(key, out var list)) pieces[key] = list = [];
            list.Add((newell.Length / 2, Strain(a) - Strain(b), swap ? -newell : newell));
        }

        return pieces.OrderBy(kv => kv.Key).Select(kv =>
        {
            var list = kv.Value;
            double area = list.Sum(p => p.Area);
            // The boundary of two convex cells is planar: one basis for all its pieces.
            var (t1, t2) = PlaneBasis(list.Aggregate(Vec3.Zero, (s, p) => s + p.Normal).Normalized());
            double sq = 0, m11 = 0, m22 = 0, m12 = 0;
            foreach (var (pieceArea, jump, _) in list)
            {
                double j11 = jump.Quadratic(t1, t1), j22 = jump.Quadratic(t2, t2), j12 = jump.Quadratic(t1, t2);
                sq += pieceArea * (j11 * j11 + j22 * j22 + 2 * j12 * j12);
                m11 += pieceArea * j11;
                m22 += pieceArea * j22;
                m12 += pieceArea * j12;
            }
            m11 /= area; m22 /= area; m12 /= area;
            var (ga, gb) = kv.Key;
            return new Contact(geometry.Grains[ga].Cell, geometry.Grains[gb].Cell, area,
                sq / area, m11 * m11 + m22 * m22 + 2 * m12 * m12);
        }).ToList();
    }

    // Area-weighted means over contacts: (MeanSquare, Uniform, Fluctuation).
    public static (double MeanSquare, double Uniform, double Fluctuation) Pooled(IEnumerable<Contact> contacts)
    {
        double area = 0, ms = 0, uniform = 0;
        foreach (var c in contacts)
        {
            area += c.Area;
            ms += c.Area * c.MeanSquare;
            uniform += c.Area * c.Uniform;
        }
        return area > 0 ? (ms / area, uniform / area, (ms - uniform) / area) : (double.NaN, double.NaN, double.NaN);
    }

    // Two orthonormal vectors spanning the plane with unit normal m.
    internal static (Vec3, Vec3) PlaneBasis(Vec3 m)
    {
        var helper = Math.Abs(m.X) < 0.9 ? new Vec3(1, 0, 0) : new Vec3(0, 1, 0);
        var t1 = Vec3.Cross(m, helper).Normalized();
        return (t1, Vec3.Cross(m, t1));
    }
}
