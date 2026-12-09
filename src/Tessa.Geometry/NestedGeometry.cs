namespace Tessa.Geometry;

// One grain to split into layers: its cell in CellPolyhedra, its unit twinning normal n and
// generator g (positions along the normal are t = (p − g) · n, as for the Feret interval),
// and its layers in increasing t. Layer k spans [Lower[k], Upper[k]]; consecutive layers
// touch (Upper[k] == Lower[k + 1]). The first and last layers extend to the grain's ends.
public sealed record GrainLayers(
    int Cell, Vec3 Normal, Vec3 Generator,
    IReadOnlyList<double> Lower, IReadOnlyList<double> Upper, IReadOnlyList<bool> IsLamella)
{
    public int Count => IsLamella.Count;

    // Layers split further into pieces (null, or null for a layer, when they aren't): see
    // LayerSplit. Every piece is the layer ∩ a slab of the stack, so it stays convex.
    public IReadOnlyList<LayerSplit?>? Splits { get; init; }

    public LayerSplit? SplitOf(int layer) => Splits?[layer];
}

// A layer split by parallel planes with unit normal Normal, at positions Planes (increasing,
// t = (p − g) · Normal from the grain's generator g) into Planes.Count + 1 pieces, in order of t.
// Families gives each piece's phase: 0 matrix, 1 a lamella of the grain's twin variant (e.g.
// the part of a terminating lamella before its end), 2 a lamella of its second variant.
// Thicknesses (optional) gives each piece's lamella thickness for the sub-cell.
public sealed record LayerSplit(Vec3 Normal, IReadOnlyList<double> Planes, IReadOnlyList<int> Families)
{
    public IReadOnlyList<double>? Thicknesses { get; init; }
}

// A layer of a grain: one polyhedron of the nested tessellation. Ids follow the grains in the
// order given, then the layers in increasing t (the order Neper numbers 2scale.tess cells
// and so the poly<N> element sets).
//
// A layer can be split further into pieces (Piece, in the order of its layer split): a twin
// lamella that ends inside the grain, or the lamellae of a second twin family in a matrix
// layer. Family is 0 in the matrix, 1 in a lamella of the grain's (first) twin variant and 2
// in one of its second variant; Normal is the normal of the lamella's plane (the grain's
// twinning normal for layers and family 1) and Thickness its thickness along that normal.
public sealed record SubCell(int Id, int Grain, int Layer, bool IsLamella, double Lower, double Upper)
{
    public int Piece { get; init; }
    public int Family { get; init; } = IsLamella ? 1 : 0;
    public Vec3? Normal { get; init; }
    public double Thickness { get; init; } = Upper - Lower;
}

public enum FaceKind
{
    // Between two layers of one grain: a cross-section of the grain.
    Layer,

    // On the boundary between two grains, split along both grains' layers.
    GrainBoundary,

    // On a wall of the unit cube.
    Wall,
}

// A convex polygon of the nested tessellation. Its vertices are ordered so that the normal
// (right-hand rule) points out of Front into Back. Back is -1 on a cube wall; Wall is then
// the wall (CellPolyhedra.WallX0 .. WallZ1), otherwise 0.
public sealed record GeometryFace(int[] Vertices, int Front, int Back, FaceKind Kind, int Wall);

// The nested tessellation of the unit cube: every grain inside it split into its layers,
// as convex polyhedra that share their faces (a conforming partition: every face is a face
// of both cells on its sides, with the same vertices).
public sealed class NestedGeometry
{
    public required IReadOnlyList<Vec3> Vertices { get; init; }
    public required IReadOnlyList<GrainLayers> Grains { get; init; }
    public required IReadOnlyList<SubCell> SubCells { get; init; }
    public required IReadOnlyList<GeometryFace> Faces { get; init; }

    // Faces of each sub-cell: index into Faces, and whether the sub-cell is the face's Front.
    public required IReadOnlyList<IReadOnlyList<(int Face, bool Front)>> SubCellFaces { get; init; }

    public required GeometryReport Report { get; init; }

    // The vertex positions of a face, in order.
    public Vec3[] Polygon(int face) => Faces[face].Vertices.Select(v => Vertices[v]).ToArray();

    // Volume of a sub-cell from its faces (divergence theorem).
    public double Volume(int subCell)
    {
        double sum = 0;
        foreach (var (f, front) in SubCellFaces[subCell])
        {
            var poly = Faces[f].Vertices;
            var p0 = Vertices[poly[0]];
            double s = 0;
            for (int i = 1; i + 1 < poly.Length; i++)
                s += Vec3.Dot(p0, Vec3.Cross(Vertices[poly[i]], Vertices[poly[i + 1]]));
            sum += front ? s : -s;
        }
        return sum / 6;
    }
}

// Checks of a nested tessellation. Distances are in units of the cube's edge.
public sealed record GeometryReport
{
    // Vertices of neighbouring voro++ cells that are the same point are merged when closer
    // than WeldTolerance; MaxWeldDistance is the largest distance merged.
    public required double WeldTolerance { get; init; }
    public required double MaxWeldDistance { get; init; }

    // Smallest distance between two distinct vertices of the result.
    public required double MinVertexSeparation { get; init; }

    public required int SubCells { get; init; }
    public required int Faces { get; init; }
    public required int Vertices { get; init; }

    // Layers that the grain's geometry doesn't reach (no polyhedron).
    public required int EmptySubCells { get; init; }

    // Sub-cells whose boundary isn't closed (an edge not shared by exactly two of its faces
    // in opposite directions), and grain faces voro++ listed on one side only.
    public required int OpenSubCells { get; init; }
    public required int UnpairedGrainFaces { get; init; }

    // Largest |volume from the faces − exact voro++ volume| over the sub-cells (when exact
    // volumes were given), and the same for whole grains (sum of their layers vs the grain).
    public required double MaxSubCellVolumeError { get; init; }
    public required double MaxGrainVolumeError { get; init; }

    // Smallest features, the hard part for a mesher.
    public required double ThinnestLayer { get; init; }
    public required double ShortestEdge { get; init; }
    public required double SmallestFaceArea { get; init; }
    public required double SmallestDihedralDegrees { get; init; }

    public bool IsWatertight => OpenSubCells == 0 && UnpairedGrainFaces == 0;
}
