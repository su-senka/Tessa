using System.Globalization;
using System.Text;
using Tessa.Geometry;

namespace Tessa.Meshing;

// Writes a mesh of the unit cube as an Abaqus input file laid out like the one Neper writes
// (`neper -M … -format inp`), which the Mentat import scripts read: one part "tess", nodes,
// C3D10 elements, an element set poly<N> per sub-cell (N = sub-cell id + 1), node sets of the
// cube's faces, edges and corners (Neper's names and order), and an element-face surface per
// cube face.
public static class AbaqusInpWriter
{
    private const double OnWall = 1e-9;
    private const int PerLine = 16;

    private static readonly string[] FaceNames = ["x0", "x1", "y0", "y1", "z0", "z1"];
    private static readonly string[] EdgeNames =
        ["x0y1", "x0z1", "x0y0", "x0z0", "x1y0", "x1z1", "x1y1", "x1z0", "y0z1", "y0z0", "y1z0", "y1z1"];
    private static readonly string[] CornerNames =
        ["x0y0z0", "x1y0z0", "x1y1z0", "x0y1z0", "x0y0z1", "x0y1z1", "x1y1z1", "x1y0z1"];

    // Abaqus C3D10 faces S1..S4 by corner (0-based).
    private static readonly int[][] ElementFaces = [[0, 1, 2], [0, 3, 1], [1, 3, 2], [2, 3, 0]];

    public static void Write(TetMesh mesh, string path)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        void Line(string s) => sb.Append(s).Append('\n');
        void List(IEnumerable<int> values)
        {
            var all = values.ToList();
            for (int i = 0; i < all.Count; i += PerLine)
                Line(string.Join(", ", all.Skip(i).Take(PerLine).Select(v => v.ToString(inv))));
            Line("");
        }
        string R(double v) => v.ToString("R", inv);

        Line("*Part, name=tess");
        Line("");
        Line("*Node");
        for (int n = 0; n < mesh.Nodes.Count; n++)
        {
            var p = mesh.Nodes[n];
            Line($"{(n + 1).ToString(inv)}, {R(p.X)}, {R(p.Y)}, {R(p.Z)}");
        }
        Line("");
        Line("*Element, type=C3D10");
        for (int e = 0; e < mesh.Elements.Count; e++)
            Line($"{(e + 1).ToString(inv)}, {string.Join(", ", mesh.Elements[e].Select(n => (n + 1).ToString(inv)))}");
        Line("");

        int subCells = mesh.SubCells.Count == 0 ? 0 : mesh.SubCells.Max() + 1;
        var bySubCell = new List<int>[subCells];
        for (int s = 0; s < subCells; s++) bySubCell[s] = [];
        for (int e = 0; e < mesh.Elements.Count; e++) bySubCell[mesh.SubCells[e]].Add(e + 1);
        for (int s = 0; s < subCells; s++)
        {
            Line(string.Create(inv, $"*Elset, elset=poly{s + 1}"));
            List(bySubCell[s]);
        }

        // Which cube faces (bit k = FaceNames[k]) each node lies on.
        var walls = mesh.Nodes.Select(WallMask).ToArray();
        void NodeSet(string name, int mask)
        {
            Line($"*Nset, nset={name}");
            List(Enumerable.Range(0, walls.Length).Where(n => (walls[n] & mask) == mask).Select(n => n + 1));
        }
        foreach (var name in FaceNames.Concat(EdgeNames).Concat(CornerNames))
            NodeSet(name, MaskOf(name));

        for (int w = 0; w < FaceNames.Length; w++)
        {
            int bit = 1 << w;
            var faces = new List<(int Element, int Face)>();
            for (int e = 0; e < mesh.Elements.Count; e++)
                for (int f = 0; f < 4; f++)
                    if (ElementFaces[f].All(k => (walls[mesh.Elements[e][k]] & bit) != 0))
                        faces.Add((e + 1, f + 1));
            foreach (var (e, f) in faces)
            {
                Line(string.Create(inv, $"*Elset, elset=elt{e}-S{f}, internal, instance=tess"));
                Line(string.Create(inv, $"{e},"));
            }
            Line($"*Surface, type=ELEMENT, name={FaceNames[w]}");
            foreach (var (e, f) in faces)
                Line(string.Create(inv, $"elt{e}-S{f}, S{f}"));
            Line("");
        }
        Line("*End Part");
        File.WriteAllText(path, sb.ToString());
    }

    private static int WallMask(Vec3 p)
    {
        int mask = 0;
        if (Math.Abs(p.X) <= OnWall) mask |= 1;
        if (Math.Abs(p.X - 1) <= OnWall) mask |= 2;
        if (Math.Abs(p.Y) <= OnWall) mask |= 4;
        if (Math.Abs(p.Y - 1) <= OnWall) mask |= 8;
        if (Math.Abs(p.Z) <= OnWall) mask |= 16;
        if (Math.Abs(p.Z - 1) <= OnWall) mask |= 32;
        return mask;
    }

    // "x0y1" → bits of x0 and y1.
    private static int MaskOf(string name)
    {
        int mask = 0;
        for (int i = 0; i < name.Length; i += 2)
            mask |= 1 << Array.IndexOf(FaceNames, name.Substring(i, 2));
        return mask;
    }
}
