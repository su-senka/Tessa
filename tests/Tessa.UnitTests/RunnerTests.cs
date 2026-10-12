using System.Globalization;
using System.Text.Json;
using Tessa.Runner;
using Tessa.Solver;
using Xunit;

namespace Tessa.UnitTests;

// Tests for Pipeline helpers. Each test uses a temporary directory that is
// cleaned up in Dispose, so tests are order-independent and leave no artefacts.
public sealed class RunnerTests : IDisposable
{
    private readonly string _tmp;

    public RunnerTests()
    {
        _tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tmp);
    }

    public void Dispose() => Directory.Delete(_tmp, recursive: true);

    private string Tmp(string name) => Path.Combine(_tmp, name);

    private void Write(string name, string content) =>
        File.WriteAllText(Tmp(name), content, System.Text.Encoding.UTF8);

    // ── ReadTessellation ────────────────────────────────────────────────────

    [Fact]
    public void ReadTessellation_ParsesGeneratorsAndRadii()
    {
        Write("tess.dat",
            "0 0.1 0.2 0.3 0.4\n" +
            "1 0.5 0.6 0.7 0.8\n");

        var (gens, radii) = Pipeline.ReadTessellation(Tmp("tess.dat"));

        Assert.Equal(2, gens.Count);
        Assert.Equal([0.1, 0.2, 0.3], gens[0]);
        Assert.Equal([0.5, 0.6, 0.7], gens[1]);
        Assert.Equal([0.4, 0.8], radii);
    }

    [Fact]
    public void ReadTessellation_SkipsShortLines()
    {
        Write("tess.dat",
            "0 0.1 0.2 0.3 0.4\n" +
            "bad line\n" +
            "\n" +
            "1 0.5 0.6 0.7 0.8\n");

        var (gens, radii) = Pipeline.ReadTessellation(Tmp("tess.dat"));

        Assert.Equal(2, gens.Count);
        Assert.Equal(2, radii.Count);
    }

    [Fact]
    public void ReadTessellation_IgnoresExtraColumns()
    {
        Write("tess.dat", "idx 0.1 0.2 0.3 0.4 extra_col\n");

        var (gens, radii) = Pipeline.ReadTessellation(Tmp("tess.dat"));

        Assert.Single(gens);
        Assert.Equal(0.1, gens[0][0], precision: 12);
        Assert.Equal(0.4, radii[0], precision: 12);
    }

    // ── ReadOrientation ─────────────────────────────────────────────────────

    [Fact]
    public void ReadOrientation_ParsesEulerAngles()
    {
        Write("ori.dat",
            "1.0 2.0 3.0\n" +
            "0.1 0.2 0.3\n");

        var oris = Pipeline.ReadOrientation(Tmp("ori.dat"));

        Assert.Equal(2, oris.Count);
        Assert.Equal(1.0, oris[0][0], precision: 12);
        Assert.Equal(2.0, oris[0][1], precision: 12);
        Assert.Equal(3.0, oris[0][2], precision: 12);
        Assert.Equal(0.1, oris[1][0], precision: 12);
    }

    [Fact]
    public void ReadOrientation_SkipsShortLines()
    {
        Write("ori.dat",
            "1.0 2.0 3.0\n" +
            "only two\n" +
            "4.0 5.0 6.0\n");

        var oris = Pipeline.ReadOrientation(Tmp("ori.dat"));

        Assert.Equal(2, oris.Count);
    }

    // ── ReadInnerCells ───────────────────────────────────────────────────────

    [Fact]
    public void ReadInnerCells_ConvertsTenBaseToZeroBase()
    {
        Write("inner.dat", "1\n3\n5\n");

        var inner = Pipeline.ReadInnerCells(Tmp("inner.dat"));

        Assert.Equal(new HashSet<int> { 0, 2, 4 }, inner);
    }

    [Fact]
    public void ReadInnerCells_SkipsBlankLines()
    {
        Write("inner.dat", "2\n\n4\n");

        var inner = Pipeline.ReadInnerCells(Tmp("inner.dat"));

        Assert.Equal(2, inner.Count);
        Assert.Contains(1, inner);
        Assert.Contains(3, inner);
    }

    // ── WriteIndexedRows ─────────────────────────────────────────────────────

    [Fact]
    public void WriteIndexedRows_WritesOneBasedIndexAndValues()
    {
        var rows = new List<IReadOnlyList<double>>
        {
            new double[] { 0.1, 0.2, 0.3 },
            new double[] { 0.4, 0.5 },
        };

        var path = Tmp("out.txt");
        Pipeline.WriteIndexedRows(path, rows);

        var lines = File.ReadAllLines(path);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("1 ", lines[0]);
        Assert.StartsWith("2 ", lines[1]);
        Assert.Contains("0.1", lines[0]);
        Assert.Contains("0.4", lines[1]);
    }

    [Fact]
    public void WriteIndexedRows_ReturnsAbsolutePath()
    {
        var rows = new List<IReadOnlyList<double>> { new double[] { 1.0 } };
        var path = Tmp("rows.txt");

        var returned = Pipeline.WriteIndexedRows(path, rows);

        Assert.Equal(Path.GetFullPath(path), returned);
    }

    // ── ReadFeret ───────────────────────────────────────────────────────────

    [Fact]
    public void ReadFeret_ParsesTwoColumnFile()
    {
        Write("feret.dat",
            "-0.5 0.5\n" +
            "-1.0 1.0\n");

        var (a, b) = Pipeline.ReadFeret(Tmp("feret.dat"));

        Assert.Equal([-0.5, -1.0], a);
        Assert.Equal([0.5, 1.0], b);
    }

    [Fact]
    public void ReadFeret_SkipsLinesWithFewerThanTwoValues()
    {
        Write("feret.dat",
            "-0.5 0.5\n" +
            "lone\n" +
            "-1.0 1.0\n");

        var (a, b) = Pipeline.ReadFeret(Tmp("feret.dat"));

        Assert.Equal(2, a.Count);
    }

    // ── ReadVolumeFunction ───────────────────────────────────────────────────

    [Fact]
    public void ReadVolumeFunction_ReadsRows()
    {
        var row = string.Join(" ", Enumerable.Range(0, 100).Select(i => i.ToString(CultureInfo.InvariantCulture)));
        Write("vf.dat", row + "\n");

        var matrix = Pipeline.ReadVolumeFunction(Tmp("vf.dat"), 1);

        Assert.Single(matrix);
        Assert.Equal(100, matrix[0].Length);
        Assert.Equal(0.0, matrix[0][0], precision: 12);
        Assert.Equal(99.0, matrix[0][99], precision: 12);
    }

    [Fact]
    public void ReadVolumeFunction_PadsShortMatrix()
    {
        Write("vf.dat", "");

        var matrix = Pipeline.ReadVolumeFunction(Tmp("vf.dat"), 3);

        Assert.Equal(3, matrix.Count);
        Assert.All(matrix, row => Assert.All(row, v => Assert.Equal(0.0, v)));
    }

    [Fact]
    public void ReadVolumeFunction_TruncatesToNumCells()
    {
        var row = string.Join(" ", Enumerable.Repeat("1.0", 100));
        var content = string.Concat(Enumerable.Repeat(row + "\n", 5));
        Write("vf.dat", content);

        var matrix = Pipeline.ReadVolumeFunction(Tmp("vf.dat"), 3);

        Assert.Equal(3, matrix.Count);
    }

    [Fact]
    public void ReadVolumeFunction_PadsShortRowWithZeros()
    {
        Write("vf.dat", "1.0 2.0 3.0\n");

        var matrix = Pipeline.ReadVolumeFunction(Tmp("vf.dat"), 1);

        Assert.Single(matrix);
        Assert.Equal(100, matrix[0].Length);
        Assert.Equal(1.0, matrix[0][0], precision: 12);
        Assert.Equal(0.0, matrix[0][3], precision: 12);
    }

    // ── ComputeTwinningThresholds ────────────────────────────────────────────

    [Fact]
    public void ComputeTwinningThresholds_EmptyList_DoesNothing()
    {
        Pipeline.ComputeTwinningThresholds([]);
    }

    [Fact]
    public void ComputeTwinningThresholds_UniformVolume_SetsMinLoc()
    {
        var cells = new[] { MakeCellWithVolume(1.0), MakeCellWithVolume(1.0) };

        Pipeline.ComputeTwinningThresholds(cells, minLoc: 0.4, maxLoc: 0.2);

        Assert.Equal(0.4, cells[0].TwinningThreshold, precision: 12);
        Assert.Equal(0.4, cells[1].TwinningThreshold, precision: 12);
    }

    [Fact]
    public void ComputeTwinningThresholds_SmallestCellGetsMinLoc()
    {
        var small = MakeCellWithVolume(1.0);
        var large = MakeCellWithVolume(8.0);

        Pipeline.ComputeTwinningThresholds([small, large], minLoc: 0.4, maxLoc: 0.2);

        Assert.Equal(0.4, small.TwinningThreshold, precision: 10);
        Assert.Equal(0.2, large.TwinningThreshold, precision: 10);
    }

    [Fact]
    public void ComputeTwinningThresholds_IntermediateVolumeInterpolates()
    {
        var small = MakeCellWithVolume(1.0);
        var mid   = MakeCellWithVolume(4.0);
        var large = MakeCellWithVolume(8.0);

        Pipeline.ComputeTwinningThresholds([small, mid, large], minLoc: 0.4, maxLoc: 0.2);

        // Threshold for mid must be strictly between minLoc and maxLoc.
        Assert.True(mid.TwinningThreshold > 0.2 && mid.TwinningThreshold < 0.4);
    }

    // ── WritePlaceholderTess ─────────────────────────────────────────────────

    [Fact]
    public void WritePlaceholderTess_ContainsRequiredSentinels()
    {
        var path = Tmp("test.tess");
        Pipeline.WritePlaceholderTess(path, 42);

        var content = File.ReadAllText(path);
        Assert.Contains("***tess", content);
        Assert.Contains("**format", content);
        Assert.Contains("**cell", content);
        Assert.Contains("42", content);
    }

    [Fact]
    public void WritePlaceholderTess_ReturnsAbsolutePath()
    {
        var path = Tmp("test2.tess");
        var returned = Pipeline.WritePlaceholderTess(path, 1);

        Assert.Equal(Path.GetFullPath(path), returned);
    }

    // ── CellsToSerializable ──────────────────────────────────────────────────

    [Fact]
    public void CellsToSerializable_ContainsExpectedKeys()
    {
        var cell = MakeCellWithVolume(1.0);
        cell.Cid = 7;
        cell.IsInner = true;

        var serializable = Pipeline.CellsToSerializable([cell]);

        Assert.Single(serializable);
        var dict = serializable[0];
        Assert.True(dict.ContainsKey("cid"));
        Assert.True(dict.ContainsKey("volume_function_approximation"));
        Assert.True(dict.ContainsKey("min_lamellae_width"));
        Assert.True(dict.ContainsKey("max_lamellae_width"));
        Assert.True(dict.ContainsKey("lamellae"));
        Assert.Equal(7, dict["cid"]);
        Assert.Equal(true, dict["is_inner"]);
    }

    [Fact]
    public void CellsToSerializable_SerializesToValidJson()
    {
        var cells = new[] { MakeCellWithVolume(1.0) };

        var serializable = Pipeline.CellsToSerializable(cells);
        var json = JsonSerializer.Serialize(serializable, new JsonSerializerOptions { WriteIndented = true });
        using var doc = JsonDocument.Parse(json);

        Assert.Equal(JsonValueKind.Array, doc.RootElement.ValueKind);
        Assert.Equal(1, doc.RootElement.GetArrayLength());
    }

    // ── Helpers ──────────────────────────────────────────────────────────────

    private static Cell MakeCellWithVolume(double volume)
    {
        var vf = Enumerable.Range(0, 100).Select(i => volume * i / 99.0).ToArray();
        return new Cell(
            cid: 1,
            generator: new double[] { 0.5, 0.5, 0.5 },
            radius: 0.1,
            a: 0.0,
            b: 1.0,
            volumeFraction: 0.3,
            twinningNormal: new double[] { 0.0, 0.0, 1.0 },
            twinningPropensity: 0.5,
            volumeFunction: vf,
            volume: volume);
    }
}
