using Tessa.Geometry;
using Tessa.Infra;
using Tessa.RegressionTests.Support;
using Tessa.Runner;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.RegressionTests;

// The min-TSED search (MismatchSearch) on the medium fixture after the deterministic solver
// with seed 42.
public sealed class MismatchSearchTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-search-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private sealed record Setup(
        Tessa.Config.AppConfig Config, SimulationInputs Inputs, Tessa.Crystallography.TwinningParameters Twinning, List<Cell> Cells);

    // allInner: every grain may twin, including those cut by the cube (the fixture's inner
    // grains all lie inside it).
    private static Setup Solved(bool allInner = false)
    {
        var config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig());
        var inputs = Pipeline.ReadInputs(config);
        var twinning = Pipeline.AnalyzeTwinning(config, inputs);
        var cells = Pipeline.BuildCells(config, inputs, twinning, Pipeline.ComputeGeometry(config, inputs, twinning));
        if (allInner)
            foreach (var cell in cells) cell.IsInner = true;
        FixtureCase.Solve(config, cells, seed: 42);
        return new Setup(config, inputs, twinning, cells);
    }

    private static Func<Cell, Xoshiro256StarStar, List<Lamella>> Placement(Setup s) =>
        SolverFactory.Build(s.Config.SolverBackend).Placement(s.Cells,
            new SolverSettings(s.Config.MaxLamellaePerCell, s.Config.Model.PlacementRules, s.Config.Model.RandomStreams));

    // The slab-based energy equals the mismatch measured on the exact nested geometry.
    [Fact]
    public void EnergyMatchesTheNestedGeometry()
    {
        var s = Solved();
        var energy = MismatchSearch.Energy(s.Inputs, s.Twinning);
        var slabs = s.Cells.Select(c => MismatchSearch.Slabs(c.Lamellae)).ToArray();

        var layout = Pipeline.ExportTwoScale(s.Config, s.Inputs, s.Twinning, s.Cells, Path.Combine(_dir, "neper"), LegacyText.Format);
        var geometry = GeometryStage.Build(s.Inputs, s.Twinning, layout).Geometry;
        var contacts = Pipeline.Mismatches(geometry, s.Twinning);

        Assert.Equal(contacts.Sum(c => c.Area), energy.BoundaryArea, 10);
        Assert.Equal(contacts.Sum(c => c.Area * c.MeanSquare), energy.Total(slabs), 10);
        Assert.True(energy.Total(slabs) > 0);
    }

    // Change(cell, …) is the difference of the totals.
    [Fact]
    public void ChangeIsTheDifferenceOfTotals()
    {
        var s = Solved();
        var energy = MismatchSearch.Energy(s.Inputs, s.Twinning);
        var slabs = s.Cells.Select(c => MismatchSearch.Slabs(c.Lamellae)).ToArray();
        var place = Placement(s);
        var rng = new Xoshiro256StarStar(7);
        double before = energy.Total(slabs);
        foreach (int i in Enumerable.Range(0, s.Cells.Count).Where(i => Tessa.Solver.Solver.Twins(s.Cells[i])).Take(5))
        {
            var replacement = MismatchSearch.Slabs(place(s.Cells[i], rng));
            double change = energy.Change(i, replacement, slabs);
            var after = slabs.ToArray();
            after[i] = replacement;
            Assert.Equal(energy.Total(after) - before, change, 12);
        }
    }

    // The parts add up to the mean-square total; with a fluctuation scale the energy is the
    // uniform part plus the thickness-weighted fluctuation, and Change still matches Total.
    [Fact]
    public void WeightedEnergyIsConsistent()
    {
        var s = Solved();
        var slabs = s.Cells.Select(c => MismatchSearch.Slabs(c.Lamellae)).ToArray();
        var plain = MismatchSearch.Energy(s.Inputs, s.Twinning);
        var parts = plain.Components(slabs);
        Assert.Equal(plain.Total(slabs), parts.Uniform + parts.Fluctuation, 12);
        Assert.True(parts.Uniform > 0 && parts.Fluctuation > 0);

        const double scale = 0.04;
        var weighted = MismatchSearch.Energy(s.Inputs, s.Twinning, fluctuationScale: scale);
        Assert.Equal(parts.Uniform + parts.FluctuationTimesThickness / scale, weighted.Total(slabs), 10);
        var rng = new Xoshiro256StarStar(3);
        var place = Placement(s);
        foreach (int i in Enumerable.Range(0, s.Cells.Count).Where(i => Tessa.Solver.Solver.Twins(s.Cells[i])).Take(5))
        {
            var replacement = MismatchSearch.Slabs(place(s.Cells[i], rng));
            var after = slabs.ToArray();
            after[i] = replacement;
            Assert.Equal(weighted.Total(after) - weighted.Total(slabs), weighted.Change(i, replacement, slabs), 12);
        }

        var result = MismatchSearch.Run(s.Cells, weighted, place, sweeps: 2, seed: 5);
        Assert.Equal(scale, result.FluctuationScale);
        Assert.True(result.FinalEnergy < result.InitialEnergy);
        Assert.Equal(parts.Uniform + parts.Fluctuation, result.InitialMismatch * plain.BoundaryArea, 10);
        Assert.Equal(result.FinalEnergy, weighted.Total(s.Cells.Select(c => MismatchSearch.Slabs(c.Lamellae)).ToArray()), 10);
    }

    // Periodic cube faces: the wall patches tile each pair of opposite walls (area 3 in all,
    // less where a grain meets itself across the cube), and Change still matches Total.
    [Fact]
    public void PeriodicFacesTileTheWalls()
    {
        var s = Solved(allInner: true);
        var free = MismatchSearch.Energy(s.Inputs, s.Twinning);
        var periodic = MismatchSearch.Energy(s.Inputs, s.Twinning, cubeFaces: Tessa.Config.MismatchCubeFaces.Periodic);
        double walls = periodic.BoundaryArea - free.BoundaryArea;
        Assert.InRange(walls, 2.95, 3 + 1e-9);

        var slabs = s.Cells.Select(c => MismatchSearch.Slabs(c.Lamellae)).ToArray();
        Assert.True(periodic.Total(slabs) > free.Total(slabs));
        var place = Placement(s);
        var rng = new Xoshiro256StarStar(11);
        var cut = MismatchSearch.CubeConstraint(s.Inputs, s.Twinning, s.Cells, Tessa.Config.MismatchCubeFaces.Periodic).Cut;
        foreach (int i in Enumerable.Range(0, s.Cells.Count).Where(i => cut[i] && Tessa.Solver.Solver.Twins(s.Cells[i])).Take(8))
        {
            var replacement = MismatchSearch.Slabs(place(s.Cells[i], rng));
            var after = slabs.ToArray();
            after[i] = replacement;
            Assert.Equal(periodic.Total(after) - periodic.Total(slabs), periodic.Change(i, replacement, slabs), 10);
        }
    }

    // Frozen: grains cut by the cube keep their lamellae. KeepInCube: they keep their twinned
    // volume inside the cube (within the tolerance), checked against the exact nested geometry.
    [Fact]
    public void CubeConstraintsHold()
    {
        var frozen = Solved(allInner: true);
        var placed = frozen.Cells.Select(c => c.Lamellae).ToList();
        var energy = MismatchSearch.Energy(frozen.Inputs, frozen.Twinning);
        var constraint = MismatchSearch.CubeConstraint(frozen.Inputs, frozen.Twinning, frozen.Cells, Tessa.Config.MismatchCubeFaces.Frozen);
        var result = MismatchSearch.Run(frozen.Cells, energy, Placement(frozen), sweeps: 3, seed: 42, constraint: constraint);
        Assert.True(result.CutGrains > 0 && result.Accepted > 0);
        for (int i = 0; i < frozen.Cells.Count; i++)
            if (constraint.Cut[i]) Assert.Same(placed[i], frozen.Cells[i].Lamellae);

        // In-cube lamella volume per grain, measured independently by voro++.
        static (double[] Twinned, double[] Volume) InCube(Setup s)
        {
            var v = FeretGeometry.ComputeSlabVolumes(s.Inputs.Generators, s.Inputs.Radii, s.Twinning.Normals,
                s.Cells.Select(c => (IReadOnlyList<Slab>)c.Lamellae.Select(l => new Slab(l.Center - l.Width, l.Center + l.Width)).ToList()).ToList(),
                clipToUnitCube: true);
            return (v.Slabs.Select(x => x.Sum()).ToArray(), v.CellVolumes.ToArray());
        }
        var keep = Solved(allInner: true);
        var before = InCube(keep);
        var keepPlaced = keep.Cells.Select(c => c.Lamellae).ToList();
        var keepConstraint = MismatchSearch.CubeConstraint(keep.Inputs, keep.Twinning, keep.Cells, Tessa.Config.MismatchCubeFaces.KeepInCube);
        var kept = MismatchSearch.Run(keep.Cells, energy, Placement(keep), sweeps: 3, seed: 42, constraint: keepConstraint);
        Assert.True(kept.RejectedAtCube > 0 && kept.Accepted > 0);
        Assert.True(kept.FinalMismatch < kept.InitialMismatch);
        var after = InCube(keep);
        int moved = 0;
        for (int i = 0; i < keep.Cells.Count; i++)
        {
            if (!keepConstraint.Cut[i]) continue;
            Assert.InRange(after.Twinned[i] - before.Twinned[i],
                -MismatchSearch.InCubeTolerance * before.Volume[i] - 1e-12, MismatchSearch.InCubeTolerance * before.Volume[i] + 1e-12);
            if (!ReferenceEquals(keep.Cells[i].Lamellae, keepPlaced[i])) moved++;
        }
        Assert.True(moved > 0); // some cut grains did move
    }

    // CubeWalls.SlabVolume on the unit cube: an axis-aligned slab and a tilted one (x + y ≤ s
    // has volume s²/2 for s ≤ 1).
    [Fact]
    public void SlabVolumeIsExact()
    {
        Vec3 V(double x, double y, double z) => new(x, y, z);
        Vec3[][] cube =
        [
            [V(0, 0, 0), V(0, 1, 0), V(1, 1, 0), V(1, 0, 0)], [V(0, 0, 1), V(1, 0, 1), V(1, 1, 1), V(0, 1, 1)],
            [V(0, 0, 0), V(1, 0, 0), V(1, 0, 1), V(0, 0, 1)], [V(0, 1, 0), V(0, 1, 1), V(1, 1, 1), V(1, 1, 0)],
            [V(0, 0, 0), V(0, 0, 1), V(0, 1, 1), V(0, 1, 0)], [V(1, 0, 0), V(1, 1, 0), V(1, 1, 1), V(1, 0, 1)],
        ];
        Assert.Equal(0.3, CubeWalls.SlabVolume(cube, V(0, 0, 0), V(1, 0, 0), 0.2, 0.5), 12);
        Assert.Equal(1, CubeWalls.SlabVolume(cube, V(0.5, 0.5, 0.5), V(0, 0, 1), -2, 2), 12);
        var n = V(1, 1, 0).Normalized();
        double s = 0.8;
        Assert.Equal(s * s / 2, CubeWalls.SlabVolume(cube, V(0, 0, 0), n, -1, s / Math.Sqrt(2)), 12);
        // Inward-oriented faces give the same volume.
        var inward = cube.Select(f => f.Reverse().ToArray()).ToArray();
        Assert.Equal(0.3, CubeWalls.SlabVolume(inward, V(0, 0, 0), V(1, 0, 0), 0.2, 0.5), 12);
    }

    // The search lowers the mismatch, keeps every cell's lamellae a placement of the per-cell
    // model, and a seed reproduces it.
    [Fact]
    public void SearchLowersTheMismatchReproducibly()
    {
        var first = Solved();
        var energy = MismatchSearch.Energy(first.Inputs, first.Twinning);
        var original = first.Cells.Select(c => c.Lamellae).ToList();
        var result = MismatchSearch.Run(first.Cells, energy, Placement(first), sweeps: 3, seed: 42);

        Assert.True(result.Moves > 0);
        Assert.InRange(result.Accepted, 1, result.Moves);
        Assert.True(result.FinalMismatch < result.InitialMismatch, $"{result.InitialMismatch} -> {result.FinalMismatch}");
        var slabs = first.Cells.Select(c => MismatchSearch.Slabs(c.Lamellae)).ToArray();
        Assert.Equal(result.FinalMismatch, energy.Total(slabs) / energy.BoundaryArea, 12);
        for (int i = 0; i < first.Cells.Count; i++)
        {
            var cell = first.Cells[i];
            if (!Tessa.Solver.Solver.Twins(cell)) Assert.Same(original[i], cell.Lamellae);
            Assert.InRange(cell.Lamellae.Count, 0, first.Config.MaxLamellaePerCell);
            foreach (var l in cell.Lamellae) Assert.InRange(l.Center, cell.A, cell.B);
        }

        var second = Solved();
        var again = MismatchSearch.Run(second.Cells, energy, Placement(second), sweeps: 3, seed: 42);
        Assert.Equal(result, again);
        for (int i = 0; i < first.Cells.Count; i++)
            Assert.Equal(first.Cells[i].Lamellae, second.Cells[i].Lamellae);
    }
}
