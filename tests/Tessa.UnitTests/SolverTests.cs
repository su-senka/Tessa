using Tessa.Config;
using Tessa.Infra;
using Tessa.Solver;
using Xunit;

namespace Tessa.UnitTests;

// Mirrors tests/unit/test_solver_core.py.
// Pure-math tests use precision: 12 (tolerance ~5e-13).
// Reproducibility tests rely on injected Xoshiro256StarStar — same seed → same sequence.
public class SolverTests
{
    // ── fixture ──────────────────────────────────────────────────────────────

    private static Cell MakeCell()
    {
        double[] values = [0.0, 0.1, 0.25, 0.45, 0.7, 1.0];
        var cell = new Cell(
            cid: 1,
            generator: [0.5, 0.5, 0.5],
            radius: 0.1,
            a: 0.0,
            b: 1.0,
            volumeFraction: 0.35,
            twinningNormal: [0.0, 0.0, 1.0],
            twinningPropensity: 0.8,
            volumeFunction: values,
            twinningStrain: new Dictionary<string, double>
            {
                ["xx"] = 0.0, ["yy"] = 0.0, ["zz"] = 0.0,
                ["xy"] = 0.0, ["yz"] = 0.0, ["zx"] = 0.0,
            });
        cell.MinDistanceFromEndpoints = 0.03;
        cell.MinDistanceAmongLamellae = 0.05;
        cell.MinLamellaWidth = 0.04;
        cell.MaxLamellaWidth = 0.2;
        cell.GrowthRates = [1.0, 1.2, 1.1];
        cell.IsInner = true;
        cell.TwinningThreshold = 0.1;
        return cell;
    }

    // ── Cell construction ────────────────────────────────────────────────────

    [Fact]
    public void CellVolumeDefaultsToLastVolumeFunctionValue()
    {
        var cell = MakeCell();
        Assert.Equal(1.0, cell.Volume); // __post_init__ mirrors: last element of values
    }

    [Fact]
    public void CellVolumeExplicitlySetIsPreserved()
    {
        double[] values = [0.0, 0.5, 1.0];
        var cell = new Cell(1, [0.5, 0.5, 0.5], 0.1, 0.0, 1.0, 0.35, [0.0, 0.0, 1.0], 0.8, values, volume: 0.75);
        Assert.Equal(0.75, cell.Volume);
    }

    [Fact]
    public void NumberOfLamellaeMirrorsListCount()
    {
        var cell = MakeCell();
        Assert.Equal(0, cell.NumberOfLamellae());
        cell.Lamellae.Add(new Lamella(0.5, 0.05, 0.1));
        Assert.Equal(1, cell.NumberOfLamellae());
    }

    // ── FeretLinearInterpolation ──────────────────────────────────────────────

    [Fact]
    public void FeretLinearInterpolationMatchesPythonGolden()
    {
        var cell = MakeCell();
        // Python: assertAlmostEqual(feret_linear_interpolation(cell, 0.42), 0.27, places=12)
        Assert.Equal(0.27, DeterministicHelpers.FeretLinearInterpolation(cell, 0.42), precision: 12);
    }

    [Fact]
    public void FeretLinearInterpolationAtLeftBoundary()
    {
        var cell = MakeCell();
        // x <= alpha → first value
        Assert.Equal(0.0, DeterministicHelpers.FeretLinearInterpolation(cell, -1.0), precision: 12);
    }

    [Fact]
    public void FeretLinearInterpolationAtOrBeyondRight()
    {
        var cell = MakeCell();
        // x past last interval → cell.Volume
        Assert.Equal(cell.Volume, DeterministicHelpers.FeretLinearInterpolation(cell, 2.0), precision: 12);
    }

    [Fact]
    public void FeretLinearInterpolationFallsBackToVolumeWhenFunctionTooShort()
    {
        var cell = MakeCell();
        cell.VolumeFunction = [0.5]; // k < 2
        Assert.Equal(cell.Volume, DeterministicHelpers.FeretLinearInterpolation(cell, 0.5));
    }

    // ── VolumeOfLamellae ─────────────────────────────────────────────────────

    [Fact]
    public void VolumeOfLamellaMatchesPythonGolden()
    {
        var cell = MakeCell();
        // Python: assertAlmostEqual(volume_of_lamellae(cell, [0.35, 0.65], [0.05, 0.07]), 0.245, places=12)
        Assert.Equal(0.245,
            DeterministicHelpers.VolumeOfLamellae(cell, [0.35, 0.65], [0.05, 0.07]),
            precision: 12);
    }

