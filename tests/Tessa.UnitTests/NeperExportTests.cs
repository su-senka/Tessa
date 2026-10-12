using System.Globalization;
using Tessa.Infra;
using Tessa.Neper;
using Tessa.Solver;

namespace Tessa.UnitTests;

public class NeperExportTests
{
    // Every value of a fixture generated with Python's repr() must format identically.
    [Fact]
    public void PythonFloatMatchesPythonReprForReferenceValues()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "python_float_repr.txt");
        int checkedValues = 0;
        foreach (var line in File.ReadLines(path).Where(l => !l.StartsWith('#')))
        {
            var parts = line.Split(' ');
            double value = BitConverter.Int64BitsToDouble(long.Parse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture));
            Assert.Equal(parts[1], PythonFloat.Repr(value));
            checkedValues++;
        }
        Assert.Equal(2000, checkedValues);
    }

    [Theory]
    [InlineData(0.0, "0.0")]
    [InlineData(1.0, "1.0")]
    [InlineData(0.0001, "0.0001")]
    [InlineData(0.00001, "1e-05")]
    [InlineData(1e16, "1e+16")]
    [InlineData(1234567890123456.0, "1234567890123456.0")]
    [InlineData(-0.7867649999999999, "-0.7867649999999999")]
    public void PythonFloatKnownCases(double value, string expected) =>
        Assert.Equal(expected, PythonFloat.Repr(value));

    [Fact]
    public void SegmentsAlternateGapsAndLamellae()
    {
        Lamella[] lamellae = [new(Center: 0.3, Width: 0.1, Volume: 0), new(Center: 0.7, Width: 0.05, Volume: 0)];
        var segments = TwoScaleExport.SegmentLengthsInSubinterval(lamellae, a: 0, b: 1, c: 0, d: 1);

        Assert.Equal([false, true, false, true, false], segments.Select(s => s.IsLamella));
        Assert.Equal([0.2, 0.2, 0.25, 0.1, 0.25], segments.Select(s => s.Length), new ToleranceComparer(1e-12));
    }

    [Fact]
    public void SegmentsAreClippedToTheSubinterval()
    {
        Lamella[] lamellae = [new(Center: 0.3, Width: 0.1, Volume: 0)];
        var segments = TwoScaleExport.SegmentLengthsInSubinterval(lamellae, a: 0, b: 1, c: 0.25, d: 0.6);

        Assert.Equal([true, false], segments.Select(s => s.IsLamella));
        Assert.Equal([0.15, 0.2], segments.Select(s => s.Length), new ToleranceComparer(1e-12));
    }

    [Fact]
    public void GrainsOutsideTheUnitCubeAreDropped()
    {
        var cells = Enumerable.Range(1, 3).Select(i => new Cell(
            cid: i, generator: [0.5, 0.5, 0.5], radius: 0, a: -1, b: 1, volumeFraction: 0,
            twinningNormal: [0, 0, 1], twinningPropensity: 0, volumeFunction: [0.0, 1.0])).ToList();

        var layout = TwoScaleExport.Layout(cells, [-0.5, 0.0, -0.2], [0.5, 0.0, 0.0]);

        Assert.Equal([1], layout.Cells.Select(c => c.Cid));
    }

    // A grain whose last segment is narrower than 0.001: the original writes "w1:w2:" to
    // lam_wid but three orientations to cell1 (Neper 4.10 crashes on it); the consistent
    // export drops the narrow segment from both.
    [Theory]
    [InlineData(false, true, 3)]
    [InlineData(true, false, 2)]
    public void NarrowSegmentsAreSkipped(bool consistent, bool trailingColon, int orientations)
    {
        var cell = new Cell(
            cid: 1, generator: [0.5, 0.5, 0.5], radius: 0, a: 0.25, b: 1.25, volumeFraction: 0,
            twinningNormal: [0, 0, 1], twinningPropensity: 0, volumeFunction: [0.0, 1.0])
        {
            Orientation = [0.1, 0.2, 0.3],
            LamellaOrientation = [1.1, 1.2, 1.3],
            // Segments 0.4 (gap), 0.5995 (lamella), 0.0005 (gap).
            Lamellae = [new Lamella(Center: 0.94975, Width: 0.29975, Volume: 0)],
        };
        var layout = TwoScaleExport.Layout([cell], [0.25], [1.25]);
        var dir = Directory.CreateTempSubdirectory("tessa-neper-export-").FullName;
        try
        {
            TwoScaleExport.WriteInputs(layout, dir, consistent);
            var lamWid = File.ReadAllText(Path.Combine(dir, "lam_wid"));
            Assert.Equal(trailingColon, lamWid.EndsWith(":\n", StringComparison.Ordinal));
            Assert.Equal(2, lamWid.Trim().Split(' ')[1].Split(':', StringSplitOptions.RemoveEmptyEntries).Length);
            Assert.Equal(orientations, File.ReadAllLines(Path.Combine(dir, "cell1")).Length);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    private sealed class ToleranceComparer(double tolerance) : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => Math.Abs(x - y) <= tolerance;
        public int GetHashCode(double obj) => 0;
    }
}
