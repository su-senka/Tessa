using Tessa.Infra;
using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.Runner;
using Tessa.Solver;

namespace Tessa.RegressionTests.Support;

// A fixture directory holds the pipeline inputs (tessellation, inner_cells, orientations)
// plus the recorded output of the former Feret tool for them (normals, feret,
// volume_function, *.exact), which NativeFeretTests checks the native library against.
internal sealed class FixtureCase
{
    public string Name { get; }
    public string Directory { get; }

    private FixtureCase(string name)
    {
        Name = name;
        Directory = RepoPaths.Fixture(name);
    }

    public static FixtureCase Tiny { get; } = new("tiny");

    // 125-grain synthetic Laguerre tessellation (jittered 5×5×5 lattice, 27 inner
    // grains, uniformly random orientations). Generated once; see Fixtures/README.md.
    public static FixtureCase Medium { get; } = new("medium");

    public string PathOf(string file) => Path.Combine(Directory, file);

    // The canonical example config; the solver and geometry parameters are what matter
    // here — input paths are taken from the fixture instead.
    public static AppConfig BaseConfig() =>
        ConfigLoader.LoadConfig(Path.Combine(RepoPaths.Root, "examples", "tiny", "config.json"));

    // Exercises non-unit growth rates at both ends (θ₀ ≠ 1, θ_last ≠ 1) so the
    // max-width bound in DeterministicHelpers.Grow is pinned, along with a larger
    // lamella budget and a different macroscopic strain.
    public static AppConfig VariantConfig() => BaseConfig() with
    {
        MacroscopicStrain = 0.1,
        MaxLamellaePerCell = 5,
        MinLamellaWidth = 0.03,
        MaxLamellaWidth = 0.4,
        MinDistanceAmongLamellae = 0.06,
        GrowthRates = [1.3, 0.8, 1.1, 0.9, 1.2],
    };

    // The fixture's inputs, run through the same stages as the pipeline (twinning
    // analysis, voro++ geometry, cell assembly).
    public List<Cell> BuildCells(AppConfig config) =>
        Pipeline.PrepareCells(config, Pipeline.ReadInputs(WithInputs(config)));

    public AppConfig WithInputs(AppConfig config) => config with
    {
        TessellationPath = PathOf("tessellation"),
        InnerCellsPath = PathOf("inner_cells"),
        OrientationSamplePath = PathOf("orientations"),
    };

    public static SolverResult Solve(AppConfig config, IReadOnlyList<Cell> cells, int seed, int maxThreads = 0) =>
        SolverFactory.Build(config.SolverBackend).Solve(new SolverRequest
        {
            Cells = cells,
            Settings = new SolverSettings(config.MaxLamellaePerCell, config.Model.PlacementRules, config.Model.RandomStreams),
            Rng = new Xoshiro256StarStar(seed),
            MaxThreads = maxThreads,
        });

    // Compact per-cell record of everything the model computes (the volume-function
    // samples themselves are already pinned by the Feret fixture).
    public static JsonNode ToSnapshot(IReadOnlyList<Cell> cells)
    {
        var array = new JsonArray();
        foreach (var cell in cells)
        {
            array.Add(new JsonObject
            {
                ["cid"] = cell.Cid,
                ["is_inner"] = cell.IsInner,
                ["a"] = cell.A,
                ["b"] = cell.B,
                ["volume"] = cell.Volume,
                ["volume_fraction"] = cell.VolumeFraction,
                ["twinning_propensity"] = cell.TwinningPropensity,
                ["twinning_threshold"] = cell.TwinningThreshold,
                ["twinning_normal"] = Numbers(cell.TwinningNormal),
                ["lamella_orientation"] = Numbers(cell.LamellaOrientation),
                ["twinning_strain"] = new JsonObject(cell.TwinningStrain
                    .OrderBy(kv => kv.Key, StringComparer.Ordinal)
                    .Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)kv.Value))),
                ["lamellae"] = new JsonArray(cell.Lamellae
                    .Select(l => (JsonNode)new JsonObject
                    {
                        ["center"] = l.Center,
                        ["width"] = l.Width,
                        ["volume"] = l.Volume,
                    })
                    .ToArray()),
            });
        }
        return array;
    }

    private static JsonArray Numbers(IEnumerable<double> values) =>
        new(values.Select(v => (JsonNode)v).ToArray());
}
