namespace Tessa.Geometry;

// A boundary segment of an exact planar section: where the plane crosses a face between two
// sub-cells, so the sub-cells' section polygons share this segment. Front and Back are the
// face's sub-cells (NestedGeometry.SubCells), Kind its kind (Layer: between two layers of one
// grain; GrainBoundary: between two grains).
public sealed record SectionSegment(int Face, int Front, int Back, FaceKind Kind, Vec3 A, Vec3 B)
{
    public double Length => (B - A).Length;
}

// Which section polygons of a nested tessellation touch, and along what: the plane cut through
// every interior face. Faces on the cube's walls and faces the plane only touches (a vertex or
// an edge, or a face lying in the plane) give no segment, as in PlaneSection.Cut.
public static class SectionAdjacency
{
    private const double OnPlane = 1e-12;

    public static List<SectionSegment> Compute(NestedGeometry geometry, SectionPlane plane)
    {
        var side = geometry.Vertices.Select(p => Vec3.Dot(plane.Normal, p) - plane.Offset).ToArray();
        var result = new List<SectionSegment>();
        for (int f = 0; f < geometry.Faces.Count; f++)
        {
            var face = geometry.Faces[f];
            if (face.Back < 0 || face.Kind == FaceKind.Wall) continue;
            if (Cut(geometry.Vertices, side, face.Vertices) is { } segment)
                result.Add(new SectionSegment(f, face.Front, face.Back, face.Kind, segment.A, segment.B));
        }
        return result;
    }

    // The segment where the plane crosses a convex polygon (null unless it has vertices strictly
    // on both sides).
    internal static (Vec3 A, Vec3 B)? Cut(IReadOnlyList<Vec3> vertices, double[] side, int[] polygon)
    {
        bool above = false, below = false;
        foreach (int v in polygon)
        {
            if (side[v] > OnPlane) above = true;
            if (side[v] < -OnPlane) below = true;
        }
        if (!above || !below) return null;

        var points = new List<Vec3>(4);
        for (int k = 0; k < polygon.Length; k++)
        {
            int a = polygon[k], b = polygon[(k + 1) % polygon.Length];
            double sa = side[a], sb = side[b];
            if (Math.Abs(sa) <= OnPlane) points.Add(vertices[a]);
            else if ((sa > OnPlane && sb < -OnPlane) || (sa < -OnPlane && sb > OnPlane))
                points.Add(vertices[a] + sa / (sa - sb) * (vertices[b] - vertices[a]));
        }
        // A convex polygon meets the plane in a segment: its two farthest points.
        double best = -1;
        (Vec3, Vec3) ends = default;
        for (int i = 0; i < points.Count; i++)
            for (int j = i + 1; j < points.Count; j++)
            {
                double d = (points[i] - points[j]).Length;
                if (d > best) (best, ends) = (d, (points[i], points[j]));
            }
        return best > 0 ? ends : null;
    }
}
