using Tessa.Config;
using Tessa.RegressionTests.Support;

namespace Tessa.RegressionTests;

// Pins the complete per-grain output of the model — twinning analysis, thresholds and
// lamella placement — for both solver backends across several seeds and parameter sets.
// These snapshots are the reference behaviour for the rework: any refactor must leave
// them unchanged, and any intended change in results must update them explicitly.
public class SimulationSnapshotTests
{
    public static TheoryData<string, string, string, int> Cases()
    {
        var data = new TheoryData<string, string, string, int>();
        foreach (var backend in new[] { "deterministic", "annealing" })
        {
            foreach (var seed in new[] { 1, 7, 42, 2024 })
                data.Add("tiny", "base", backend, seed);
            foreach (var seed in new[] { 7, 42 })
            {
                data.Add("tiny", "variant", backend, seed);
                data.Add("medium", "base", backend, seed);
                data.Add("medium", "variant", backend, seed);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void OutputMatchesSnapshot(string fixture, string parameters, string backend, int seed)
    {
        var fixtureCase = fixture == "tiny" ? FixtureCase.Tiny : FixtureCase.Medium;
        var config = (parameters == "base" ? FixtureCase.BaseConfig() : FixtureCase.VariantConfig()) with
        {
            SolverBackend = backend == "annealing" ? SolverBackend.Annealing : SolverBackend.Deterministic,
        };

        var cells = fixtureCase.BuildCells(config);
        var result = FixtureCase.Solve(config, cells, seed);

        Assert.Equal("ok", result.Status);
        Snapshot.Match($"{fixture}-{parameters}-{backend}-seed{seed}", FixtureCase.ToSnapshot(cells));
    }

    [Fact]
    public void SameSeedIsBitForBitReproducible()
    {
        var config = FixtureCase.BaseConfig();

        var first = FixtureCase.Medium.BuildCells(config);
        FixtureCase.Solve(config, first, seed: 99);
        var second = FixtureCase.Medium.BuildCells(config);
        FixtureCase.Solve(config, second, seed: 99);

        Snapshot.AssertEquivalent(
            FixtureCase.ToSnapshot(first), FixtureCase.ToSnapshot(second), tolerance: 0, path: "$");
    }
}
