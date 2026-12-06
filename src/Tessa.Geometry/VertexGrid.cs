namespace Tessa.Geometry;

// A uniform grid over a fixed set of points, for finding the points near a segment.
internal sealed class VertexGrid
{
    private readonly IReadOnlyList<Vec3> _points;
    private readonly Dictionary<(int, int, int), List<int>> _buckets = [];
    private readonly double _h;

    public VertexGrid(IReadOnlyList<Vec3> points)
    {
        _points = points;
        // About one point per bucket in the unit cube.
        _h = 1.0 / Math.Clamp(Math.Ceiling(Math.Cbrt(Math.Max(points.Count, 1))), 4, 256);
        for (int i = 0; i < points.Count; i++)
        {
            var key = Bucket(points[i]);
            if (!_buckets.TryGetValue(key, out var list)) _buckets[key] = list = [];
            list.Add(i);
        }
    }

    public double CellSize => _h;

    private (int, int, int) Bucket(Vec3 p) =>
        ((int)Math.Floor(p.X / _h), (int)Math.Floor(p.Y / _h), (int)Math.Floor(p.Z / _h));

    // Points in the buckets overlapping the segment's bounding box widened by `margin`.
    public IEnumerable<int> Near(Vec3 a, Vec3 b, double margin)
    {
        var lo = Bucket(new Vec3(Math.Min(a.X, b.X) - margin, Math.Min(a.Y, b.Y) - margin, Math.Min(a.Z, b.Z) - margin));
        var hi = Bucket(new Vec3(Math.Max(a.X, b.X) + margin, Math.Max(a.Y, b.Y) + margin, Math.Max(a.Z, b.Z) + margin));
        for (int x = lo.Item1; x <= hi.Item1; x++)
        for (int y = lo.Item2; y <= hi.Item2; y++)
        for (int z = lo.Item3; z <= hi.Item3; z++)
            if (_buckets.TryGetValue((x, y, z), out var list))
                foreach (int v in list) yield return v;
    }

    // The smallest distance between two of the points, if below the bucket size (otherwise
    // the bucket size, a lower bound).
    public double MinSeparation()
    {
        double best = _h;
        foreach (var ((x, y, z), list) in _buckets)
        {
            foreach (int i in list)
            {
                for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                for (int dz = -1; dz <= 1; dz++)
                {
                    if (!_buckets.TryGetValue((x + dx, y + dy, z + dz), out var other)) continue;
                    foreach (int j in other)
                        if (j > i) best = Math.Min(best, (_points[i] - _points[j]).Length);
                }
            }
        }
        return best;
    }
}
