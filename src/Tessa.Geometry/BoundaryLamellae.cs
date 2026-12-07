namespace Tessa.Geometry;

// How lamellae of neighbouring grains meet on their shared boundary, from the exact nested
// geometry (grain-boundary faces are split along both grains' layers, so every piece is
// matrix or lamella on each side).
//
// Per pair of grains sharing a boundary (both inside the cube):
//   Area        the shared boundary's area |F|
//   LamellaA/B  area of F that is lamella on grain A's / B's side
//   Both        area of F that is lamella on both sides
//   Overlap     Both · |F| / (LamellaA · LamellaB): 1 when the two grains' lamella traces
//               cover F independently of each other, > 1 when lamellae continue across the
//               boundary more often than that, < 1 when they avoid each other; NaN unless
//               both sides have lamella area on F
//   TraceAngle  angle (degrees, 0–90) between the two twin planes' traces on F (the lines
//               n_A × n_F and n_B × n_F, with n_F F's area-weighted normal); NaN unless both
//               grains have lamellae
public static class BoundaryLamellae
{
    public sealed record Contact(int CellA, int CellB, double Area, double LamellaA, double LamellaB, double Both,
        bool TwinnedA, bool TwinnedB)
    {
        public double Overlap => LamellaA > 0 && LamellaB > 0 ? Both * Area / (LamellaA * LamellaB) : double.NaN;
        public double TraceAngle { get; init; } = double.NaN;
    }

    public static IReadOnlyList<Contact> Compute(NestedGeometry geometry)
    {
        var acc = new Dictionary<(int, int), (double Area, double A, double B, double Both, Vec3 Normal)>();
        for (int f = 0; f < geometry.Faces.Count; f++)
        {
            var face = geometry.Faces[f];
            if (face.Kind != FaceKind.GrainBoundary || face.Back < 0) continue;
            var front = geometry.SubCells[face.Front];
            var back = geometry.SubCells[face.Back];
            if (front.Grain == back.Grain) continue;
            var newell = Vec3.Newell(geometry.Polygon(f));
            double area = newell.Length / 2;
            // Order the pair by grain index; orient the normal from the first grain to the second.
            bool swap = front.Grain > back.Grain;
            var (a, b) = swap ? (back, front) : (front, back);
            var normal = swap ? -newell : newell;
            var key = (a.Grain, b.Grain);
            acc.TryGetValue(key, out var s);
            acc[key] = (s.Area + area,
                s.A + (a.IsLamella ? area : 0),
                s.B + (b.IsLamella ? area : 0),
                s.Both + (a.IsLamella && b.IsLamella ? area : 0),
                s.Normal + normal);
        }

        return acc.OrderBy(kv => kv.Key).Select(kv =>
        {
            var (ga, gb) = kv.Key;
            var A = geometry.Grains[ga];
            var B = geometry.Grains[gb];
            bool twinnedA = A.IsLamella.Any(x => x), twinnedB = B.IsLamella.Any(x => x);
            var s = kv.Value;
            double angle = double.NaN;
            if (twinnedA && twinnedB && s.Normal.Length > 0)
            {
                var nf = s.Normal.Normalized();
                var ta = Vec3.Cross(A.Normal, nf);
                var tb = Vec3.Cross(B.Normal, nf);
                if (ta.Length > 1e-12 && tb.Length > 1e-12)
                    angle = Math.Acos(Math.Clamp(Math.Abs(Vec3.Dot(ta.Normalized(), tb.Normalized())), 0, 1)) * 180 / Math.PI;
            }
            return new Contact(A.Cell, B.Cell, s.Area, s.A, s.B, s.Both, twinnedA, twinnedB) { TraceAngle = angle };
        }).ToList();
    }

    // Pooled overlap: Σ Both / Σ (LamellaA · LamellaB / Area) over the contacts where both
    // sides have lamella area — the area-weighted version of Overlap.
    public static double PooledOverlap(IEnumerable<Contact> contacts)
    {
        double both = 0, expected = 0;
        foreach (var c in contacts)
        {
            if (!(c.LamellaA > 0 && c.LamellaB > 0)) continue;
            both += c.Both;
            expected += c.LamellaA * c.LamellaB / c.Area;
        }
        return expected > 0 ? both / expected : double.NaN;
    }
}
