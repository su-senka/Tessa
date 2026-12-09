using Tessa.Infra;
using Tessa.RegressionTests.Support;
using Tessa.Runner;

namespace Tessa.RegressionTests;

// TSED-lin of a finished run (LinearTsed) on the medium fixture: the per-grain table and the
// laminate voxels.
public sealed class LinearTsedTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-tsedlin-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Run()
    {
        var result = Pipeline.Run(new PipelineRequest
        {
            Config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig()),
            Workspace = Filesystem.CreateRunWorkspace(_dir, runsInSubdir: false, runIdOverride: "run"),
            Seed = 42,
            Neper = new StubNeperRunner(),
        });
        return result.Workspace.WorkspaceDir;
    }

    // The grains' voxels fill the cube and their energies average to the run's; lamella shares
    // average to the lamella fraction; boundary attributes are shares and angles in range.
    [Fact]
    public void GrainTableAddsUpToTheRun()
    {
        var dir = Run();
        foreach (bool laminate in new[] { false, true })
        {
            var (result, grains) = LinearTsed.ComputeGrains(dir, new LinearTsed.Options { Grid = 16, LaminateVoxels = laminate });
            Assert.True(result.Converged);
            Assert.Equal(1, grains.Sum(g => g.VoxelVolume), 12);
            Assert.Equal(result.Total, grains.Sum(g => g.Energy * g.VoxelVolume), result.Total * 1e-9);
            Assert.Equal(result.LamellaFraction, grains.Sum(g => g.LamellaShare * g.VoxelVolume), 1e-9);
            Assert.All(grains, g =>
            {
                Assert.True(g.MaxEnergy >= g.Energy);
                Assert.InRange(g.TerminationShare, 0, 1 + 1e-9);
                Assert.InRange(g.MeetingShare, 0, g.TerminationShare + 1e-9);
                Assert.InRange(g.MaxDisorientation, g.MeanDisorientation - 1e-9, 62.81);
            });
            Assert.Contains(grains, g => g.Lamellae > 0 && g.TerminationShare > 0);
            // A grain inside the cube is all voxels: its voxel volume is its volume.
            var inside = grains.Where(g => g.InCube).ToList();
            Assert.NotEmpty(inside);
            Assert.All(grains.Where(g => g.InCore), g => Assert.True(g.InCube));
            Assert.Equal(inside.Sum(g => g.Volume), inside.Sum(g => g.VoxelVolume), 0.05 * inside.Sum(g => g.Volume));
        }
    }

    // Sub-cube means average to the run's energy and lamella fraction.
    [Fact]
    public void BlocksAverageToTheRun()
    {
        var result = LinearTsed.Compute(Run(), new LinearTsed.Options { Grid = 16, LaminateVoxels = true, KeepFields = true });
        var blocks = LinearTsed.Blocks(result, 4);
        Assert.Equal(64, blocks.Count);
        Assert.Equal(result.Total, blocks.Average(b => b.Energy), result.Total * 1e-9);
        Assert.Equal(result.LamellaFraction, blocks.Average(b => b.LamellaShare), 1e-9);
        Assert.Equal(8, blocks.Count(b => b.Boundary == 0));
        Assert.Equal(8, blocks.Count(b => b.Boundary == 3));
        Assert.Throws<ArgumentOutOfRangeException>(() => LinearTsed.Blocks(result, 3));
    }

    // Laminate voxels: mixed voxels exist, and the energy differs from voxels by their centre
    // by less than the grid error of the latter (both converge to the same limit).
    [Fact]
    public void LaminateVoxelsStayCloseToTheCentreVoxels()
    {
        var dir = Run();
        var plain = LinearTsed.Compute(dir, new LinearTsed.Options { Grid = 32 });
        var laminate = LinearTsed.Compute(dir, new LinearTsed.Options { Grid = 32, LaminateVoxels = true, KeepFields = true });
        Assert.Contains(laminate.Fields!.LamellaShare, f => f > 0 && f < 1);
        Assert.InRange(laminate.Total / plain.Total, 0.7, 1.05);
        Assert.Equal(plain.LamellaFraction, laminate.LamellaFraction, 0.02);
    }
}