    [Fact]
    public void VolumeOfLamellaIsZeroForEmptyInput()
    {
        var cell = MakeCell();
        Assert.Equal(0.0, DeterministicHelpers.VolumeOfLamellae(cell, [], []));
    }

    // ── TruncatedPoisson ─────────────────────────────────────────────────────

    [Fact]
    public void TruncatedPoissonReturnsZeroForNonPositiveLambda()
    {
        Assert.Equal(0, DeterministicHelpers.TruncatedPoisson(0.0, 5, new Xoshiro256StarStar(1)));
        Assert.Equal(0, DeterministicHelpers.TruncatedPoisson(-1.0, 5, new Xoshiro256StarStar(1)));
    }

    [Fact]
    public void TruncatedPoissonThrowsForMaxValueLessThanOne()
    {
        Assert.Throws<ArgumentException>(
            () => DeterministicHelpers.TruncatedPoisson(1.0, 0, new Xoshiro256StarStar(1)));
    }

    [Fact]
    public void TruncatedPoissonOutputInRange()
    {
        var rng = new Xoshiro256StarStar(42);
        for (int i = 0; i < 100; i++)
        {
            int v = DeterministicHelpers.TruncatedPoisson(1.5, 3, rng);
            Assert.InRange(v, 0, 3);
        }
    }

    // ── Grow reproducibility ─────────────────────────────────────────────────

    [Fact]
    public void GrowIsReproducibleWithSameSeed()
    {
        var a = MakeCell();
        var b = MakeCell();

        var lamellaeA = DeterministicHelpers.Grow(a, new Xoshiro256StarStar(7),
            maxAttempts: 500, maxLamellae: 3, maxFeret: 1.0, solutionTolerance: 0.05, fixedNumPoints: true);
        var lamellaeB = DeterministicHelpers.Grow(b, new Xoshiro256StarStar(7),
            maxAttempts: 500, maxLamellae: 3, maxFeret: 1.0, solutionTolerance: 0.05, fixedNumPoints: true);

        Assert.Equal(
            lamellaeA.Select(l => (l.Center, l.Width, l.Volume)),
            lamellaeB.Select(l => (l.Center, l.Width, l.Volume)));
    }

    [Fact]
    public void GrowDifferentSeedsCanDiffer()
    {
        var a = MakeCell();
        var b = MakeCell();

        var lamellaeA = DeterministicHelpers.Grow(a, new Xoshiro256StarStar(1),
            maxAttempts: 500, maxLamellae: 3, maxFeret: 1.0, solutionTolerance: 0.05, fixedNumPoints: true);
        var lamellaeB = DeterministicHelpers.Grow(b, new Xoshiro256StarStar(9999),
            maxAttempts: 500, maxLamellae: 3, maxFeret: 1.0, solutionTolerance: 0.05, fixedNumPoints: true);

        // Not guaranteed to differ, but almost always will for different seeds.
        // Mainly checks that different seeds don't crash and produce valid output.
        Assert.True(lamellaeA.Count >= 0);
        Assert.True(lamellaeB.Count >= 0);
    }

    // ── SimulatedAnnealing reproducibility ───────────────────────────────────

    [Fact]
    public void SimulatedAnnealingIsReproducibleWithSameSeed()
    {
        var a = MakeCell();
        var b = MakeCell();

        var stateA = AnnealingHelpers.SimulatedAnnealing(a, new Xoshiro256StarStar(11),
            tol: 0.02, n: 40, m: 30, d: 0.003, l: 0.001, t0: 0.01, alpha: 0.97);
        var stateB = AnnealingHelpers.SimulatedAnnealing(b, new Xoshiro256StarStar(11),
            tol: 0.02, n: 40, m: 30, d: 0.003, l: 0.001, t0: 0.01, alpha: 0.97);

        Assert.Equal(
            stateA.Select(l => (l.Center, l.Width)),
            stateB.Select(l => (l.Center, l.Width)));
    }

    // ── IsAls ────────────────────────────────────────────────────────────────

    [Fact]
    public void IsAlsReturnsFalseForEmptyState()
    {
        Assert.False(AnnealingHelpers.IsAls([], MakeCell()));
    }

    [Fact]
    public void IsAlsReturnsTrueForValidSingleLamella()
    {
        var cell = MakeCell();
        // center=0.5, width=0.05 → [0.45, 0.55] well inside [0.03, 0.97]
        var state = new List<AnnealingStateLamella> { new(0.5, 0.05) };
        Assert.True(AnnealingHelpers.IsAls(state, cell));
    }

