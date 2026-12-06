using System.Globalization;
using System.Text;

namespace Tessa.Geometry;

// Writes a nested tessellation as a VTK unstructured grid (.vtu, ASCII) of polyhedra, one per
// sub-cell, for ParaView. Cell data: subcell (0-based id), grain (0-based, in layout order),
// layer, lamella (1 for twin lamellae).
public static class VtuWriter
{
    private const int VtkPolyhedron = 42;

    public static void Write(NestedGeometry geometry, string path)
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        var subCells = geometry.SubCells;

        sb.Append("<?xml version=\"1.0\"?>\n");
        sb.Append("<VTKFile type=\"UnstructuredGrid\" version=\"1.0\" byte_order=\"LittleEndian\" header_type=\"UInt64\">\n");
        sb.Append(" <UnstructuredGrid>\n");
        sb.Append(inv, $"  <Piece NumberOfPoints=\"{geometry.Vertices.Count}\" NumberOfCells=\"{subCells.Count}\">\n");

        sb.Append("   <Points>\n    <DataArray type=\"Float64\" NumberOfComponents=\"3\" format=\"ascii\">\n");
        foreach (var p in geometry.Vertices)
            sb.Append(inv, $"     {p.X:R} {p.Y:R} {p.Z:R}\n");
        sb.Append("    </DataArray>\n   </Points>\n");

        var connectivity = new StringBuilder();
        var offsets = new StringBuilder();
        var faces = new StringBuilder();
        var faceOffsets = new StringBuilder();
        long connectivityCount = 0, faceCount = 0;
        for (int c = 0; c < subCells.Count; c++)
        {
            var cellFaces = geometry.SubCellFaces[c];
            var points = cellFaces.SelectMany(f => geometry.Faces[f.Face].Vertices).Distinct().ToList();
            connectivity.Append("     ").AppendJoin(' ', points).Append('\n');
            connectivityCount += points.Count;
            offsets.Append(inv, $" {connectivityCount}");

            faces.Append(inv, $"     {cellFaces.Count}");
            faceCount++;
            foreach (var (f, front) in cellFaces)
            {
                var v = geometry.Faces[f].Vertices;
                var ordered = front ? v : v.Reverse().ToArray();
                faces.Append(inv, $" {ordered.Length} ").AppendJoin(' ', ordered);
                faceCount += 1 + ordered.Length;
            }
            faces.Append('\n');
            faceOffsets.Append(inv, $" {faceCount}");
        }

        sb.Append("   <Cells>\n");
        Array(sb, "Int64", "connectivity", connectivity.ToString());
        Array(sb, "Int64", "offsets", offsets.ToString());
        Array(sb, "UInt8", "types", string.Join(' ', Enumerable.Repeat(VtkPolyhedron, subCells.Count)));
        Array(sb, "Int64", "faces", faces.ToString());
        Array(sb, "Int64", "faceoffsets", faceOffsets.ToString());
        sb.Append("   </Cells>\n");

        sb.Append("   <CellData Scalars=\"grain\">\n");
        Array(sb, "Int32", "subcell", string.Join(' ', subCells.Select(s => s.Id)));
        Array(sb, "Int32", "grain", string.Join(' ', subCells.Select(s => s.Grain)));
        Array(sb, "Int32", "layer", string.Join(' ', subCells.Select(s => s.Layer)));
        Array(sb, "UInt8", "lamella", string.Join(' ', subCells.Select(s => s.IsLamella ? 1 : 0)));
        sb.Append("   </CellData>\n");

        sb.Append("  </Piece>\n </UnstructuredGrid>\n</VTKFile>\n");
        File.WriteAllText(path, sb.ToString());
    }

    private static void Array(StringBuilder sb, string type, string name, string values)
    {
        sb.Append(CultureInfo.InvariantCulture, $"    <DataArray type=\"{type}\" Name=\"{name}\" format=\"ascii\">\n");
        sb.Append("     ").Append(values.Trim()).Append('\n');
        sb.Append("    </DataArray>\n");
    }
}
