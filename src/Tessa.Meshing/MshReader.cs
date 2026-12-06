using System.Globalization;
using Tessa.Geometry;

namespace Tessa.Meshing;

// Reads the 10-node tetrahedra of a Gmsh mesh (MSH 4.1, ASCII) with their physical volume
// tags. Elements are sorted by physical tag (stable) and nodes renumbered in order of their
// Gmsh tags, keeping only nodes used by tetrahedra.
public static class MshReader
{
    private const int Tet10 = 11;

    // Gmsh's tet10 lists the edge midpoints 0–1, 1–2, 2–0, 3–0, 3–2, 3–1; Abaqus C3D10 wants
    // 1–2, 2–3, 3–1, 1–4, 2–4, 3–4.
    private static readonly int[] GmshToAbaqus = [0, 1, 2, 3, 4, 5, 6, 7, 9, 8];

    // Abaqus order with corners 2 and 3 swapped (and the midpoints with them).
    private static readonly int[] SwapCorners = [0, 2, 1, 3, 6, 5, 4, 7, 9, 8];

    // physicalTagToSubCell maps a physical tag to the element's sub-cell; by default tag − 1.
    public static TetMesh Read(string path, Func<int, int>? physicalTagToSubCell = null)
    {
        physicalTagToSubCell ??= tag => tag - 1;
        var inv = CultureInfo.InvariantCulture;
        using var reader = new StreamReader(path);
        string Next() => reader.ReadLine() ?? throw new InvalidDataException($"{path}: unexpected end of file.");
        long[] Longs(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => long.Parse(s, inv)).ToArray();

        var volumePhysical = new Dictionary<int, int>();
        var coordinates = new Dictionary<long, Vec3>();
        var tets = new List<(int Tag, long[] Nodes)>();
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            switch (line.Trim())
            {
                case "$MeshFormat":
                    var format = Next().Split(' ');
                    if (!format[0].StartsWith("4.", StringComparison.Ordinal) || format[1] != "0")
                        throw new InvalidDataException($"{path}: expected MSH 4.1 ASCII, found version {format[0]} type {format[1]}.");
                    break;
                case "$Entities":
                    var counts = Longs(Next());
                    for (long i = 0; i < counts[0] + counts[1] + counts[2]; i++) Next();
                    for (long i = 0; i < counts[3]; i++)
                    {
                        // tag, bounding box (6 numbers), number of physical tags, tags, …
                        var t = Next().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (int.Parse(t[7], inv) > 0) volumePhysical[int.Parse(t[0], inv)] = int.Parse(t[8], inv);
                    }
                    break;
                case "$Nodes":
                    long blocks = Longs(Next())[0];
                    for (long b = 0; b < blocks; b++)
                    {
                        var h = Longs(Next());
                        bool parametric = h[2] != 0;
                        if (parametric) throw new InvalidDataException($"{path}: parametric nodes are not supported.");
                        var tags = new long[h[3]];
                        for (long i = 0; i < h[3]; i++) tags[i] = Longs(Next())[0];
                        for (long i = 0; i < h[3]; i++)
                        {
                            var c = Next().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                            coordinates[tags[i]] = new Vec3(double.Parse(c[0], inv), double.Parse(c[1], inv), double.Parse(c[2], inv));
                        }
                    }
                    break;
                case "$Elements":
                    long elementBlocks = Longs(Next())[0];
                    for (long b = 0; b < elementBlocks; b++)
                    {
                        var h = Longs(Next());
                        int dim = (int)h[0], entity = (int)h[1], type = (int)h[2];
                        for (long i = 0; i < h[3]; i++)
                        {
                            var e = Longs(Next());
                            if (dim != 3) continue;
                            if (type != Tet10)
                                throw new InvalidDataException($"{path}: volume element type {type}; expected 10-node tetrahedra (11).");
                            if (!volumePhysical.TryGetValue(entity, out int tag))
                                throw new InvalidDataException($"{path}: volume {entity} has no physical tag.");
                            tets.Add((tag, e[1..]));
                        }
                    }
                    break;
            }
        }
        if (tets.Count == 0) throw new InvalidDataException($"{path}: no tetrahedra.");

        var used = tets.SelectMany(t => t.Nodes).Distinct().Order().ToList();
        var index = new Dictionary<long, int>(used.Count);
        for (int i = 0; i < used.Count; i++) index[used[i]] = i;
        var nodes = used.Select(t => coordinates.TryGetValue(t, out var p) ? p
            : throw new InvalidDataException($"{path}: node {t} has no coordinates.")).ToList();

