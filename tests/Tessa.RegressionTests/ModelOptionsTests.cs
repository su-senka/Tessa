using Tessa.Infra;
using Tessa.Config;
using Tessa.RegressionTests.Support;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.RegressionTests;

// The model options (config "model" section). Each non-default value is pinned by its own
// snapshot and checked to do what it says; with the defaults, the output is the reference
// output (SimulationSnapshotTests).
public class ModelOptionsTests
{
    public static TheoryData<string> Options() => new() { "legacy-cell-volume", "full-precision-geometry", "canonical-normal-sign", "lamella-2.2-variant-order", "lamella-2.2-placement", "per-grain-streams" };

    private static ModelOptions Model(string option) => option switch
    {
        "legacy-cell-volume" => new ModelOptions { ExactCellVolume = false },
        "full-precision-geometry" => new ModelOptions { FullPrecisionGeometry = true },
        "canonical-normal-sign" => new ModelOptions { CanonicalNormalSign = true },
        "lamella-2.2-variant-order" => new ModelOptions { TwinVariantOrder = TwinVariantOrder.Lamella22 },
        "lamella-2.2-placement" => new ModelOptions { PlacementRules = PlacementRules.Lamella22 },
        "per-grain-streams" => new ModelOptions { RandomStreams = RandomStreams.PerGrain },
        _ => throw new ArgumentOutOfRangeException(nameof(option)),
    };

    private static List<Cell> Run(ModelOptions model, int seed = 42,
        SolverBackend backend = SolverBackend.Deterministic, int maxThreads = 0)
    {
        var config = FixtureCase.BaseConfig() with { Model = model, SolverBackend = backend };
        var cells = FixtureCase.Medium.BuildCells(config);
        FixtureCase.Solve(config, cells, seed, maxThreads);
        return cells;
    }

    [Theory]
    [MemberData(nameof(Options))]
    public void OptionOutputMatchesSnapshot(string option)
    {
        Snapshot.Match($"medium-model-{option}-deterministic-seed42", FixtureCase.ToSnapshot(Run(Model(option))));
    }

    [Theory]
    [MemberData(nameof(Options))]
    public void OptionChangesTheOutput(string option)
    {
        var reference = FixtureCase.ToSnapshot(Run(ModelOptions.Default)).ToJsonString();
        var changed = FixtureCase.ToSnapshot(Run(Model(option))).ToJsonString();
        Assert.NotEqual(reference, changed);
    }

    // Per-grain streams make placement parallel; the result must depend only on the seed,
    // not on the number of threads or the order in which grains finish.
    [Theory]
    [InlineData(SolverBackend.Deterministic)]
    [InlineData(SolverBackend.Annealing)]
    public void PerGrainStreamsDoNotDependOnTheThreadCount(SolverBackend backend)
    {
        var model = new ModelOptions { RandomStreams = RandomStreams.PerGrain };
        var serial = FixtureCase.ToSnapshot(Run(model, backend: backend, maxThreads: 1)).ToJsonString();
        foreach (int threads in new[] { 2, 3, 0 })
            Assert.Equal(serial, FixtureCase.ToSnapshot(Run(model, backend: backend, maxThreads: threads)).ToJsonString());
    }

    [Fact]
    public void PerGrainStreamsWithAnnealingMatchSnapshot()
    {
        var model = new ModelOptions { RandomStreams = RandomStreams.PerGrain };
        Snapshot.Match("medium-model-per-grain-streams-annealing-seed42",
            FixtureCase.ToSnapshot(Run(model, backend: SolverBackend.Annealing)));
    }

    // Each grain's stream is fixed by the seed and the grain's index alone.
    [Fact]
    public void PerGrainStreamsGiveEachGrainItsOwnStream()
    {
        var model = new ModelOptions { RandomStreams = RandomStreams.PerGrain };
        var config = FixtureCase.BaseConfig() with { Model = model };
        var all = FixtureCase.Medium.BuildCells(config);
        FixtureCase.Solve(config, all, 42);

        // Solving the same cells again with only one twinning grain left changes nothing for it.
        var again = FixtureCase.Medium.BuildCells(config);
        var keep = all.First(c => c.Lamellae.Count > 0).Cid;
        foreach (var cell in again.Where(c => c.Cid != keep))
            cell.IsInner = false;
        FixtureCase.Solve(config, again, 42);

        Assert.Equal(all.Single(c => c.Cid == keep).Lamellae, again.Single(c => c.Cid == keep).Lamellae);
    }

