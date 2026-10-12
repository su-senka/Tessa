using Tessa.Infra;
using Tessa.RegressionTests.Support;

namespace Tessa.RegressionTests;

// Pins the voro++-based Feret tool byte-for-byte against the captured fixture output, so
// any change to the native layer (rebuild, refactor, replacement by a library) that
// alters a single digit of the Feret intervals or volume functions is caught.
public class NativeFeretTests
{
    [SkippableTheory]
    [InlineData("tiny")]
    [InlineData("medium")]
    public void FeretOutputMatchesFixture(string fixture)
    {
        var feret = NativeTools.RequireFeret();
        var dir = RepoPaths.Fixture(fixture);
        var outDir = Directory.CreateTempSubdirectory("tessa-feret-").FullName;
        try
        {
            var volumeFunction = Path.Combine(outDir, "volume_function");
            var intervals = Path.Combine(outDir, "feret");

            ProcessRunner.RunCommand(
            [
                feret,
                Path.Combine(dir, "tessellation"),
                Path.Combine(dir, "normals"),
                volumeFunction,
                intervals,
            ]);

            Assert.Equal(File.ReadAllBytes(Path.Combine(dir, "feret")), File.ReadAllBytes(intervals));
            Assert.Equal(File.ReadAllBytes(Path.Combine(dir, "volume_function")), File.ReadAllBytes(volumeFunction));
        }
        finally
        {
            Directory.Delete(outDir, recursive: true);
        }
    }
}
