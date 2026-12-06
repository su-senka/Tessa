namespace Tessa.Geometry;

internal static class GeometryChecks
{
    public static GeometryReport Measure(
        NestedGeometry geometry, VertexGrid grid, double weldTolerance, double maxWeld, int unpairedGrainFaces,
        IReadOnlyList<double>? exactSubCellVolumes, IReadOnlyList<double>? exactGrainVolumes)
    {
        var positions = geometry.Vertices;
        int n = geometry.SubCells.Count;

        // Unit outward normals of the faces (seen from Front).
        var normals = geometry.Faces
            .Select(f => Vec3.Newell(f.Vertices.Select(v => positions[v]).ToList()))
            .ToList();
        double smallestArea = normals.Count == 0 ? 0 : normals.Min(v => v.Length) / 2;

        int empty = 0, open = 0;
        double minDihedral = Math.PI;
        var edgeFaces = new Dictionary<(int, int), List<Vec3>>();
        var directed = new Dictionary<(int, int), int>();
        for (int c = 0; c < n; c++)
        {
            var faces = geometry.SubCellFaces[c];
            if (faces.Count == 0) { empty++; continue; }
            edgeFaces.Clear();
            directed.Clear();
            foreach (var (f, front) in faces)
            {
                var poly = geometry.Faces[f].Vertices;
                var outward = (front ? 1.0 : -1.0) * normals[f].Normalized();
                for (int i = 0; i < poly.Length; i++)
                {
                    int a = poly[i], b = poly[(i + 1) % poly.Length];
                    var e = front ? (a, b) : (b, a);
                    directed[e] = directed.GetValueOrDefault(e) + 1;
                    var key = (Math.Min(a, b), Math.Max(a, b));
                    if (!edgeFaces.TryGetValue(key, out var list)) edgeFaces[key] = list = [];
                    list.Add(outward);
                }
            }
            bool closed = directed.All(kv => kv.Value == 1 && directed.GetValueOrDefault((kv.Key.Item2, kv.Key.Item1)) == 1);
            if (!closed) open++;
            foreach (var list in edgeFaces.Values)
            {
                if (list.Count != 2) continue;
                double between = Math.Acos(Math.Clamp(Vec3.Dot(list[0], list[1]), -1, 1));
                if (between < 1e-9) continue; // coplanar neighbours
                minDihedral = Math.Min(minDihedral, Math.PI - between);
            }
        }

        double shortest = double.MaxValue;
        foreach (var face in geometry.Faces)
            for (int i = 0; i < face.Vertices.Length; i++)
                shortest = Math.Min(shortest,
                    (positions[face.Vertices[i]] - positions[face.Vertices[(i + 1) % face.Vertices.Length]]).Length);

        double maxSubCellError = 0, maxGrainError = 0;
        var volumes = Enumerable.Range(0, n).Select(geometry.Volume).ToArray();
        if (exactSubCellVolumes is not null)
            for (int c = 0; c < n; c++)
                maxSubCellError = Math.Max(maxSubCellError, Math.Abs(volumes[c] - exactSubCellVolumes[c]));
        if (exactGrainVolumes is not null)
        {
            var perGrain = new double[geometry.Grains.Count];
            foreach (var s in geometry.SubCells) perGrain[s.Grain] += volumes[s.Id];
            for (int g = 0; g < perGrain.Length; g++)
                maxGrainError = Math.Max(maxGrainError, Math.Abs(perGrain[g] - exactGrainVolumes[g]));
        }

        return new GeometryReport
        {
            WeldTolerance = weldTolerance,
            MaxWeldDistance = maxWeld,
            MinVertexSeparation = grid.MinSeparation(),
            SubCells = n,
            Faces = geometry.Faces.Count,
            Vertices = positions.Count,
            EmptySubCells = empty,
            OpenSubCells = open,
            UnpairedGrainFaces = unpairedGrainFaces,
            MaxSubCellVolumeError = maxSubCellError,
            MaxGrainVolumeError = maxGrainError,
            ThinnestLayer = geometry.SubCells.Count == 0 ? 0 : geometry.SubCells.Min(s => s.Upper - s.Lower),
            ShortestEdge = shortest == double.MaxValue ? 0 : shortest,
            SmallestFaceArea = smallestArea,
            SmallestDihedralDegrees = minDihedral * 180 / Math.PI,
        };
    }
}
