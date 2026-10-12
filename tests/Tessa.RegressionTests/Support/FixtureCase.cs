using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.Crystallography;
using Tessa.Infra;
using Tessa.Runner;
using Tessa.Solver;

namespace Tessa.RegressionTests.Support;

// A fixture directory holds the pipeline inputs (tessellation, inner_cells, orientations)
// plus the captured output of the Feret C++ tool for those inputs (normals, feret,
// volume_function). The Feret output depends only on the tessellation and the twinning
// normals, which depend only on the orientations — so it is valid for every seed,
// strain, and solver setting, and lets these tests run without the native binary.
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

    public List<Cell> BuildCells(AppConfig config)
    {
        var (generators, radii) = Pipeline.ReadTessellation(PathOf("tessellation"));
        var innerCells = Pipeline.ReadInnerCells(PathOf("inner_cells"));
        var orientations = Pipeline.ReadOrientation(PathOf("orientations"));
        var twinning = TwinningService.GenerateTwinParameters(
            config.MacroscopicStrain, orientations, config.Strain);
        var (a, b) = Pipeline.ReadFeret(PathOf("feret"));
        var volumeFunctions = Pipeline.ReadVolumeFunction(PathOf("volume_function"), generators.Count);

        return Pipeline.BuildCells(
            config, generators, radii, innerCells, orientations, twinning, a, b, volumeFunctions);
    }

    public static SolverResult Solve(AppConfig config, IReadOnlyList<Cell> cells, int seed)
    {
        var solver = SolverFactory.Build(config.SolverBackend);
        return solver.Solve(new SolverRequest
        {
            Config = config,
            Workspace = new RunWorkspace
            {
                ProjectRoot = RepoPaths.Root,
                TargetRoot = "",
                WorkspaceDir = "",
                ArtifactsDir = "",
                LogsDir = "",
                RunId = "regression",
            },
            ProjectRoot = RepoPaths.Root,
            Rng = new Xoshiro256StarStar(seed),
            Cells = cells,
        });
    }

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