    [Fact]
    public void ExactCellVolumeUsesAllSamplesAndTheExactVolume()
    {
        var config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig());
        var inputs = Runner.Pipeline.ReadInputs(config);
        var exact = FeretGeometry.Compute(
            inputs.Generators, inputs.Radii,
            Runner.Pipeline.AnalyzeTwinning(config, inputs).Normals).RoundedToLegacyPrecision();

        var cells = Run(new ModelOptions { ExactCellVolume = true });

        for (int i = 0; i < cells.Count; i++)
        {
            Assert.Equal(FeretGeometry.DefaultSamples + 1, cells[i].VolumeFunction.Count);
            Assert.Equal(exact.CellVolumes[i], cells[i].Volume);
            // The last sample cuts above the whole cell, so it is the cell volume too.
            Assert.Equal(cells[i].Volume, cells[i].VolumeFunction[^1], 4);
        }
    }

    [Fact]
    public void FullPrecisionGeometryKeepsUnroundedFeretIntervals()
    {
        var cells = Run(new ModelOptions { FullPrecisionGeometry = true });
        Assert.Contains(cells, c => LegacyText.Round(c.A) != c.A);
        // …that differ from the reference values only beyond the 6th significant digit.
        Assert.All(cells, c => Assert.True(Math.Abs(LegacyText.Round(c.A) - c.A) <= 5e-6 * Math.Abs(c.A)));
    }

    [Fact]
    public void CanonicalNormalSignOnlyFlipsNormals()
    {
        var reference = Run(ModelOptions.Default);
        var canonical = Run(new ModelOptions { CanonicalNormalSign = true });

        for (int i = 0; i < reference.Count; i++)
        {
            var n = canonical[i].TwinningNormal;
            Assert.True(n.First(c => c != 0) > 0, $"cell {i + 1}: first non-zero component must be positive");
            double sign = n[0] == reference[i].TwinningNormal[0] ? 1 : -1;
            Assert.Equal(reference[i].TwinningNormal.Select(c => sign * c), n);

            // Schmid factor, volume fraction and strain do not depend on the sign.
            Assert.Equal(reference[i].TwinningPropensity, canonical[i].TwinningPropensity);
            Assert.Equal(reference[i].VolumeFraction, canonical[i].VolumeFraction);
            Assert.Equal(reference[i].TwinningStrain, canonical[i].TwinningStrain);
        }
    }

    // With canonical signs, the C# and Python normals of the parity run agree for every
    // cell, including the two (3 and 5) whose signs differ by default.
    [Fact]
    public void CanonicalSignResolvesTheLegacySignFlips()
    {
        var python = System.Text.Json.Nodes.JsonNode.Parse(
            File.ReadAllText(RepoPaths.Fixture("parity", "python_seed42_tiny.json")))!.AsArray();
        var config = FixtureCase.BaseConfig() with { Model = new ModelOptions { CanonicalNormalSign = true } };
        var cells = FixtureCase.Tiny.BuildCells(config);

        for (int i = 0; i < cells.Count; i++)
        {
            var pyNormal = python[i]!["twinning_normal"]!.AsArray().Select(v => v!.GetValue<double>()).ToArray();
            var canonicalPython = Crystallography.TwinningService.CanonicalSign(pyNormal);
            for (int k = 0; k < 3; k++)
                Assert.True(Snapshot.NumbersMatch(canonicalPython[k], cells[i].TwinningNormal[k], 1e-12),
                    $"cell {i + 1} component {k}");
        }
    }

    [Fact]
    public void Lamella22RulesPlaceNoOutOfToleranceFallback()
    {
        var values = Enumerable.Range(0, 1000).Select(i => i < 500 ? 0.0 : 1.0).ToArray();
        var cell = new Cell(
            cid: 1, generator: [0.5, 0.5, 0.5], radius: 0.1, a: 0.0, b: 1.0,
            volumeFraction: 0.5, twinningNormal: [0, 0, 1], twinningPropensity: 1.0,
            volumeFunction: values)
        {
            MinDistanceFromEndpoints = 0.1,
            MinLamellaWidth = 0.1,
            MinDistanceAmongLamellae = 0.5,
            MaxLamellaWidth = 0.3,
            GrowthRates = [1.0, 1.0, 1.0],
            IsInner = true,
        };

        // Same setup as LegacyDivergenceTests.D3: Tessa rules keep one lamella here.
        var lamellae = DeterministicHelpers.Grow(
            cell, new Xoshiro256StarStar(3), maxAttempts: 5, maxLamellae: 3,
            maxFeret: 1e-9, solutionTolerance: 0.05, fixedNumPoints: true,
            rules: PlacementRules.Lamella22);

        Assert.Empty(lamellae);
    }
}
