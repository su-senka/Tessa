using Tessa.Geometry;

namespace Tessa.UnitTests;

// Hand-made nested tessellations of boxes for tests: grains side by side along x (each spanning
// the cube in y and z), each split into layers along y, so a section z = c shows them as
// rectangles. Faces are the exact overlaps of touching boxes (no shared vertices needed).
internal static class BoxGeometry
{
    // A grain: its x range, layers along y (bounds and which are lamellae) and twin normal.
    internal sealed record Grain(double X0, double X1, double[] Bounds, bool[] Lamella, Vec3 Normal);

    internal static NestedGeometry Build(params Grain[] grains)
    {
        var boxes = new List<(Vec3 Min, Vec3 Max)>();
        var subCells = new List<SubCell>();
        var layers = new List<GrainLayers>();
        for (int g = 0; g < grains.Length; g++)
        {
            var grain = grains[g];
            int n = grain.Lamella.Length;
            layers.Add(new GrainLayers(g, grain.Normal, Vec3.Zero, grain.Bounds[..n], grain.Bounds[1..], grain.Lamella));
            for (int k = 0; k < n; k++)
            {
                subCells.Add(new SubCell(subCells.Count, g, k, grain.Lamella[k], grain.Bounds[k], grain.Bounds[k + 1]));
                boxes.Add((new Vec3(grain.X0, grain.Bounds[k], 0), new Vec3(grain.X1, grain.Bounds[k + 1], 1)));
            }
        }

        var vertices = new List<Vec3>();
        var faces = new List<GeometryFace>();
        var cellFaces = subCells.Select(_ => new List<(int, bool)>()).ToList();
        double C(Vec3 v, int axis) => axis == 0 ? v.X : axis == 1 ? v.Y : v.Z;
        Vec3 P(int axis, double a, double b, double c) => axis switch
        {
            0 => new Vec3(a, b, c),
            1 => new Vec3(c, a, b),
            _ => new Vec3(b, c, a),
        };
        // The rectangle of plane axis = at, spanning [b0, b1] × [d0, d1] in the next two axes
        // (cyclic), its normal along +axis.
        void Add(int axis, double at, double b0, double b1, double d0, double d1, int front, int back, FaceKind kind)
        {
            int v = vertices.Count;
            vertices.AddRange([P(axis, at, b0, d0), P(axis, at, b1, d0), P(axis, at, b1, d1), P(axis, at, b0, d1)]);
            faces.Add(new GeometryFace([v, v + 1, v + 2, v + 3], front, back, kind, 0));
            cellFaces[front].Add((faces.Count - 1, true));
            if (back >= 0) cellFaces[back].Add((faces.Count - 1, false));
        }

        for (int i = 0; i < boxes.Count; i++)
            for (int axis = 0; axis < 3; axis++)
            {
                int b = (axis + 1) % 3, d = (axis + 2) % 3;
                var (min, max) = boxes[i];
                // Walls: the box's sides on the cube's faces.
                if (C(min, axis) == 0) Add(axis, 0, C(max, b), C(min, b), C(min, d), C(max, d), i, -1, FaceKind.Wall);
                if (C(max, axis) == 1) Add(axis, 1, C(min, b), C(max, b), C(min, d), C(max, d), i, -1, FaceKind.Wall);
                // Shared faces: the overlap of this box's + side with a neighbour's − side.
                for (int j = 0; j < boxes.Count; j++)
                {
                    if (C(max, axis) != C(boxes[j].Min, axis)) continue;
                    double b0 = Math.Max(C(min, b), C(boxes[j].Min, b)), b1 = Math.Min(C(max, b), C(boxes[j].Max, b));
                    double d0 = Math.Max(C(min, d), C(boxes[j].Min, d)), d1 = Math.Min(C(max, d), C(boxes[j].Max, d));
                    if (b1 <= b0 || d1 <= d0) continue;
                    var kind = subCells[i].Grain == subCells[j].Grain ? FaceKind.Layer : FaceKind.GrainBoundary;
                    Add(axis, C(max, axis), b0, b1, d0, d1, i, j, kind);
                }
            }

        return new NestedGeometry
        {
            Vertices = vertices,
            Grains = layers,
            SubCells = subCells,
            Faces = faces,
            SubCellFaces = cellFaces.Select(l => (IReadOnlyList<(int, bool)>)l).ToList(),
            Report = new GeometryReport
            {
                WeldTolerance = 0, MaxWeldDistance = 0, MinVertexSeparation = 0, SubCells = subCells.Count,
                Faces = faces.Count, Vertices = vertices.Count, EmptySubCells = 0, OpenSubCells = 0,
                UnpairedGrainFaces = 0, MaxSubCellVolumeError = 0, MaxGrainVolumeError = 0, ThinnestLayer = 0,
                ShortestEdge = 0, SmallestFaceArea = 0, SmallestDihedralDegrees = 0,
            },
        };
    }
}
