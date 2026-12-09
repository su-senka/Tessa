namespace Tessa.Geometry;

// Geometry for the min-TSED search's treatment of the unit cube's faces
// (ModelOptions.MismatchCubeFaces): boundaries across a periodic cube, and the volume of a
// clipped grain between two planes.
public static class CubeWalls
{
    // A grain's face on a cube wall: the axis it is normal to (0 = x, 1 = y, 2 = z), whether
    // it lies on the upper wall (coordinate 1) or the lower one (0), and its polygon.
    public readonly record struct WallFace(int Cell, int Axis, bool Upper, Vec3[] Polygon);

    // The boundaries of a periodic cube: each lower-wall face meets the upper-wall faces of
    // the same axis where they overlap after translating them by −e_axis. Returns per patch the
    // lower grain A, the upper grain B, the patch on the lower wall and the offset e_axis
    // (B's points are the patch's plus it), as MismatchEnergy takes them. A grain meeting
    // itself across the cube is left out.
    public static List<(int A, int B, Vec3[] Polygon, Vec3 OffsetB)> PeriodicPatches(IEnumerable<WallFace> faces, double minArea = 1e-14)
    {
        var patches = new List<(int, int, Vec3[], Vec3)>();
        var all = faces.ToList();
        for (int axis = 0; axis < 3; axis++)
        {
            var e = axis switch { 0 => new Vec3(1, 0, 0), 1 => new Vec3(0, 1, 0), _ => new Vec3(0, 0, 1) };
            var lower = all.Where(f => f.Axis == axis && !f.Upper).ToList();
            var upper = all.Where(f => f.Axis == axis && f.Upper)
                .Select(f => (f.Cell, Polygon: f.Polygon.Select(p => p - e).ToArray()))
                .ToList();
            var upperBoxes = upper.Select(u => Box(u.Polygon)).ToList();
            foreach (var a in lower)
            {
                var boxA = Box(a.Polygon);
                for (int k = 0; k < upper.Count; k++)
                {
                    var (b, polygon) = upper[k];
                    if (b == a.Cell || !Overlap(boxA, upperBoxes[k])) continue;
                    var patch = Intersect(a.Polygon, polygon, e);
                    if (patch.Length >= 3 && Vec3.Newell(patch).Length / 2 > minArea)
                        patches.Add((a.Cell, b, patch, e));
                }
            }
        }
        return patches;
    }

    // The part of convex polygon p inside convex polygon q, both in the plane normal to n.
    internal static Vec3[] Intersect(Vec3[] p, Vec3[] q, Vec3 n)
    {
        double orientation = Math.Sign(Vec3.Dot(Vec3.Newell(q), n));
        var result = p;
        for (int i = 0; i < q.Length && result.Length >= 3; i++)
        {
            var q0 = q[i];
            var edge = q[(i + 1) % q.Length] - q0;
            result = MismatchEnergy.ClipHalf(result, x => orientation * Vec3.Dot(Vec3.Cross(edge, x - q0), n));
        }
        return result;
    }

    // Volume of the convex polyhedron with the given faces (consistently oriented, closed)
    // where lower ≤ (x − g)·n ≤ upper, with n a unit vector.
    public static double SlabVolume(IReadOnlyList<Vec3[]> faces, Vec3 g, Vec3 n, double lower, double upper) =>
        Math.Max(0, Below(faces, g, n, upper) - Below(faces, g, n, lower));

    // Volume where (x − g)·n ≤ c. By the divergence theorem, V = (1/3) Σ_F x_F·N_F A_F over the
    // clipped faces and the cap {(x − g)·n = c}; the cap's area follows from the clipped faces,
    // whose vector areas sum to −n·A_cap.
    private static double Below(IReadOnlyList<Vec3[]> faces, Vec3 g, Vec3 n, double c)
    {
        double sum = 0, orientation = 0;
        var vectorArea = new Vec3(0, 0, 0);
        foreach (var face in faces)
        {
            var whole = Vec3.Newell(face);
            orientation += Vec3.Dot(face[0], whole);
            var part = MismatchEnergy.ClipHalf(face, x => c - Vec3.Dot(x - g, n));
            if (part.Length < 3) continue;
            var newell = Vec3.Newell(part);
            sum += Vec3.Dot(part[0], newell);
            vectorArea += newell;
        }
        // Newell vectors are 2 × vector area. Cap: outward normal +n, area −n·Σ(N_F A_F).
        double cap = -Vec3.Dot(vectorArea, n) / 2;
        double volume = sum / 6 + (Vec3.Dot(g, n) + c) * cap / 3;
        // Faces oriented inwards give the negative of every term.
        return orientation < 0 ? -volume : volume;
    }

    private static (Vec3 Min, Vec3 Max) Box(Vec3[] polygon) =>
        (polygon.Aggregate((a, b) => new Vec3(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z))),
         polygon.Aggregate((a, b) => new Vec3(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z))));

    private static bool Overlap((Vec3 Min, Vec3 Max) a, (Vec3 Min, Vec3 Max) b) =>
        a.Min.X <= b.Max.X + 1e-12 && b.Min.X <= a.Max.X + 1e-12 &&
        a.Min.Y <= b.Max.Y + 1e-12 && b.Min.Y <= a.Max.Y + 1e-12 &&
        a.Min.Z <= b.Max.Z + 1e-12 && b.Min.Z <= a.Max.Z + 1e-12;
}