        var ordered = tets.Select((t, i) => (t.Tag, t.Nodes, i)).OrderBy(t => t.Tag).ThenBy(t => t.i).ToList();
        var elements = new List<int[]>(ordered.Count);
        int reordered = 0;
        foreach (var (_, gmshNodes, _) in ordered)
        {
            var e = GmshToAbaqus.Select(k => index[gmshNodes[k]]).ToArray();
            if (TetQuality.SignedVolume(nodes[e[0]], nodes[e[1]], nodes[e[2]], nodes[e[3]]) < 0)
            {
                e = SwapCorners.Select(k => e[k]).ToArray();
                reordered++;
            }
            elements.Add(e);
        }
        return new TetMesh
        {
            Nodes = nodes,
            Elements = elements,
            SubCells = ordered.Select(t => physicalTagToSubCell(t.Tag)).ToList(),
            ReorderedElements = reordered,
        };
    }

    private const int Tet4 = 4;

    // Reads the 4-node tetrahedra of a Gmsh mesh (MSH 4.1, ASCII) of a model written by
    // GmshGeoWriter, with every node classified on the geometry from the Gmsh entity it
    // belongs to: points are geometry vertices, curves edges (tag = edge + 1), surfaces
    // faces (tag = face + 1), volumes sub-cells. Nodes keep Gmsh's order (by tag) and only
    // those used by tetrahedra are kept; tetrahedra are sorted by physical tag.
    public static LinearMesh ReadLinear(string path)
    {
        var inv = CultureInfo.InvariantCulture;
        using var reader = new StreamReader(path);
        string Next() => reader.ReadLine() ?? throw new InvalidDataException($"{path}: unexpected end of file.");
        long[] Longs(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(s => long.Parse(s, inv)).ToArray();

        var volumePhysical = new Dictionary<int, int>();
        var nodes = new Dictionary<long, (Vec3 P, NodeKind Kind, int Entity)>();
        var tets = new List<(int Tag, long[] Nodes)>();
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            switch (line.Trim())
            {
                case "$MeshFormat":
                    var format = Next().Split(' ');
                    if (!format[0].StartsWith("4.", StringComparison.Ordinal) || format[1] != "0")
                        throw new InvalidDataException($"{path}: expected MSH 4.1 ASCII, found version {format[0]} type {format[1]}.");
                    break;
                case "$Entities":
                    var counts = Longs(Next());
                    for (long i = 0; i < counts[0] + counts[1] + counts[2]; i++) Next();
                    for (long i = 0; i < counts[3]; i++)
                    {
                        var t = Next().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        if (int.Parse(t[7], inv) > 0) volumePhysical[int.Parse(t[0], inv)] = int.Parse(t[8], inv);
                    }
                    break;
                case "$Nodes":
                    long blocks = Longs(Next())[0];
                    for (long b = 0; b < blocks; b++)
                    {
                        var h = Longs(Next());
                        int dim = (int)h[0], entity = (int)h[1];
                        bool parametric = h[2] != 0;
                        var kind = dim switch { 0 => NodeKind.Fixed, 1 => NodeKind.OnEdge, 2 => NodeKind.OnFace, _ => NodeKind.Interior };
                        var tags = new long[h[3]];
                        for (long i = 0; i < h[3]; i++) tags[i] = Longs(Next())[0];
                        for (long i = 0; i < h[3]; i++)
                        {
                            var c = Next().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                            var p = new Vec3(double.Parse(c[0], inv), double.Parse(c[1], inv), double.Parse(c[2], inv));
                            nodes[tags[i]] = (p, kind, kind is NodeKind.OnEdge or NodeKind.OnFace ? entity - 1 : entity - 1);
                        }
                        _ = parametric;
                    }
                    break;
                case "$Elements":
                    long elementBlocks = Longs(Next())[0];
                    for (long b = 0; b < elementBlocks; b++)
                    {
                        var h = Longs(Next());
                        int dim = (int)h[0], entity = (int)h[1], type = (int)h[2];
                        for (long i = 0; i < h[3]; i++)
                        {
                            var e = Longs(Next());
                            if (dim != 3) continue;
                            if (type != Tet4)
                                throw new InvalidDataException($"{path}: volume element type {type}; expected 4-node tetrahedra (4).");
                            if (!volumePhysical.TryGetValue(entity, out int tag))
                                throw new InvalidDataException($"{path}: volume {entity} has no physical tag.");
                            tets.Add((tag, e[1..]));
                        }
                    }
                    break;
            }
        }
        if (tets.Count == 0) throw new InvalidDataException($"{path}: no tetrahedra.");

        var used = tets.SelectMany(t => t.Nodes).Distinct().Order().ToList();
        var index = new Dictionary<long, int>(used.Count);
        for (int i = 0; i < used.Count; i++) index[used[i]] = i;
        var info = used.Select(t => nodes.TryGetValue(t, out var n) ? n
            : throw new InvalidDataException($"{path}: node {t} has no coordinates.")).ToArray();
        var positions = info.Select(n => n.P).ToArray();

        var ordered = tets.Select((t, i) => (t.Tag, t.Nodes, i)).OrderBy(t => t.Tag).ThenBy(t => t.i).ToList();
        var elements = new int[ordered.Count][];
        for (int k = 0; k < ordered.Count; k++)
        {
            var e = ordered[k].Nodes.Select(n => index[n]).ToArray();
            if (TetQuality.SignedVolume(positions[e[0]], positions[e[1]], positions[e[2]], positions[e[3]]) < 0)
                (e[1], e[2]) = (e[2], e[1]);
            elements[k] = e;
        }
        return new LinearMesh
        {
            Nodes = positions,
            Kinds = info.Select(n => n.Kind).ToArray(),
            Entities = info.Select(n => n.Entity).ToArray(),
            Tets = elements,
            SubCells = ordered.Select(t => t.Tag - 1).ToArray(),
        };
    }
}
