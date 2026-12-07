using Tessa.Geometry;
using Tessa.Meshing;

namespace Tessa.UnitTests;

public sealed class MeshingTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-meshing-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static readonly Vec3 O = new(0, 0, 0), X = new(1, 0, 0), Y = new(0, 1, 0), Z = new(0, 0, 1);

    [Fact]
    public void RegularTetrahedronHasTheIdealShape()
    {
        Vec3 a = new(1, 1, 1), b = new(1, -1, -1), c = new(-1, 1, -1), d = new(-1, -1, 1);
        Assert.Equal(Math.Acos(1.0 / 3) * 180 / Math.PI, TetQuality.MinDihedralDegrees(a, b, c, d), 10);
        Assert.Equal(1, TetQuality.RadiusRatio(a, b, c, d), 12);
    }

    [Fact]
    public void CornerTetrahedronAngles()
    {
        // Dihedrals 90° at the three axis edges and acos(1/√3) = 54.74° at the others.
        Assert.Equal(Math.Acos(1 / Math.Sqrt(3)) * 180 / Math.PI, TetQuality.MinDihedralDegrees(O, X, Y, Z), 10);
        Assert.Equal(1.0 / 6, TetQuality.SignedVolume(O, X, Y, Z), 15);
        Assert.Equal(-1.0 / 6, TetQuality.SignedVolume(O, Y, X, Z), 15);
    }

    [Fact]
    public void FlatTetrahedronIsDegenerate()
    {
        var flat = new Vec3(0.5, 0.5, 1e-9);
        Assert.True(TetQuality.MinDihedralDegrees(O, X, Y, flat) < 1e-3);
        Assert.True(TetQuality.RadiusRatio(O, X, Y, flat) < 1e-6);
    }

    // Two tetrahedra in Gmsh's tet10 order (edges 0–1, 1–2, 2–0, 3–0, 3–2, 3–1), the second
    // with negative orientation; the reader converts to C3D10 order and fixes the second.
    [Fact]
    public void MshReaderConvertsToAbaqusOrder()
    {
        Vec3[] corners = [O, X, Y, Z, new(1, 1, 1)];
        var nodes = new List<Vec3>(corners);
        int Mid(int a, int b) { nodes.Add((corners[a] + corners[b]) / 2); return nodes.Count - 1; }
        int[] Tet(int a, int b, int c, int d) =>
            [a, b, c, d, Mid(a, b), Mid(b, c), Mid(c, a), Mid(d, a), Mid(d, c), Mid(d, b)];
        var first = Tet(0, 1, 2, 3);
        var second = Tet(1, 3, 2, 4); // (3−1)×(2−1)·(4−1) < 0
        var path = Path.Combine(_dir, "two.msh");
        var lines = new List<string>
        {
            "$MeshFormat", "4.1 0 8", "$EndMeshFormat",
            "$Entities", "0 0 0 2",
            "1 0 0 0 1 1 1 1 7 0", "2 0 0 0 1 1 1 1 3 0",
            "$EndEntities",
            "$Nodes", $"1 {nodes.Count} 1 {nodes.Count}", $"3 1 0 {nodes.Count}",
        };
        lines.AddRange(Enumerable.Range(1, nodes.Count).Select(i => (i + 100).ToString(System.Globalization.CultureInfo.InvariantCulture)));
        lines.AddRange(nodes.Select(p => FormattableString.Invariant($"{p.X} {p.Y} {p.Z}")));
        lines.AddRange(
        [
            "$EndNodes", "$Elements", "2 2 1 2",
            "3 1 11 1", "1 " + string.Join(' ', first.Select(n => n + 101)),
            "3 2 11 1", "2 " + string.Join(' ', second.Select(n => n + 101)),
            "$EndElements",
        ]);
        File.WriteAllLines(path, lines);

        var mesh = MshReader.Read(path);

        Assert.Equal([2, 6], mesh.SubCells); // physical tags 3 and 7, sorted
        Assert.Equal(1, mesh.ReorderedElements);
        int[][] edges = [[0, 1], [1, 2], [2, 0], [0, 3], [1, 3], [2, 3]];
        for (int e = 0; e < 2; e++)
        {
            var (a, b, c, d) = mesh.Corners(e);
            Assert.True(TetQuality.SignedVolume(a, b, c, d) > 0);
            var el = mesh.Elements[e];
            for (int k = 0; k < 6; k++)
                Assert.Equal((mesh.Nodes[el[edges[k][0]]] + mesh.Nodes[el[edges[k][1]]]) / 2, mesh.Nodes[el[4 + k]]);
        }
    }

    [Fact]
    public void InpHasNeperSetsAndSurfaces()
    {
        // The corner tetrahedron of the cube: on x0, y0 and z0, with the corner x0y0z0.
        Vec3[] corners = [O, X, Y, Z];
        var nodes = new List<Vec3>(corners);
        int Mid(int a, int b) { nodes.Add((corners[a] + corners[b]) / 2); return nodes.Count - 1; }
        int[] element = [0, 1, 2, 3, Mid(0, 1), Mid(1, 2), Mid(2, 0), Mid(0, 3), Mid(1, 3), Mid(2, 3)];
        var mesh = new TetMesh { Nodes = nodes, Elements = [element], SubCells = [0] };
        var path = Path.Combine(_dir, "one.inp");

        AbaqusInpWriter.Write(mesh, path);
        var lines = File.ReadAllLines(path);

        string After(string keyword) => lines[Array.IndexOf(lines, keyword) + 1];
        Assert.Equal("*Part, name=tess", lines[0]);
        Assert.Equal("1, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10", After("*Element, type=C3D10"));
        Assert.Equal("1", After("*Elset, elset=poly1"));
        Assert.Equal("1", After("*Nset, nset=x0y0z0"));
        Assert.Equal("1, 3, 4, 7, 8, 10", After("*Nset, nset=x0"));
        Assert.Equal("2", After("*Nset, nset=x1")); // only the corner (1, 0, 0)
        Assert.Equal("1, 2, 5", After("*Nset, nset=y0z0"));
        // Face S1 (corners 1, 2, 3) lies on z0, S2 (1, 4, 2) on y0, S4 (3, 4, 1) on x0.
        Assert.Equal("elt1-S1, S1", After("*Surface, type=ELEMENT, name=z0"));
        Assert.Equal("elt1-S2, S2", After("*Surface, type=ELEMENT, name=y0"));
        Assert.Equal("elt1-S4, S4", After("*Surface, type=ELEMENT, name=x0"));
        Assert.Equal("", After("*Surface, type=ELEMENT, name=x1"));
        Assert.Equal("*End Part", lines[^1]);
    }

    [Fact]
    public void InpReadsBack()
    {
        Vec3[] corners = [O, X, Y, Z, new(1, 1, 1)];
        var nodes = new List<Vec3>(corners);
        int Mid(int a, int b) { nodes.Add((corners[a] + corners[b]) / 2); return nodes.Count - 1; }
        int[] first = [0, 1, 2, 3, Mid(0, 1), Mid(1, 2), Mid(2, 0), Mid(0, 3), Mid(1, 3), Mid(2, 3)];
        int[] second = [1, 4, 2, 3, Mid(1, 4), Mid(4, 2), Mid(2, 1), Mid(1, 3), Mid(4, 3), Mid(2, 3)];
        var mesh = new TetMesh { Nodes = nodes, Elements = [first, second], SubCells = [0, 2] };
        var path = Path.Combine(_dir, "two.inp");
        AbaqusInpWriter.Write(mesh, path);

        var read = AbaqusInpReader.Read(path);

        Assert.Equal(nodes, read.Mesh.Nodes);
        Assert.Equal(mesh.Elements, read.Mesh.Elements);
        Assert.Equal([0, 2], read.Mesh.SubCells);
        Assert.Equal([1, 2], read.ElementIds);
    }

    [Fact]
    public void InpReaderTakesContinuationLinesAndSkipsOtherKeywords()
    {
        var path = Path.Combine(_dir, "hand.inp");
        File.WriteAllText(path, """
            ** comment
            *Heading
            hand-written
            *Node
            10, 0, 0, 0
            11, 1, 0, 0
            12, 0, 1, 0
            13, 0, 0, 1
            *Element, type=C3D4, elset=all
            7, 10, 11,
               12, 13
            *Elset, elset=poly3
            7
            *Elset, elset=other
            7
            *Material, name=steel
            """);

        var read = AbaqusInpReader.Read(path);

        Assert.Equal(4, read.Mesh.Nodes.Count);
        Assert.Equal([[0, 1, 2, 3]], read.Mesh.Elements);
        Assert.Equal([2], read.Mesh.SubCells);
        Assert.Equal([7], read.ElementIds);
    }

    [Fact]
    public void SizingIsClampedAndValidated()
    {
        var sizing = new MeshSizing { MaxSize = 0.1, EdgeFactor = 3, MinSize = 0.002 };
        Assert.Equal(0.1, sizing.SizeAt(1));
        Assert.Equal(0.03, sizing.SizeAt(0.01), 15);
        Assert.Equal(0.002, sizing.SizeAt(1e-6));
        Assert.Throws<ArgumentException>(() => new MeshSizing { MinSize = 0.5, MaxSize = 0.1 }.Validate());
        Assert.Throws<ArgumentException>(() => new MeshSizing { EdgeFactor = 0 }.Validate());
    }

    [Fact]
    public void GmshDiscoveryPrefersTheEnvironmentVariable()
    {
        var fake = Path.Combine(_dir, "gmsh-fake");
        File.WriteAllText(fake, "");
        Assert.Equal(fake, GmshExecutable.Discover(new Dictionary<string, string> { ["TESSA_GMSH"] = fake, ["PATH"] = "" }));
        Assert.Null(GmshExecutable.Discover(new Dictionary<string, string> { ["PATH"] = "" }, wellKnownDirectories: []));
    }
}
