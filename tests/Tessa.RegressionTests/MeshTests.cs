using Tessa.Infra;
using Tessa.Meshing;
using Tessa.RegressionTests.Support;
using Tessa.Runner;

namespace Tessa.RegressionTests;

// `tessa mesh` with the real Gmsh, when it is installed (it is not a build requirement).
public sealed class MeshTests : IDisposable
{
    // Under the current folder, so the test can also mesh by a relative path (see below).
    private readonly string _dir = Directory.CreateDirectory(
        Path.Combine(Environment.CurrentDirectory, "tessa-mesh-" + Guid.NewGuid().ToString("N")[..8])).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void GmshMeshesEverySubCellExactly()
    {
        var gmshPath = GmshExecutable.Discover();
        if (gmshPath is null) return;

        var config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig());
        var run = Pipeline.Run(new PipelineRequest
        {
            Config = config,
            Workspace = Filesystem.CreateRunWorkspace(_dir, runsInSubdir: false, runIdOverride: "mesh"),
            Seed = 42,
            Neper = new StubNeperRunner(),
        });

        var gmsh = new GmshRunner(gmshPath);
        var raw = MeshStage.MeshRun(run.Workspace.WorkspaceDir, new MeshSizing(), gmsh, improve: null);
        // A path relative to the current folder works too (Gmsh runs in the mesh folder).
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, run.Workspace.WorkspaceDir);
        Assert.False(Path.IsPathRooted(relative) || relative.StartsWith("..", StringComparison.Ordinal));
        var q = MeshStage.MeshRun(relative, new MeshSizing(), gmsh, new ImproveOptions());

        // Tessa's improvement only raises the worst angle and keeps every volume exact.
        Assert.True(q["min_dihedral_degrees"]!.GetValue<double>() > raw["min_dihedral_degrees"]!.GetValue<double>());
        Assert.True(q["elements_with_dihedral_below"]!["5"]!.GetValue<int>() <= raw["elements_with_dihedral_below"]!["5"]!.GetValue<int>());
        Assert.Null(raw["improvement"]);
        Assert.NotNull(q["improvement"]);

        var dir = Path.Combine(run.Workspace.ArtifactsDir, MeshStage.DirectoryName);
        Assert.Equal(0, q["reordered_elements"]!.GetValue<int>());
        Assert.True(q["min_elements_per_subcell"]!.GetValue<int>() >= 1);
        Assert.Equal(1.0, q["mesh_volume"]!.GetValue<double>(), 12);
        Assert.True(q["max_subcell_volume_error"]!.GetValue<double>() < 1e-13);
        Assert.True(q["min_dihedral_degrees"]!.GetValue<double>() > 0);

        // One poly<N> element set per sub-cell, as the Neper export numbers them.
        int subCells = File.ReadAllLines(Path.Combine(run.Workspace.ArtifactsDir, "geometry", "subcells.csv")).Length - 1;
        var inp = File.ReadAllLines(Path.Combine(dir, MeshStage.InpFile));
        Assert.Equal(subCells, inp.Count(l => l.StartsWith("*Elset, elset=poly", StringComparison.Ordinal)));
        Assert.Equal(6, inp.Count(l => l.StartsWith("*Surface, type=ELEMENT", StringComparison.Ordinal)));
        Assert.Equal(subCells + 1, File.ReadAllLines(Path.Combine(dir, "subcells.csv")).Length);
    }
}
