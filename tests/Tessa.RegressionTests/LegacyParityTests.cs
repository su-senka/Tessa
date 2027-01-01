using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.RegressionTests.Support;

namespace Tessa.RegressionTests;

// Documents how far the C# port agrees with the original Python code (Lamella-2.2_,
// run with the shared xoshiro256** RNG, seed 42, tiny example). The C# side runs with the
// options that restore the original model (OriginalCode); the defaults follow the paper.
//
// Known, explained divergences (the twin variant order; see docs/03-model-options.md):
//   * Cells 3 and 5: Tessa lists the B2 symmetry operations in another order than the
//     `crystals` package the Python used, so their twinning normal is negated and the Feret
//     interval [a, b] becomes [-b, -a]. model.twin_variant_order = "lamella-2.2" removes it.
//   * Because cell volume is the volume-function sample at 99 % of the Feret interval
//     (not the full cell), the negated normal changes the volume of cells 3 and 5 in the
//     5th significant digit, which shifts every cell's Hall-Petch threshold by ~1e-5.
// Everything else — volume fractions, Schmid factors, strains and lamellae — agrees.
public class LegacyParityTests
{
    private static readonly HashSet<int> SignFlippedCells = [3, 5];

    // The options that give the original code's model (the Tessa defaults follow the paper).
    private static readonly ModelOptions OriginalCode = new()
    {
        ExactCellVolume = false,
        PlacementRules = PlacementRules.Lamella22,
        ThresholdCells = ThresholdCells.All,
    };

    private static JsonArray Load(string name) =>
        JsonNode.Parse(File.ReadAllText(RepoPaths.Fixture("parity", name)))!.AsArray();

    private static JsonArray Run(ModelOptions model)
    {
        var config = FixtureCase.BaseConfig() with { Model = model };
        var cells = FixtureCase.Tiny.BuildCells(config);
        FixtureCase.Solve(config, cells, seed: 42);
        return FixtureCase.ToSnapshot(cells).AsArray();
    }

    [Fact]
    public void CSharpAgreesWithLegacyPythonUpToKnownDivergences()
    {
        var python = Load("python_seed42_tiny.json");
        var csharp = Run(OriginalCode);
        Assert.Equal(python.Count, csharp.Count);

        for (int i = 0; i < python.Count; i++)
        {
            var py = python[i]!;
            var cs = csharp[i]!;
            int cid = py["cid"]!.GetValue<int>();
            Assert.Equal(cid, cs["cid"]!.GetValue<int>());
            string at = $"cell {cid}";

            Assert.Equal(py["is_inner"]!.GetValue<bool>(), cs["is_inner"]!.GetValue<bool>());
            Snapshot.AssertEquivalent(py["volume_fraction"], cs["volume_fraction"], 1e-12, $"{at}.volume_fraction");
            Snapshot.AssertEquivalent(py["twinning_propensity"], cs["twinning_propensity"], 1e-12, $"{at}.twinning_propensity");
            Snapshot.AssertEquivalent(py["twinning_strain"], cs["twinning_strain"], 1e-12, $"{at}.twinning_strain");
            Snapshot.AssertEquivalent(py["lamellae"], cs["lamellae"], 1e-12, $"{at}.lamellae");

            double sign = SignFlippedCells.Contains(cid) ? -1.0 : 1.0;
            var pyNormal = py["twinning_normal"]!.AsArray().Select(n => sign * n!.GetValue<double>()).ToArray();
            var csNormal = cs["twinning_normal"]!.AsArray().Select(n => n!.GetValue<double>()).ToArray();
            for (int k = 0; k < 3; k++)
                Assert.True(Snapshot.NumbersMatch(pyNormal[k], csNormal[k], 1e-12), $"{at}.twinning_normal[{k}]");

            double pyA = py["a"]!.GetValue<double>(), pyB = py["b"]!.GetValue<double>();
            double csA = cs["a"]!.GetValue<double>(), csB = cs["b"]!.GetValue<double>();
            Assert.Equal(sign > 0 ? pyA : -pyB, csA);
            Assert.Equal(sign > 0 ? pyB : -pyA, csB);

            double pyVolume = py["volume"]!.GetValue<double>(), csVolume = cs["volume"]!.GetValue<double>();
            if (sign > 0)
                Assert.Equal(pyVolume, csVolume);
            else
                Assert.True(Math.Abs(pyVolume - csVolume) <= 1e-4 * pyVolume, $"{at}.volume");

            Assert.True(
                Math.Abs(py["twinning_threshold"]!.GetValue<double>() - cs["twinning_threshold"]!.GetValue<double>()) <= 1e-5,
                $"{at}.twinning_threshold");
        }
    }

    // With the original variant order there are no divergences left: every field of every
    // cell agrees with the Python run, including cells 3 and 5.
    [Fact]
    public void OriginalVariantOrderAgreesWithLegacyPythonEverywhere()
    {
        var python = Load("python_seed42_tiny.json");
        var csharp = Run(OriginalCode with { TwinVariantOrder = TwinVariantOrder.Lamella22 });
        Assert.Equal(python.Count, csharp.Count);

        for (int i = 0; i < python.Count; i++)
        {
            var py = python[i]!;
            var cs = csharp[i]!;
            string at = $"cell {py["cid"]}";
            Assert.Equal(py["cid"]!.GetValue<int>(), cs["cid"]!.GetValue<int>());
            Assert.Equal(py["is_inner"]!.GetValue<bool>(), cs["is_inner"]!.GetValue<bool>());
            foreach (var key in new[] { "a", "b", "volume" })
                Assert.Equal(py[key]!.GetValue<double>(), cs[key]!.GetValue<double>());
            foreach (var key in new[]
                     {
                         "volume_fraction", "twinning_propensity", "twinning_threshold", "twinning_normal",
                         "twinning_strain", "lamellae",
                     })
                Snapshot.AssertEquivalent(py[key], cs[key], 1e-12, $"{at}.{key}");
        }
    }
}
