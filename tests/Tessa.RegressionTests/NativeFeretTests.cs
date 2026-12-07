using System.Globalization;
using System.Runtime.InteropServices;
using Tessa.RegressionTests.Support;
using Tessa.Runner;
using Tessa.Voronoi;

namespace Tessa.RegressionTests;

// Pins the voro++ layer (libtessa_voro) against output recorded from the former Feret and
// Feret_tiny command-line tools on the same inputs:
//   feret, volume_function      — the tools' own files (6 significant digits), which is
//                                 what the model consumes; must match byte for byte.
//   *.exact                     — the same computation printed with 17 significant digits
//                                 (round-trip exact), pinning the full-precision doubles.
public class NativeFeretTests
{
    // The reference data was produced by Clang on Apple silicon. Other compilers or
    // architectures may round differently in the last bit (see native/CMakeLists.txt).
    private static readonly bool IsReferencePlatform = TextParity.IsReferencePlatform;

    private static readonly double FullPrecisionTolerance = IsReferencePlatform ? 0.0 : 1e-12;

    [Theory]
    [InlineData("tiny")]
    [InlineData("medium")]
    public void LegacyTextOutputMatchesFormerToolByteForByte(string fixture)
    {
        var result = Compute(fixture).RoundedToLegacyPrecision();

        TextParity.AssertMatches(ReadFixtureText(fixture, "feret"), LegacyText.FormatIntervals(result), $"{fixture}/feret");
        TextParity.AssertMatches(ReadFixtureText(fixture, "volume_function"), LegacyText.FormatVolumeFunctions(result),
            $"{fixture}/volume_function");
    }

    [Theory]
    [InlineData("tiny")]
    [InlineData("medium")]
    public void FullPrecisionMatchesFormerTool(string fixture)
    {
        var result = Compute(fixture);

        AssertRows(ReadExact(fixture, "feret.exact"),
            result.A.Zip(result.B, (a, b) => new[] { a, b }).ToArray(), "feret");
        AssertRows(ReadExact(fixture, "volume_function.exact"), result.VolumeFunctions!, "volume_function");
    }

    // The volume-function cuts run on several threads; every thread count must give the
    // serial result exactly (all 125 medium grains span several batches with 3 threads).
    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(16)]
    public void ThreadCountDoesNotChangeTheResult(int threads)
    {
        var (generators, radii, normals) = ReadInputs("medium");
        var result = FeretGeometry.Compute(generators, radii, normals, threads: threads);

        AssertRows(ReadExact("medium", "volume_function.exact"), result.VolumeFunctions!, "volume_function");
        AssertRows(ReadExact("medium", "feret.exact"),
            result.A.Zip(result.B, (a, b) => new[] { a, b }).ToArray(), "feret");
    }

    [Theory]
    [InlineData("tiny")]
    [InlineData("medium")]
    public void UnitCubeClippingMatchesFormerFeretTiny(string fixture)
    {
        var (generators, radii, normals) = ReadInputs(fixture);
        var result = FeretGeometry.ComputeClippedToUnitCube(generators, radii, normals);

        AssertRows(ReadExact(fixture, "feret_unit_cube.exact"),
            result.A.Zip(result.B, (a, b) => new[] { a, b }).ToArray(), "feret_unit_cube");
    }

    private static FeretResult Compute(string fixture)
    {
        var (generators, radii, normals) = ReadInputs(fixture);
        return FeretGeometry.Compute(generators, radii, normals);
    }

    private static (List<double[]> Generators, List<double> Radii, List<double[]> Normals) ReadInputs(string fixture)
    {
        var (generators, radii) = Pipeline.ReadTessellation(RepoPaths.Fixture(fixture, "tessellation"));
        // normals: "id nx ny nz" per line, as written by the pipeline.
        var normals = ReadNumbers(RepoPaths.Fixture(fixture, "normals")).Select(row => row[1..]).ToList();
        return (generators, radii, normals);
    }

    private static string ReadFixtureText(string fixture, string file) =>
        File.ReadAllText(RepoPaths.Fixture(fixture, file));

    private static List<double[]> ReadExact(string fixture, string file) =>
        ReadNumbers(RepoPaths.Fixture(fixture, file));

    private static List<double[]> ReadNumbers(string path) =>
        File.ReadLines(path)
            .Where(line => line.Trim().Length > 0)
            .Select(line => line
                .Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Select(v => double.Parse(v, CultureInfo.InvariantCulture))
                .ToArray())
            .ToList();

    private static void AssertRows(IReadOnlyList<double[]> expected, IReadOnlyList<double[]> actual, string what)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (int i = 0; i < expected.Count; i++)
        {
            Assert.Equal(expected[i].Length, actual[i].Length);
            for (int k = 0; k < expected[i].Length; k++)
            {
                Assert.True(Snapshot.NumbersMatch(expected[i][k], actual[i][k], FullPrecisionTolerance),
                    $"{what}[{i}][{k}]: expected {expected[i][k]:R}, actual {actual[i][k]:R}");
            }
        }
    }
}