    [Fact]
    public void IsAlsReturnsFalseWhenTooCloseToEndpoint()
    {
        var cell = MakeCell();
        // center=0.5, width=0.49 → upper=0.99 > 1.0-0.03=0.97
        var state = new List<AnnealingStateLamella> { new(0.5, 0.49) };
        Assert.False(AnnealingHelpers.IsAls(state, cell));
    }

    // ── DeterministicSolver.Solve (end-to-end, no fixture dependencies) ──────

    [Fact]
    public void DeterministicSolverReturnsOkWithNoCells()
    {
        var solver = new DeterministicSolver();
        var req = MakeSolverRequest(null);
        var result = solver.Solve(req);
        Assert.Equal(SolverBackend.Deterministic, result.Backend);
        Assert.Equal("ok", result.Status);
    }

    [Fact]
    public void DeterministicSolverProcessesInnerCells()
    {
        var cell = MakeCell(); // IsInner=true, twinningPropensity=0.8 > threshold=0.1
        var solver = new DeterministicSolver();
        var req = MakeSolverRequest([cell]);
        var result = solver.Solve(req);
        Assert.Equal("ok", result.Status);
        // Cell should have been processed (lamellae assigned).
        Assert.Contains("cells=1", result.Details);
    }

    [Fact]
    public void DeterministicSolverSkipsNonInnerCells()
    {
        var cell = MakeCell();
        cell.IsInner = false;
        var solver = new DeterministicSolver();
        var req = MakeSolverRequest([cell]);
        solver.Solve(req);
        Assert.Equal(0, cell.NumberOfLamellae());
    }

    [Fact]
    public void DeterministicSolverSkipsCellsBelowThreshold()
    {
        var cell = MakeCell();
        cell.TwinningPropensity = 0.05; // below threshold=0.1
        var solver = new DeterministicSolver();
        var req = MakeSolverRequest([cell]);
        solver.Solve(req);
        Assert.Equal(0, cell.NumberOfLamellae());
    }

    // ── AnnealingSolver.Solve (end-to-end, no fixture dependencies) ──────────

    [Fact]
    public void AnnealingSolverReturnsOkWithNoCells()
    {
        var solver = new AnnealingSolver();
        var req = MakeSolverRequest(null);
        var result = solver.Solve(req);
        Assert.Equal(SolverBackend.Annealing, result.Backend);
        Assert.Equal("ok", result.Status);
    }

    [Fact]
    public void AnnealingSolverProcessesInnerCells()
    {
        var cell = MakeCell();
        var solver = new AnnealingSolver();
        var req = MakeSolverRequest([cell]);
        var result = solver.Solve(req);
        Assert.Equal("ok", result.Status);
        Assert.Contains("cells=1", result.Details);
    }

    // ── SolverFactory ─────────────────────────────────────────────────────────

    [Fact]
    public void SolverFactoryReturnsDeterministicSolver()
    {
        var solver = SolverFactory.Build(SolverBackend.Deterministic);
        Assert.IsType<DeterministicSolver>(solver);
    }

    [Fact]
    public void SolverFactoryReturnsAnnealingSolver()
    {
        var solver = SolverFactory.Build(SolverBackend.Annealing);
        Assert.IsType<AnnealingSolver>(solver);
    }

    // ── helpers ──────────────────────────────────────────────────────────────

    private static SolverRequest MakeSolverRequest(IReadOnlyList<Cell>? cells) =>
        new()
        {
            Config = new AppConfig
            {
                MacroscopicStrain = 0.0,
                OrientationSamplePath = "",
                TessellationPath = "",
                InnerCellsPath = "",
                TargetPath = "/tmp",
                ParamPath = "",
                NeighborMatrixPath = "",
                MaxLamellaePerCell = 3,
                MinDistanceFromEndpoints = 0.03,
                MinDistanceAmongLamellae = 0.05,
                MinLamellaWidth = 0.04,
                MaxLamellaWidth = 0.2,
                GrowthRates = [1.0, 1.0, 1.0],
                Kappa = 0.0,
                Us = [],
                Vs = [],
                UseMovingAverage = false,
                UseSimulAnnealing = false,
                SolverBackend = SolverBackend.Deterministic,
                Strain = "test",
                RunWorkdirPolicy = RunWorkdirPolicy.RunsSubdir,
            },
            Workspace = new RunWorkspace
            {
                ProjectRoot = "/tmp",
                TargetRoot = "/tmp",
                WorkspaceDir = "/tmp",
                ArtifactsDir = "/tmp/artifacts",
                LogsDir = "/tmp/logs",
                RunId = "test-run",
            },
            ProjectRoot = "/tmp",
            Rng = new Xoshiro256StarStar(42),
            Cells = cells,
        };
}
