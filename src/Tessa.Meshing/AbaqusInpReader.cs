using System.Globalization;
using Tessa.Geometry;

namespace Tessa.Meshing;

// A tetrahedral mesh read from an Abaqus input file, with the file's element numbers.
public sealed record InpMesh(TetMesh Mesh, int[] ElementIds);

// Reads the tetrahedra of an Abaqus .inp file as Tessa and Neper write them (2scale.inp):
// *Node, *Element of type C3D4 or C3D10 (data lines may continue on the next line after a
// trailing comma), and the element sets poly<N>, which give each element's sub-cell N − 1
// (-1 for an element in none). Other keywords are skipped.
public static class AbaqusInpReader
{
    public static InpMesh Read(string path)
    {
        var inv = CultureInfo.InvariantCulture;
        var nodeIndex = new Dictionary<int, int>();
        var nodes = new List<Vec3>();
        var elementIndex = new Dictionary<int, int>();
        var elements = new List<int[]>();
        var ids = new List<int>();
        var rawElements = new List<int[]>();
        var subCellOf = new Dictionary<int, int>();

        string section = "";
        int set = -1;
        string pending = "";
        foreach (var raw in File.ReadLines(path))
        {
            var line = raw.Trim();
            if (line.StartsWith("**", StringComparison.Ordinal)) continue;
            if (line.StartsWith('*'))
            {
                pending = "";
                var keyword = line.Split(',')[0].Trim().ToLowerInvariant();
                var options = line.Split(',').Skip(1)
                    .Select(o => o.Split('=', 2))
                    .ToDictionary(o => o[0].Trim().ToLowerInvariant(), o => o.Length > 1 ? o[1].Trim() : "");
                section = keyword switch
                {
                    "*node" => "node",
                    "*element" when options.TryGetValue("type", out var t) && t.ToUpperInvariant() is "C3D4" or "C3D10" => "element",
                    "*elset" when options.TryGetValue("elset", out var name) && !options.ContainsKey("generate") &&
                                  name.StartsWith("poly", StringComparison.OrdinalIgnoreCase) &&
                                  int.TryParse(name.AsSpan(4), NumberStyles.Integer, inv, out set) => "elset",
                    _ => "",
                };
                continue;
            }
            if (line.Length == 0 || section.Length == 0) continue;

            switch (section)
            {
                case "node":
                {
                    var t = line.Split(',');
                    nodeIndex[int.Parse(t[0], inv)] = nodes.Count;
                    nodes.Add(new Vec3(double.Parse(t[1], inv), double.Parse(t[2], inv), double.Parse(t[3], inv)));
                    break;
                }
                case "element":
                {
                    pending += line;
                    if (line.EndsWith(',')) continue; // continues on the next line
                    var t = pending.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Select(s => int.Parse(s, inv)).ToArray();
                    pending = "";
                    elementIndex[t[0]] = rawElements.Count;
                    ids.Add(t[0]);
                    rawElements.Add(t[1..]);
                    break;
                }
                case "elset":
                    foreach (var s in line.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                        subCellOf[int.Parse(s, inv)] = set - 1;
                    break;
            }
        }

        foreach (var e in rawElements)
            elements.Add(e.Select(n => nodeIndex.TryGetValue(n, out int i) ? i
                : throw new InvalidDataException($"{path}: an element uses node {n}, which is not defined.")).ToArray());
        var subCells = ids.Select(id => subCellOf.GetValueOrDefault(id, -1)).ToArray();
        return new InpMesh(new TetMesh { Nodes = nodes, Elements = elements, SubCells = subCells }, ids.ToArray());
    }
}
