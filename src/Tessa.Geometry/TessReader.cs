using System.Globalization;

namespace Tessa.Geometry;

// A 3D tessellation read from a Neper .tess file: vertices, faces (vertex loops, 0-based),
// polyhedra (their faces, 0-based, with the face's orientation: true when its normal points
// out of the polyhedron), and, when the file has them, cell orientations and the multiscale
// cell ids of the **scale section.
public sealed record Tessellation(
    IReadOnlyList<Vec3> Vertices,
    IReadOnlyList<int[]> Faces,
    IReadOnlyList<(int Face, bool Outward)[]> Polyhedra,
    string? OrientationDescriptor,
    IReadOnlyList<double[]>? Orientations,
    IReadOnlyList<int[]>? ScaleIds)
{
    public int CellCount => Polyhedra.Count;

    private int[][]? _faceCells;

    // The distinct vertices of a cell.
    public int[] CellVertices(int cell) => Polyhedra[cell].SelectMany(f => Faces[f.Face]).Distinct().ToArray();

    // The cells on either side of every face (the second is -1 for a face on the domain's
    // boundary).
    public IReadOnlyList<int[]> FaceCells
    {
        get
        {
            if (_faceCells is not null) return _faceCells;
            var cells = new int[Faces.Count][];
            for (int f = 0; f < cells.Length; f++) cells[f] = [-1, -1];
            for (int c = 0; c < Polyhedra.Count; c++)
                foreach (var (f, _) in Polyhedra[c])
                    cells[f][cells[f][0] < 0 ? 0 : 1] = c;
            return _faceCells = cells;
        }
    }

    // The cell across a face from the given cell, or -1.
    public int Neighbour(int face, int cell)
    {
        var pair = FaceCells[face];
        return pair[0] == cell ? pair[1] : pair[0];
    }

    // Average of a cell's vertices (inside it, as the cells are convex).
    public Vec3 VertexCentre(int cell)
    {
        var v = CellVertices(cell);
        return v.Aggregate(Vec3.Zero, (s, i) => s + Vertices[i]) / v.Length;
    }
}

// Reads Neper tessellation files (format 3.x, as Neper and TessWriter write them). Only
// 3D tessellations with polyhedra are supported.
public static class TessReader
{
    public static Tessellation Read(string path)
    {
        var inv = CultureInfo.InvariantCulture;
        var lines = File.ReadAllLines(path);
        int i = 0;
        string[] Tokens(int k) => lines[k].Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        int Find(string section)
        {
            for (int k = 0; k < lines.Length; k++)
                if (lines[k].Trim() == section) return k;
            return -1;
        }
        InvalidDataException Error(string what) => new($"{path}: {what}");

        int vertexAt = Find("**vertex");
        int faceAt = Find("**face");
        int polyAt = Find("**polyhedron");
        if (vertexAt < 0 || faceAt < 0) throw Error("no **vertex or **face section.");
        if (polyAt < 0) throw Error("no **polyhedron section (only 3D tessellations are supported).");

        i = vertexAt + 1;
        int vertexCount = int.Parse(Tokens(i++)[0], inv);
        var vertices = new Vec3[vertexCount];
        for (int v = 0; v < vertexCount; v++)
        {
            var t = Tokens(i++);
            vertices[v] = new Vec3(double.Parse(t[1], inv), double.Parse(t[2], inv), double.Parse(t[3], inv));
        }

        i = faceAt + 1;
        int faceCount = int.Parse(Tokens(i++)[0], inv);
        var faces = new int[faceCount][];
        for (int f = 0; f < faceCount; f++)
        {
            var t = Tokens(i);
            int n = int.Parse(t[1], inv);
            faces[f] = t.Skip(2).Take(n).Select(s => int.Parse(s, inv) - 1).ToArray();
            i += 4; // vertices, edges, plane, state
        }

        i = polyAt + 1;
        int polyCount = int.Parse(Tokens(i++)[0], inv);
        var polyhedra = new (int, bool)[polyCount][];
        for (int p = 0; p < polyCount; p++)
        {
            var t = Tokens(i++);
            int n = int.Parse(t[1], inv);
            polyhedra[p] = t.Skip(2).Take(n).Select(s =>
            {
                int f = int.Parse(s, inv);
                return (Math.Abs(f) - 1, f > 0);
            }).ToArray();
        }

        string? descriptor = null;
        List<double[]>? orientations = null;
        int oriAt = Find("*ori");
        if (oriAt >= 0 && oriAt < vertexAt)
        {
            descriptor = lines[oriAt + 1].Trim();
            orientations = [];
            for (int c = 0; c < polyCount; c++)
                orientations.Add(Tokens(oriAt + 2 + c).Select(s => double.Parse(s, inv)).ToArray());
        }

        List<int[]>? scale = null;
        int cellIdAt = Find("*cellid");
        if (cellIdAt >= 0 && cellIdAt > polyAt)
        {
            scale = [];
            for (int c = 0; c < polyCount; c++)
                scale.Add(Tokens(cellIdAt + 1 + c).Skip(1).Select(s => int.Parse(s, inv)).ToArray());
        }

        return new Tessellation(vertices, faces, polyhedra, descriptor, orientations, scale);
    }
}
