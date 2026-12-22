using System.Numerics;

namespace Tessa.Design.Rendering;

// The section plane as a 3D view draws it: n · p = Offset, with the range of offsets
// [Min, Max] over which it meets the domain (the inspector's position 0–1 maps onto it).
public readonly record struct ScenePlane(Vector3 Normal, float Offset, float Min, float Max)
{
    public double Position => Max > Min ? Math.Clamp((Offset - Min) / (Max - Min), 0, 1) : 0;
}

// A change of the plane asked for by the 3D view (dragging, the keyboard, a screen reader):
// the new position (0–1) and, when it was tilted, the azimuth and elevation of its normal
// (degrees, SectionPlane.FromAngles), which makes it oblique. Through, when given, is a point
// the plane passes through: the owner takes the position from it (the view's position is
// measured over the box, the owner's range may be the domain's).
public readonly record struct PlaneEdit(double Position, double? Azimuth = null, double? Elevation = null, Vector3? Through = null);

// The maths of the plane handle, kept apart from the control so it can be tested: where the
// plane cuts the box, how a pointer movement on screen moves the plane along its normal, how
// dragging its edge tilts it, and normal ↔ angles.
public static class PlaneGizmo
{
    // The polygon where the plane n · p = offset cuts the box [min, max], counter-clockwise
    // seen from the normal's tip; empty when the plane misses the box.
    public static Vector3[] BoxSection(Vector3 n, float offset, Vector3 min, Vector3 max)
    {
        var points = new List<Vector3>(6);
        Vector3 Corner(int i) => new((i & 1) == 0 ? min.X : max.X, (i >> 1 & 1) == 0 ? min.Y : max.Y, (i >> 2 & 1) == 0 ? min.Z : max.Z);
        for (int i = 0; i < 8; i++)
            for (int axis = 0; axis < 3; axis++)
            {
                if ((i >> axis & 1) != 0) continue;
                var a = Corner(i);
                var b = Corner(i | 1 << axis);
                float da = Vector3.Dot(n, a) - offset, db = Vector3.Dot(n, b) - offset;
                if (da == 0) points.Add(a);
                if (db == 0) points.Add(b);
                if ((da < 0 && db > 0) || (da > 0 && db < 0)) points.Add(a + da / (da - db) * (b - a));
            }
        points = Distinct(points);
        if (points.Count < 3) return [];
        var centre = points.Aggregate(Vector3.Zero, (s, p) => s + p) / points.Count;
        var (e1, e2) = InPlaneBasis(n);
        return [.. points.OrderBy(p => MathF.Atan2(Vector3.Dot(p - centre, e2), Vector3.Dot(p - centre, e1)))];
    }

    // The range of n · p over the box's corners.
    public static (float Min, float Max) Range(Vector3 n, Vector3 min, Vector3 max)
    {
        float lo = 0, hi = 0;
        for (int k = 0; k < 3; k++)
        {
            float c = n[k];
            float a = c * min[k], b = c * max[k];
            lo += MathF.Min(a, b);
            hi += MathF.Max(a, b);
        }
        return (lo, hi);
    }

    // Pixels moved on screen (x right, y down) per world unit along n.
    // basis: the camera's view direction D, right R and up U (unit vectors, world space).
    public static Vector2 ScreenAxis((Vector3 D, Vector3 R, Vector3 U) basis, Vector3 n, float pixelsPerUnit)
    {
        var (_, r, u) = basis;
        return new Vector2(Vector3.Dot(n, r) * pixelsPerUnit, -Vector3.Dot(n, u) * pixelsPerUnit);
    }

    // Below this share of its length on screen the normal points nearly at the viewer (within
    // about 15°): the plane is then moved by dragging up (towards the viewer) and down.
    public const float FacingThreshold = 0.26f;

    // How far along n (world units) a pointer movement moves the plane: the movement projected
    // on the normal's direction on screen. With the normal facing the viewer, dragging up
    // brings the plane towards the viewer.
    public static float AlongNormal(Vector2 delta, (Vector3 D, Vector3 R, Vector3 U) basis, Vector3 n, float pixelsPerUnit)
    {
        var axis = ScreenAxis(basis, n, pixelsPerUnit);
        float length = axis.Length();
        if (length >= FacingThreshold * pixelsPerUnit)
            return Vector2.Dot(delta, axis) / (length * length);
        var (d, _, _) = basis;
        float towards = Vector3.Dot(n, d) >= 0 ? 1 : -1;
        return -delta.Y / pixelsPerUnit * towards;
    }

    // The normal after tilting the plane about its centre so that a point of it at distance
    // radius in the in-plane direction e rises by along (world units) along the normal.
    public static Vector3 Tilt(Vector3 n, Vector3 e, float radius, float along)
    {
        e -= Vector3.Dot(e, n) * n;
        if (e.LengthSquared() < 1e-12f || radius <= 0) return n;
        e = Vector3.Normalize(e);
        float theta = MathF.Atan2(along, radius);
        return Vector3.Normalize(n * MathF.Cos(theta) - e * MathF.Sin(theta));
    }

    // The position (0–1) of the plane through point c with normal n within the box's range.
    public static double PositionThrough(Vector3 n, Vector3 c, Vector3 min, Vector3 max)
    {
        var (lo, hi) = Range(n, min, max);
        return hi > lo ? Math.Clamp((Vector3.Dot(n, c) - lo) / (hi - lo), 0, 1) : 0.5;
    }

    // Azimuth (0–360°) and elevation (−90–90°) of a unit normal, as SectionPlane.FromAngles
    // takes them: n = (cos e cos a, cos e sin a, sin e).
    public static (double Azimuth, double Elevation) Angles(Vector3 n)
    {
        n = Vector3.Normalize(n);
        double elevation = Math.Asin(Math.Clamp(n.Z, -1, 1)) * 180 / Math.PI;
        double azimuth = Math.Abs(n.X) < 1e-9 && Math.Abs(n.Y) < 1e-9 ? 0 : Math.Atan2(n.Y, n.X) * 180 / Math.PI;
        if (azimuth < 0) azimuth += 360;
        return (azimuth, elevation);
    }

    public static Vector3 Normal(double azimuth, double elevation)
    {
        double a = azimuth * Math.PI / 180, e = elevation * Math.PI / 180;
        return new Vector3((float)(Math.Cos(e) * Math.Cos(a)), (float)(Math.Cos(e) * Math.Sin(a)), (float)Math.Sin(e));
    }

    // Distance from p to the segment ab (screen space).
    public static float DistanceToSegment(Vector2 p, Vector2 a, Vector2 b)
    {
        var ab = b - a;
        float t = ab.LengthSquared() > 0 ? Math.Clamp(Vector2.Dot(p - a, ab) / ab.LengthSquared(), 0, 1) : 0;
        return Vector2.Distance(p, a + t * ab);
    }

    // Two unit vectors spanning the plane, (e1, e2, n) right-handed.
    public static (Vector3 E1, Vector3 E2) InPlaneBasis(Vector3 n)
    {
        var helper = MathF.Abs(n.Z) < 0.9f ? Vector3.UnitZ : Vector3.UnitX;
        var e1 = Vector3.Normalize(Vector3.Cross(helper, n));
        return (e1, Vector3.Cross(n, e1));
    }

    private static List<Vector3> Distinct(List<Vector3> points)
    {
        var result = new List<Vector3>(points.Count);
        foreach (var p in points)
            if (!result.Any(q => Vector3.DistanceSquared(p, q) < 1e-10f)) result.Add(p);
        return result;
    }
}
