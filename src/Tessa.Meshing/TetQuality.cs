using Tessa.Geometry;

namespace Tessa.Meshing;

// Shape measures of a (straight-sided) tetrahedron.
public static class TetQuality
{
    public static double SignedVolume(Vec3 a, Vec3 b, Vec3 c, Vec3 d) =>
        Vec3.Dot(b - a, Vec3.Cross(c - a, d - a)) / 6;

    // Smallest of the six dihedral angles, in degrees (70.53° for a regular tetrahedron).
    public static double MinDihedralDegrees(Vec3 a, Vec3 b, Vec3 c, Vec3 d)
    {
        // Outward normals of the faces opposite a, b, c, d.
        Span<Vec3> n =
        [
            Outward(b, c, d, a), Outward(a, c, d, b), Outward(a, b, d, c), Outward(a, b, c, d),
        ];
        double min = double.PositiveInfinity;
        for (int i = 0; i < 4; i++)
            for (int j = i + 1; j < 4; j++)
                min = Math.Min(min, Math.Acos(Math.Clamp(-Vec3.Dot(n[i], n[j]), -1, 1)));
        return min * 180 / Math.PI;
    }

    // 3 × inradius / circumradius: 1 for a regular tetrahedron, 0 for a degenerate one.
    public static double RadiusRatio(Vec3 a, Vec3 b, Vec3 c, Vec3 d)
    {
        double volume = Math.Abs(SignedVolume(a, b, c, d));
        if (volume == 0) return 0;
        double area = (Area(b, c, d) + Area(a, c, d) + Area(a, b, d) + Area(a, b, c));
        double inradius = 3 * volume / area;
        // Products of opposite edge lengths.
        double p = (b - a).Length * (d - c).Length;
        double q = (c - a).Length * (d - b).Length;
        double r = (d - a).Length * (c - b).Length;
        double s = (p + q + r) / 2;
        double circumradius = Math.Sqrt(Math.Max(s * (s - p) * (s - q) * (s - r), 0)) / (6 * volume);
        return 3 * inradius / circumradius;
    }

    private static double Area(Vec3 a, Vec3 b, Vec3 c) => Vec3.Cross(b - a, c - a).Length / 2;

    private static Vec3 Outward(Vec3 p, Vec3 q, Vec3 r, Vec3 opposite)
    {
        var n = Vec3.Cross(q - p, r - p).Normalized();
        return Vec3.Dot(n, opposite - p) > 0 ? -n : n;
    }
}
