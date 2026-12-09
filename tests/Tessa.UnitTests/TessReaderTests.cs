using System.Globalization;
using Tessa.Geometry;

namespace Tessa.UnitTests;

// Seed weights in .tess files by format version: up to 3.5 (Neper ≤ 6) the file holds the
// radius r = √w, from 3.6 (Neper 7) the Laguerre weight w itself. TessReader exposes w.
public sealed class TessReaderTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-tessreader-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // A unit cube with one cell, its seed at the centre with the given weight.
    private string Cube(string? format, string weight)
    {
        var lines = new List<string> { "***tess" };
        if (format is not null) lines.AddRange([" **format", $"   {format}"]);
        lines.AddRange(
        [
            " **general", "   3 standard",
            " **cell", "  1",
            "  *crysym", "   cubic",
            "  *seed", $"   1 0.5 0.5 0.5 {weight}",
            " **vertex", " 8",
        ]);
        int v = 1;
        foreach (var (x, y, z) in new[] { (0, 0, 0), (1, 0, 0), (1, 1, 0), (0, 1, 0), (0, 0, 1), (1, 0, 1), (1, 1, 1), (0, 1, 1) })
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"   {v++} {x} {y} {z} 0"));
        int[][] faces = [[1, 4, 3, 2], [5, 6, 7, 8], [1, 2, 6, 5], [4, 8, 7, 3], [1, 5, 8, 4], [2, 3, 7, 6]];
        lines.AddRange([" **face", " 6"]);
        for (int f = 0; f < faces.Length; f++)
            lines.AddRange([$"   {f + 1} 4 {string.Join(' ', faces[f])}", "     4 0 0 0 0", "     0 0 0 0", "     0 0 0 0 0"]);
        lines.AddRange([" **polyhedron", " 1", "   1 6 1 2 3 4 5 6", "***end"]);
        var path = Path.Combine(_dir, $"{Guid.NewGuid():N}.tess");
        File.WriteAllText(path, string.Join('\n', lines) + "\n");
        return path;
    }

    [Theory]
    [InlineData("3.5", "0.3", 0.09, 0.3)]
    [InlineData("3.4", "0.3", 0.09, 0.3)]
    [InlineData(null, "0.3", 0.09, 0.3)]
    [InlineData("3.6", "0.09", 0.09, 0.3)]
    [InlineData("3.10", "0.09", 0.09, 0.3)]
    [InlineData("3.6", "0", 0.0, 0.0)]
    public void SeedWeightsAreReadByFormatVersion(string? format, string weight, double laguerre, double radius)
    {
        var t = TessReader.Read(Cube(format, weight));
        Assert.Equal(format, t.FormatVersion);
        Assert.Equal(1, t.CellCount);
        var seed = Assert.Single(t.Seeds!);
        Assert.Equal(new Vec3(0.5, 0.5, 0.5), seed.Position);
        Assert.Equal(laguerre, seed.LaguerreWeight, 12);
        Assert.Equal(radius, seed.Radius, 12);
    }

    // Only format 3.6 can hold a negative Laguerre weight; it has no radius.
    [Fact]
    public void NegativeLaguerreWeightHasNoRadius()
    {
        var seed = Assert.Single(TessReader.Read(Cube("3.6", "-0.04")).Seeds!);
        Assert.Equal(-0.04, seed.LaguerreWeight, 12);
        Assert.True(double.IsNaN(seed.Radius));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("3.5", false)]
    [InlineData("3.6", true)]
    [InlineData("3.10", true)]
    [InlineData("4.0", true)]
    [InlineData("2.9", false)]
    [InlineData("tess", false)]
    public void FormatsFrom36StoreLaguerreWeights(string? format, bool expected) =>
        Assert.Equal(expected, TessReader.StoresLaguerreWeights(format));
}
