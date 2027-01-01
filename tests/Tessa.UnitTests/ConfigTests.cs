using Tessa.Config;
using Xunit;

namespace Tessa.UnitTests;

public class ConfigTests
{
    // Walks up from the test binary to find the solution root (the directory
    // containing Tessa.slnx), mirroring the Python test's PROJECT_ROOT lookup.
    private static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Tessa.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Cannot locate solution root");
    }

    private static string TinyConfigPath() =>
        Path.Combine(SolutionRoot(), "examples", "tiny", "config.json");

    // Mirror of test_tiny_config_loads
    [Fact]
    public void TinyConfigLoads()
    {
        var cfg = ConfigLoader.LoadConfig(TinyConfigPath());
        Assert.True(cfg.MaxLamellaePerCell > 0);
        Assert.True(cfg.SolverBackend is SolverBackend.Deterministic or SolverBackend.Annealing);
    }

    // Mirror of test_invalid_solver_backend_fails
    [Fact]
    public void InvalidSolverBackendFails()
    {
        var json = """
            {
              "macroscopic_strain": 0.2,
              "orientation_sample_path": "./x",
              "tessellation_path": "./x",
              "inner_cells_path": "./x",
              "neighbor_matrix_path": "./x",
              "max_lamellae_per_cell": 3,
              "min_distance_from_endpoints": 0.025,
              "min_distance_among_lamellae": 0.1,
              "min_lamella_width": 0.05,
              "max_lamella_width": 0.5,
              "growth_rates": [1.0, 1.0, 1.0],
              "kappa": 0,
              "us": [0,0,1],
              "vs": [1,1,1],
              "use_moving_average": false,
              "solver_backend": "invalid"
            }
            """;
        using var tmp = new TempConfigFile(json);
        Assert.Throws<ConfigException>(() => ConfigLoader.LoadConfig(tmp.Path));
    }

    [Fact]
    public void MissingRequiredFieldFails()
    {
        var json = """{ "macroscopic_strain": 0.2 }""";
        using var tmp = new TempConfigFile(json);
        var ex = Assert.Throws<ConfigException>(() => ConfigLoader.LoadConfig(tmp.Path));
        Assert.Contains("Missing required keys", ex.Message);
    }

    [Fact]
    public void NonJsonExtensionRejected()
    {
        var ex = Assert.Throws<ConfigException>(() => ConfigLoader.LoadConfig("config.yaml"));
        Assert.Contains(".yaml", ex.Message);
    }

    [Fact]
    public void UnknownKeyFails()
    {
        var json = """
            {
              "macroscopic_strain": 0.2,
              "unknown_key": "surprise"
            }
            """;
        using var tmp = new TempConfigFile(json);
        var ex = Assert.Throws<ConfigException>(() => ConfigLoader.LoadConfig(tmp.Path));
        Assert.Contains("Unknown config keys", ex.Message);
    }

    [Fact]
    public void UseSimulAnnealingIsAcceptedWithDeprecationNotice()
    {
        var json = ValidJsonWith(extras: """
            , "use_simul_annealing": true
            """);
        using var tmp = new TempConfigFile(json);
        var cfg = ConfigLoader.LoadConfig(tmp.Path);
        Assert.Single(cfg.DeprecationNotices);
        Assert.Contains("use_simul_annealing", cfg.DeprecationNotices[0]);
    }

    [Fact]
    public void UseSimulAnnealingSelectsBackendWhenSolverBackendAbsent()
    {
        var cfg = TinyConfigMinimal();
        cfg.Remove("solver_backend");
        cfg["use_simul_annealing"] = System.Text.Json.JsonSerializer.SerializeToElement(false);
        Assert.Equal(SolverBackend.Deterministic, ConfigLoader.FromMapping(cfg, TinyDir()).SolverBackend);
    }

    [Fact]
    public void AnnealingIsDefaultWhenNoBackendKeyIsGiven()
    {
        // Inherited default: use_simul_annealing defaults to true.
        var cfg = TinyConfigMinimal();
        cfg.Remove("solver_backend");
        cfg.Remove("use_simul_annealing");
        Assert.Equal(SolverBackend.Annealing, ConfigLoader.FromMapping(cfg, TinyDir()).SolverBackend);
    }

    [Fact]
    public void GrowthRatesShorterThanMaxLamellaeFails()
    {
        var cfg = TinyConfigMinimal();
        cfg["max_lamellae_per_cell"] = System.Text.Json.JsonSerializer.SerializeToElement(6);
        var ex = Assert.Throws<ConfigValidationException>(
            () => ConfigLoader.FromMapping(cfg, SolutionRoot()));
        Assert.Contains("growth_rates: needs at least max_lamellae_per_cell (6) values, got 5", ex.Errors);
    }

    [Fact]
    public void SolverBackendOverrideApplied()
    {
        var cfg = ConfigLoader.LoadConfig(TinyConfigPath(),
            overrides: new ConfigOverrides { SolverBackend = SolverBackend.Annealing });
        Assert.Equal(SolverBackend.Annealing, cfg.SolverBackend);
    }

    [Fact]
    public void SeedOverrideApplied()
    {
        var cfg = ConfigLoader.LoadConfig(TinyConfigPath(),
            overrides: new ConfigOverrides { Seed = 42 });
        Assert.Equal(42, cfg.Seed);
    }

    [Fact]
    public void NegativeSeedFails()
    {
        var cfg = TinyConfigMinimal();
        cfg["seed"] = System.Text.Json.JsonSerializer.SerializeToElement(-1);
        var ex = Assert.Throws<ConfigValidationException>(
            () => ConfigLoader.FromMapping(cfg, SolutionRoot()));
        Assert.Contains("seed: must be >= 0", ex.Errors);
    }

    [Fact]
    public void MaxLamellaWidthLessThanMinFails()
    {
        var cfg = TinyConfigMinimal();
        cfg["min_lamella_width"] = System.Text.Json.JsonSerializer.SerializeToElement(0.5);
        cfg["max_lamella_width"] = System.Text.Json.JsonSerializer.SerializeToElement(0.1);
        var ex = Assert.Throws<ConfigValidationException>(
            () => ConfigLoader.FromMapping(cfg, SolutionRoot()));
        Assert.Contains("max_lamella_width: must be >= min_lamella_width", ex.Errors);
    }

    [Fact]
    public void BoolRejectedForIntField()
    {
        var cfg = TinyConfigMinimal();
        cfg["max_lamellae_per_cell"] = System.Text.Json.JsonSerializer.SerializeToElement(true);
        var ex = Assert.Throws<ConfigValidationException>(
            () => ConfigLoader.FromMapping(cfg, SolutionRoot()));
        Assert.Contains("max_lamellae_per_cell: expected integer, got bool", ex.Errors);
    }

    // ---- model options ----

    [Fact]
    public void ModelDefaultsToReferenceModel()
    {
        var cfg = ConfigLoader.LoadConfig(TinyConfigPath());
        Assert.True(cfg.Model.IsReferenceModel);
    }

    [Fact]
    public void CriticalPropensitiesDefaultToTheOriginalCode()
    {
        var cfg = ConfigLoader.FromMapping(TinyConfigMinimal(), TinyDir());
        Assert.Equal(0.4, cfg.CriticalPropensitySmallestCell);
        Assert.Equal(0.2, cfg.CriticalPropensityLargestCell);
    }

    [Fact]
    public void CriticalPropensitiesAreParsedAndWritten()
    {
        var cfg = TinyConfigMinimal();
        cfg["critical_propensity_smallest_cell"] = System.Text.Json.JsonSerializer.SerializeToElement(0.2);
        cfg["critical_propensity_largest_cell"] = System.Text.Json.JsonSerializer.SerializeToElement(0.4);
        var config = ConfigLoader.FromMapping(cfg, TinyDir());
        Assert.Equal(0.2, config.CriticalPropensitySmallestCell);
        Assert.Equal(0.4, config.CriticalPropensityLargestCell);

        var json = ConfigWriter.ToJson(config);
        Assert.Equal(0.2, json["critical_propensity_smallest_cell"]!.GetValue<double>());
        Assert.Equal(0.4, json["critical_propensity_largest_cell"]!.GetValue<double>());
    }

    [Theory]
    [InlineData("critical_propensity_smallest_cell", 0.0)]
    [InlineData("critical_propensity_largest_cell", 1.0)]
    public void CriticalPropensityOutsideZeroOneFails(string key, double value)
    {
        var cfg = TinyConfigMinimal();
        cfg[key] = System.Text.Json.JsonSerializer.SerializeToElement(value);
        var ex = Assert.Throws<ConfigValidationException>(() => ConfigLoader.FromMapping(cfg, TinyDir()));
        Assert.Contains($"{key}: must be > 0 and < 1", ex.Errors);
    }

    [Fact]
    public void NeperRegularizationIsOffByDefault()
    {
        Assert.False(ConfigLoader.FromMapping(TinyConfigMinimal(), TinyDir()).Model.NeperRegularization);
        Assert.False(ModelOptions.Default.NeperRegularization);
    }

    [Fact]
    public void PaperModelIsTheDefault()
    {
        var model = ConfigLoader.FromMapping(TinyConfigMinimal(), TinyDir()).Model;
        Assert.True(model.ExactCellVolume);
        Assert.Equal(ThresholdCells.Inner, model.ThresholdCells);
        Assert.True(model.IsReferenceModel);
    }

    [Fact]
    public void ModelOptionsAreParsed()
    {
        var cfg = TinyConfigMinimal();
        cfg["model"] = System.Text.Json.JsonElement.Parse("""
            { "exact_cell_volume": false, "full_precision_geometry": true,
              "canonical_normal_sign": true, "twin_variant_order": "lamella-2.2", "placement_rules": "lamella-2.2",
              "threshold_cells": "all", "random_streams": "per-grain", "consistent_neper_export": true,
              "neper_regularization": true }
            """);
        var model = ConfigLoader.FromMapping(cfg, TinyDir()).Model;
        Assert.False(model.ExactCellVolume);
        Assert.True(model.FullPrecisionGeometry);
        Assert.True(model.CanonicalNormalSign);
        Assert.Equal(TwinVariantOrder.Lamella22, model.TwinVariantOrder);
        Assert.Equal(PlacementRules.Lamella22, model.PlacementRules);
        Assert.Equal(ThresholdCells.All, model.ThresholdCells);
        Assert.Equal(RandomStreams.PerGrain, model.RandomStreams);
        Assert.True(model.ConsistentNeperExport);
        Assert.True(model.NeperRegularization);
        Assert.False(model.IsReferenceModel);
    }

    // The min-TSED search is off by default, changes the results when on, and must be a
    // whole number >= 0.
    [Fact]
    public void MismatchSearchSweepsAreParsed()
    {
        Assert.Equal(0, ConfigLoader.FromMapping(TinyConfigMinimal(), TinyDir()).Model.MismatchSearchSweeps);
        var cfg = TinyConfigMinimal();
        cfg["model"] = System.Text.Json.JsonElement.Parse("""{ "mismatch_search_sweeps": 20 }""");
        var model = ConfigLoader.FromMapping(cfg, TinyDir()).Model;
        Assert.Equal(20, model.MismatchSearchSweeps);
        Assert.False(model.IsReferenceModel);
        Assert.Equal(20, ConfigWriter.ModelToJson(model)["mismatch_search_sweeps"]!.GetValue<int>());

        foreach (var bad in new[] { "-1", "2.5", "\"10\"" })
        {
            cfg["model"] = System.Text.Json.JsonElement.Parse("{ \"mismatch_search_sweeps\": " + bad + " }");
            var ex = Assert.Throws<ConfigValidationException>(() => ConfigLoader.FromMapping(cfg, TinyDir()));
            Assert.Contains("model.mismatch_search_sweeps: expected a whole number >= 0", ex.Errors);
        }
    }

    [Fact]
    public void MismatchFluctuationScaleIsParsed()
    {
        Assert.Equal(0, ConfigLoader.FromMapping(TinyConfigMinimal(), TinyDir()).Model.MismatchFluctuationScale);
        var cfg = TinyConfigMinimal();
        cfg["model"] = System.Text.Json.JsonElement.Parse("""{ "mismatch_fluctuation_scale": 0.039 }""");
        var model = ConfigLoader.FromMapping(cfg, TinyDir()).Model;
        Assert.Equal(0.039, model.MismatchFluctuationScale);
        Assert.True(model.IsReferenceModel); // no effect without a search
        Assert.Equal(0.039, ConfigWriter.ModelToJson(model)["mismatch_fluctuation_scale"]!.GetValue<double>());

        foreach (var bad in new[] { "-0.1", "\"0.1\"" })
        {
            cfg["model"] = System.Text.Json.JsonElement.Parse("{ \"mismatch_fluctuation_scale\": " + bad + " }");
            var ex = Assert.Throws<ConfigValidationException>(() => ConfigLoader.FromMapping(cfg, TinyDir()));
            Assert.Contains("model.mismatch_fluctuation_scale: expected a number >= 0", ex.Errors);
        }
    }

    [Fact]
    public void MismatchCubeFacesIsParsed()
    {
        Assert.Equal(MismatchCubeFaces.Free, ConfigLoader.FromMapping(TinyConfigMinimal(), TinyDir()).Model.MismatchCubeFaces);
        var cfg = TinyConfigMinimal();
        foreach (var (text, value) in new[] { ("free", MismatchCubeFaces.Free), ("periodic", MismatchCubeFaces.Periodic),
                     ("frozen", MismatchCubeFaces.Frozen), ("keep-in-cube", MismatchCubeFaces.KeepInCube) })
        {
            cfg["model"] = System.Text.Json.JsonElement.Parse($$"""{ "mismatch_cube_faces": "{{text}}" }""");
            var model = ConfigLoader.FromMapping(cfg, TinyDir()).Model;
            Assert.Equal(value, model.MismatchCubeFaces);
            Assert.True(model.IsReferenceModel); // no effect without a search
            Assert.Equal(text, ConfigWriter.ModelToJson(model)["mismatch_cube_faces"]!.GetValue<string>());
        }
        cfg["model"] = System.Text.Json.JsonElement.Parse("""{ "mismatch_cube_faces": "walls" }""");
        var ex = Assert.Throws<ConfigValidationException>(() => ConfigLoader.FromMapping(cfg, TinyDir()));
        Assert.Contains("model.mismatch_cube_faces: expected one of free, periodic, frozen, keep-in-cube", ex.Errors);
    }

    [Fact]
    public void NeighbourCouplingKindsAreParsed()
    {
        var cfg = TinyConfigMinimal();
        foreach (var (text, value) in new[] { ("none", NeighbourCouplingKind.None), ("positions", NeighbourCouplingKind.Positions),
                     ("variants", NeighbourCouplingKind.Variants), ("continuation", NeighbourCouplingKind.Continuation) })
        {
            cfg["model"] = System.Text.Json.JsonElement.Parse($$"""{ "neighbour_coupling": "{{text}}" }""");
            var model = ConfigLoader.FromMapping(cfg, TinyDir()).Model;
            Assert.Equal(value, model.NeighbourCoupling);
            Assert.Equal(text, ConfigWriter.ModelToJson(model)["neighbour_coupling"]!.GetValue<string>());
        }
        cfg["model"] = System.Text.Json.JsonElement.Parse("""{ "neighbour_coupling": "both" }""");
        var ex = Assert.Throws<ConfigValidationException>(() => ConfigLoader.FromMapping(cfg, TinyDir()));
        Assert.Contains("model.neighbour_coupling: expected one of none, positions, variants, continuation", ex.Errors);
    }

    [Fact]
    public void LamellaWidthExponentIsParsed()
    {
        var cfg = TinyConfigMinimal();
        Assert.Equal(1, ConfigLoader.FromMapping(cfg, TinyDir()).Model.LamellaWidthExponent);
        cfg["model"] = System.Text.Json.JsonElement.Parse("""{ "lamella_width_exponent": 0.5 }""");
        var model = ConfigLoader.FromMapping(cfg, TinyDir()).Model;
        Assert.Equal(0.5, model.LamellaWidthExponent);
        Assert.False(model.IsReferenceModel);
        Assert.Equal(0.5, ConfigWriter.ModelToJson(model)["lamella_width_exponent"]!.GetValue<double>());
        foreach (var bad in new[] { "0", "-1", "3", "\"half\"" })
        {
            cfg["model"] = System.Text.Json.JsonElement.Parse($$"""{ "lamella_width_exponent": {{bad}} }""");
            var ex = Assert.Throws<ConfigValidationException>(() => ConfigLoader.FromMapping(cfg, TinyDir()));
            Assert.Contains("model.lamella_width_exponent: expected a number in (0, 2]", ex.Errors);
        }
    }

    // The Neper export option doesn't change the simulation results.
    [Fact]
    public void ConsistentNeperExportKeepsTheReferenceModel()
    {
        Assert.True(new ModelOptions { ConsistentNeperExport = true }.IsReferenceModel);
        Assert.True(new ModelOptions { NeperRegularization = true }.IsReferenceModel);
        Assert.False(new ModelOptions { ConsistentNeperExport = true, CanonicalNormalSign = true }.IsReferenceModel);
        Assert.False(new ModelOptions { TwinVariantOrder = TwinVariantOrder.Lamella22 }.IsReferenceModel);
        Assert.False(new ModelOptions { ThresholdCells = ThresholdCells.All }.IsReferenceModel);
    }

    [Theory]
    [InlineData("""{ "exact_volume": true }""", "model: unknown keys: exact_volume")]
    [InlineData("""{ "exact_cell_volume": 1 }""", "model.exact_cell_volume: expected bool, got number")]
    [InlineData("""{ "placement_rules": "python" }""", "model.placement_rules: expected one of tessa, lamella-2.2")]
    [InlineData("""{ "twin_variant_order": "crystals" }""", "model.twin_variant_order: expected one of tessa, lamella-2.2")]
    [InlineData("""{ "threshold_cells": "boundary" }""", "model.threshold_cells: expected one of inner, all")]
    [InlineData("""{ "random_streams": "parallel" }""", "model.random_streams: expected one of shared, per-grain")]
    [InlineData("""[]""", "model: expected an object")]
    public void InvalidModelOptionsFail(string modelJson, string expectedError)
    {
        var cfg = TinyConfigMinimal();
        cfg["model"] = System.Text.Json.JsonElement.Parse(modelJson);
        var ex = Assert.Throws<ConfigValidationException>(() => ConfigLoader.FromMapping(cfg, TinyDir()));
        Assert.Contains(expectedError, ex.Errors);
    }

    // ---- config writer ----

    [Fact]
    public void WrittenConfigLoadsBackIdentically()
    {
        var original = ConfigLoader.LoadConfig(TinyConfigPath()) with
        {
            Seed = 123,
            RunId = "again",
            Model = new ModelOptions
            {
                CanonicalNormalSign = true, TwinVariantOrder = TwinVariantOrder.Lamella22,
                PlacementRules = PlacementRules.Lamella22, RandomStreams = RandomStreams.PerGrain,
            },
        };
        using var tmp = new TempConfigFile(ConfigWriter.ToJson(original).ToJsonString());
        var reloaded = ConfigLoader.LoadConfig(tmp.Path);

        Assert.Equal(original.Model, reloaded.Model);
        Assert.Equal(original.GrowthRates, reloaded.GrowthRates);
        Assert.Equal(original.Us, reloaded.Us);
        Assert.Equal(original.Vs, reloaded.Vs);
        Assert.Equal(
            original with { GrowthRates = [], Us = [], Vs = [], DeprecationNotices = [] },
            reloaded with { GrowthRates = [], Us = [], Vs = [], DeprecationNotices = [] });
    }

    // ---- helpers ----

    private static string TinyDir() => Path.Combine(SolutionRoot(), "examples", "tiny");

    // Returns the tiny config's raw dictionary so individual tests can mutate it.
    private static Dictionary<string, System.Text.Json.JsonElement> TinyConfigMinimal()
    {
        var json = File.ReadAllText(TinyConfigPath());
        var doc = System.Text.Json.JsonDocument.Parse(json);
        return doc.RootElement.EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    private static string ValidJsonWith(string extras)
    {
        // Build a minimal valid JSON that has all required fields pointing to
        // existing paths in the solution, plus any caller-supplied extra fields.
        var root = SolutionRoot().Replace("\\", "/");
        return $$"""
            {
              "macroscopic_strain": 0.2,
              "orientation_sample_path": "{{root}}/examples/tiny/inputs/orientations",
              "tessellation_path": "{{root}}/examples/tiny/inputs/tessellation",
              "inner_cells_path": "{{root}}/examples/tiny/inputs/inner_cells",
              "neighbor_matrix_path": "{{root}}/examples/tiny/inputs/M",
              "max_lamellae_per_cell": 3,
              "min_distance_from_endpoints": 0.025,
              "min_distance_among_lamellae": 0.1,
              "min_lamella_width": 0.05,
              "max_lamella_width": 0.5,
              "growth_rates": [1.0, 1.0, 1.0],
              "kappa": 0,
              "us": [0,0,1],
              "vs": [1,1,1],
              "use_moving_average": false,
              "param_path": "{{root}}/assets/NiTi"
              {{extras}}
            }
            """;
    }

    private sealed class TempConfigFile : IDisposable
    {
        public string Path { get; }
        public TempConfigFile(string json)
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), System.IO.Path.GetRandomFileName() + ".json");
            File.WriteAllText(Path, json, System.Text.Encoding.UTF8);
        }
        public void Dispose() => File.Delete(Path);
    }
}
