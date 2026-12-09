using System.Globalization;

namespace Tessa.Geometry;

// A tessellation read from a Neper .tess file: vertices, faces (vertex loops, 0-based),
// polyhedra (their faces, 0-based, with the face's orientation: true when its normal points
// out of the polyhedron), and, when the file has them, cell orientations and the multiscale
// cell ids of the **scale section.
//
// A 2D tessellation (Dimension 2) has no polyhedra: its cells are its faces, in order.
public sealed record Tessellation(
    IReadOnlyList<Vec3> Vertices,
    IReadOnlyList<int[]> Faces,
    IReadOnlyList<(int Face, bool Outward)[]> Polyhedra,
    string? OrientationDescriptor,
    IReadOnlyList<double[]>? Orientations,
    IReadOnlyList<int[]>? ScaleIds)
{
    public int Dimension { get; init; } = 3;

    // The file's format version (**format, e.g. "3.5"; Neper 7 writes "3.6"), null when the
    // file has none.
    public string? FormatVersion { get; init; }

    // The cells' ids (*id; 1..n when the file has none), crystal symmetry (*crysym, e.g.
    // "cubic", "hexagonal", "triclinic") and seeds (*seed: position and Laguerre weight,
    // converted from the file's format; see TessSeed).
    public IReadOnlyList<int>? CellIds { get; init; }
    public string? CrystalSymmetry { get; init; }
    public IReadOnlyList<TessSeed>? Seeds { get; init; }

    public int CellCount => Dimension == 2 ? Faces.Count : Polyhedra.Count;

    public int CellId(int cell) => CellIds is { } ids ? ids[cell] : cell + 1;

    // Bounding box of the vertices (the domain's, for any domain shape).
    public (Vec3 Min, Vec3 Max) Bounds
    {
        get
        {
            var min = new Vec3(double.MaxValue, double.MaxValue, double.MaxValue);
            var max = new Vec3(double.MinValue, double.MinValue, double.MinValue);
            foreach (var v in Vertices)
            {
                min = new Vec3(Math.Min(min.X, v.X), Math.Min(min.Y, v.Y), Math.Min(min.Z, v.Z));
                max = new Vec3(Math.Max(max.X, v.X), Math.Max(max.Y, v.Y), Math.Max(max.Z, v.Z));
            }
            return Vertices.Count == 0 ? (Vec3.Zero, Vec3.Zero) : (min, max);
        }
    }

    private int[][]? _faceCells;

    // The distinct vertices of a cell.
    public int[] CellVertices(int cell) => Dimension == 2
        ? Faces[cell]
        : Polyhedra[cell].SelectMany(f => Faces[f.Face]).Distinct().ToArray();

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

// A cell's seed: its position and its Laguerre weight w, the power distance from it being
// d² − w (0 for a Voronoi tessellation). Files of format 3.6 and later (Neper 7) store w;
// older ones store its square root, the radius r with w = r², and the reader converts it.
public readonly record struct TessSeed(Vec3 Position, double LaguerreWeight)
{
    // √w, the weight as files before format 3.6 store it; NaN for a negative weight
    // (which only format 3.6 can express).
    public double Radius => LaguerreWeight >= 0 ? Math.Sqrt(LaguerreWeight) : double.NaN;
}

// Reads Neper tessellation files (format 3.x, as Neper and TessWriter write them): 3D
// tessellations (with polyhedra) and 2D ones (cells = faces), any domain shape, periodic or
// multiscale. Sections it doesn't need (edges, domain, periodicity, …) are skipped.
// Seed weights are read by the file's format version (TessSeed).
public static class TessReader
{
    // Whether files of this format version store seed weights as the Laguerre weight w
    // (3.6, Neper 7, and later) rather than its square root (3.5 and earlier, or no
    // version).
    public static bool StoresLaguerreWeights(string? formatVersion)
    {
        if (formatVersion is null) return false;
        var parts = formatVersion.Trim().Split('.');
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int major)) return false;
        int minor = parts.Length > 1 && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int m) ? m : 0;
        return major > 3 || (major == 3 && minor >= 6);
    }

    public static Tessellation Read(string path)
    {
        var inv = CultureInfo.InvariantCulture;
        var lines = File.ReadAllLines(path);
        InvalidDataException Error(string what) => new($"{path}: {what}");
        string[] Split(string line) => line.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);

        // Top-level sections ("**name") and the subsections ("*name") inside each.
        var sections = new Dictionary<string, int>();
        for (int k = 0; k < lines.Length; k++)
        {
            var t = lines[k].Trim();
            if (t.StartsWith("**", StringComparison.Ordinal) && !t.StartsWith("***", StringComparison.Ordinal))
                sections.TryAdd(t[2..], k);
        }
        int End(int start)
        {
            for (int k = start + 1; k < lines.Length; k++)
                if (lines[k].TrimStart().StartsWith("**", StringComparison.Ordinal)) return k;
            return lines.Length;
        }
        int Sub(string section, string name)
        {
            if (!sections.TryGetValue(section, out int start)) return -1;
            for (int k = start + 1, end = End(start); k < end; k++)
                if (lines[k].Trim() == "*" + name) return k;
            return -1;
        }
        // Whitespace-separated tokens from line `from` on, across lines.
        IEnumerable<string> Tokens(int from)
        {
            for (int k = from; k < lines.Length; k++)
                foreach (var t in Split(lines[k])) yield return t;
        }
        int Int(string s) => int.TryParse(s, NumberStyles.Integer, inv, out var v) ? v : throw Error($"'{s}' is not an integer.");
        double Num(string s) => double.TryParse(s, NumberStyles.Float, inv, out var v) ? v : throw Error($"'{s}' is not a number.");

        string? format = null;
        if (sections.TryGetValue("format", out int formatAt) && formatAt + 1 < lines.Length)
            format = Split(lines[formatAt + 1]).FirstOrDefault();
        bool laguerreWeights = StoresLaguerreWeights(format);

        int dimension = 3;
        if (sections.TryGetValue("general", out int generalAt))
            dimension = Int(Split(lines[generalAt + 1])[0]);
        if (dimension is not (2 or 3)) throw Error($"{dimension}D tessellations are not supported (2D and 3D are).");
        if (!sections.TryGetValue("vertex", out int vertexAt) || !sections.TryGetValue("face", out int faceAt))
            throw Error("no **vertex or **face section.");

        int i = vertexAt + 1;
        int vertexCount = Int(Split(lines[i++])[0]);
        var vertices = new Vec3[vertexCount];
        for (int v = 0; v < vertexCount; v++)
        {
            var t = Split(lines[i++]);
            vertices[v] = new Vec3(Num(t[1]), Num(t[2]), Num(t[3]));
        }

        i = faceAt + 1;
        int faceCount = Int(Split(lines[i++])[0]);
        var faces = new int[faceCount][];
        for (int f = 0; f < faceCount; f++)
        {
            var t = Split(lines[i]);
            int n = Int(t[1]);
            faces[f] = t.Skip(2).Take(n).Select(s => Int(s) - 1).ToArray();
            i += 4; // vertices, edges, plane, state
        }

        var polyhedra = new List<(int, bool)[]>();
        if (dimension == 3)
        {
            if (!sections.TryGetValue("polyhedron", out int polyAt)) throw Error("no **polyhedron section in a 3D tessellation.");
            i = polyAt + 1;
            int polyCount = Int(Split(lines[i++])[0]);
            for (int p = 0; p < polyCount; p++)
            {
                var t = Split(lines[i++]);
                int n = Int(t[1]);
                polyhedra.Add(t.Skip(2).Take(n).Select(s =>
                {
                    int f = Int(s);
                    return (Math.Abs(f) - 1, f > 0);
                }).ToArray());
            }
        }
        int cells = dimension == 3 ? polyhedra.Count : faceCount;

        List<int>? ids = null;
        int idAt = Sub("cell", "id");
        if (idAt >= 0) ids = Tokens(idAt + 1).Take(cells).Select(Int).ToList();

        string? crysym = null;
        int crysymAt = Sub("cell", "crysym");
        if (crysymAt >= 0) crysym = lines[crysymAt + 1].Trim();

        List<TessSeed>? seeds = null;
        int seedAt = Sub("cell", "seed");
        if (seedAt >= 0)
        {
            seeds = [];
            for (int c = 0; c < cells; c++)
            {
                var t = Split(lines[seedAt + 1 + c]);
                double weight = t.Length > 4 ? Num(t[4]) : 0;
                seeds.Add(new TessSeed(new Vec3(Num(t[1]), Num(t[2]), Num(t[3])), laguerreWeights ? weight : weight * weight));
            }
        }

        string? descriptor = null;
        List<double[]>? orientations = null;
        int oriAt = Sub("cell", "ori");
        if (oriAt >= 0)
        {
            descriptor = lines[oriAt + 1].Trim();
            orientations = [];
            for (int c = 0; c < cells; c++)
                orientations.Add(Split(lines[oriAt + 2 + c]).Select(Num).ToArray());
        }

        List<int[]>? scale = null;
        int cellIdAt = Sub("scale", "cellid");
        if (cellIdAt >= 0)
        {
            scale = [];
            for (int c = 0; c < cells; c++)
                scale.Add(Split(lines[cellIdAt + 1 + c]).Skip(1).Select(Int).ToArray());
        }

        return new Tessellation(vertices, faces, polyhedra, descriptor, orientations, scale)
        {
            Dimension = dimension,
            FormatVersion = format,
            CellIds = ids,
            CrystalSymmetry = crysym,
            Seeds = seeds,
        };
    }
}
