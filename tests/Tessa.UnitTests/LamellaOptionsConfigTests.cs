using System.Text.Json;
using Tessa.Config;
using Xunit;

namespace Tessa.UnitTests;

// The "lamellae" group of the model section (LamellaOptions): parsing, validation, the
// reference model and the round trip through the run manifest's config.
public class LamellaOptionsConfigTests
{
    private static string Root()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Tessa.slnx")))
            dir = dir.Parent;
        return dir!.FullName;
    }

    private static string TinyDir() => Path.Combine(Root(), "examples", "tiny");

    private static Dictionary<string, JsonElement> Tiny(string? lamellae = null, string backend = "deterministic")
    {
        var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TinyDir(), "config.json")));
        var cfg = doc.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
        cfg["solver_backend"] = JsonSerializer.SerializeToElement(backend);
        if (lamellae is not null)
            cfg["model"] = JsonElement.Parse($$"""{ "lamellae": {{lamellae}} }""");
        return cfg;
    }

    private static AppConfig Load(string lamellae, string backend = "deterministic") =>
        ConfigLoader.FromMapping(Tiny(lamellae, backend), TinyDir());

    private static List<string> Errors(string lamellae, string backend = "deterministic") =>
        Assert.Throws<ConfigValidationException>(() => Load(lamellae, backend)).Errors.ToList();

    [Fact]
    public void AbsentGroupIsTheReferenceModel()
    {
        var model = ConfigLoader.FromMapping(Tiny(), TinyDir()).Model;
        Assert.Equal(LamellaOptions.Default, model.Lamellae);
        Assert.True(model.IsReferenceModel);
        Assert.True(Load("{}").Model.IsReferenceModel);
    }

    // Parameters of a process that is switched off don't change the model.
    [Fact]
    public void ParametersOfUnusedProcessesKeepTheReferenceModel()
    {
        Assert.True(Load("""{ "spacing": "rsa", "spacing_jitter": 0.3, "cluster_count": 4 }""").Model.IsReferenceModel);
        Assert.False(Load("""{ "spacing": "regular" }""").Model.IsReferenceModel);
        Assert.True(Load("""{ "count_mean": 5, "count_size_exponent": 2 }""").Model.IsReferenceModel);
        Assert.False(Load("""{ "count_law": "size-power" }""").Model.IsReferenceModel);
        Assert.True(Load("""{ "band_count": 1, "band_gap_ratio": 3 }""").Model.IsReferenceModel);
        Assert.False(Load("""{ "band_count": 2 }""", "annealing").Model.IsReferenceModel);
    }

    [Fact]
    public void SpacingIsParsedAndWrittenBack()
    {
        var model = Load("""{ "spacing": "clustered", "cluster_count": 2, "cluster_spread": 0.05 }""").Model;
        Assert.Equal(LamellaSpacing.Clustered, model.Lamellae.Spacing);
        Assert.Equal(2, model.Lamellae.ClusterCount);
        Assert.Equal(0.05, model.Lamellae.ClusterSpread);
        var json = ConfigWriter.ModelToJson(model)["lamellae"]!;
        Assert.Equal("clustered", json["spacing"]!.GetValue<string>());
        Assert.Equal(2, json["cluster_count"]!.GetValue<int>());
    }

    [Fact]
    public void WrittenOptionsLoadBackIdentically()
    {
        var config = Load("""{ "spacing": "regular", "spacing_jitter": 0.2 }""");
        var written = ConfigWriter.ToJson(config);
        var reloaded = ConfigLoader.LoadFromJson(written, TinyDir());
        Assert.Equal(config.Model, reloaded.Model);
    }

    [Theory]
    [InlineData("""{ "spacing": "poisson" }""", "model.lamellae.spacing: expected one of rsa, regular, clustered")]
    [InlineData("""{ "spacing_jitter": -0.1 }""", "model.lamellae.spacing_jitter: expected a number in [0, 1]")]
    [InlineData("""{ "cluster_count": 0 }""", "model.lamellae.cluster_count: expected a whole number >= 1")]
    [InlineData("""{ "cluster_spread": 0 }""", "model.lamellae.cluster_spread: expected a number in (0, 1]")]
    [InlineData("""{ "count_law": "area" }""", "model.lamellae.count_law: expected one of reference, size-power")]
    [InlineData("""{ "count_mean": 0.5 }""", "model.lamellae.count_mean: expected a number >= 1")]
    [InlineData("""{ "count_size_exponent": 5 }""", "model.lamellae.count_size_exponent: expected a number in [-3, 3]")]
    [InlineData("""{ "band_count": 0 }""", "model.lamellae.band_count: expected a whole number >= 1")]
    [InlineData("""{ "band_gap_ratio": 0 }""", "model.lamellae.band_gap_ratio: expected a number in (0, 100]")]
    [InlineData("""{ "termination_share": 1.5 }""", "model.lamellae.termination_share: expected a number in [0, 1]")]
    [InlineData("""{ "termination_min_length": 0 }""", "model.lamellae.termination_min_length: expected a number in (0, 1]")]
    [InlineData("""{ "termination_share": 0.5, "termination_min_length": 0.9, "termination_max_length": 0.5 }""", "model.lamellae.termination_min_length: must be <= termination_max_length")]
    [InlineData("""{ "termination_compensation": "shift" }""", "model.lamellae.termination_compensation: expected one of widen, none")]
    [InlineData("""{ "nucleation": "edges" }""", "model.lamellae.nucleation: expected one of uniform, boundary, triple-junction")]
    [InlineData("""{ "nucleation": "boundary", "spacing": "regular" }""", "model.lamellae.nucleation: needs spacing")]
    [InlineData("""{ "second_family_probability": -1 }""", "model.lamellae.second_family_probability: expected a number in [0, 1]")]
    [InlineData("""{ "second_family_share": 1 }""", "model.lamellae.second_family_share: expected a number in (0, 0.95]")]
    [InlineData("""{ "second_family_probability": 0.5, "termination_share": 0.5 }""", "model.lamellae: termination_share and second_family_probability can't be combined")]
    [InlineData("""{ "continuation_probability": 2 }""", "model.lamellae.continuation_probability: expected a number in [0, 1]")]
    [InlineData("""{ "continuation_max_disorientation": 70 }""", "model.lamellae.continuation_max_disorientation: expected a number of degrees in (0, 62.8]")]
    [InlineData("""{ "spacings": "rsa" }""", "model.lamellae: unknown keys: spacings")]
    [InlineData("""[]""", "model.lamellae: expected an object")]
    public void InvalidOptionsFail(string lamellae, string error) => Assert.Contains(Errors(lamellae), e => e.StartsWith(error, StringComparison.Ordinal));

    [Fact]
    public void PlacementOptionsNeedTheDeterministicSolver()
    {
        Assert.Contains(Errors("""{ "spacing": "regular" }""", "annealing"), e => e.StartsWith("model.lamellae.spacing: only the deterministic solver", StringComparison.Ordinal));
        Assert.Equal(LamellaSpacing.Regular, Load("""{ "spacing": "regular" }""").Model.Lamellae.Spacing);
        Assert.Contains(Errors("""{ "count_law": "size-power" }""", "annealing"), e => e.StartsWith("model.lamellae.count_law:", StringComparison.Ordinal));
        Assert.Contains(Errors("""{ "nucleation": "boundary" }""", "annealing"), e => e.StartsWith("model.lamellae.nucleation: only the deterministic", StringComparison.Ordinal));
        Assert.Equal(LamellaNucleation.TripleJunction, Load("""{ "nucleation": "triple-junction" }""").Model.Lamellae.Nucleation);
    }

    [Fact]
    public void TerminationsAreParsedAndRefusedWithSlabSearches()
    {
        var o = Load("""{ "termination_share": 0.3, "termination_max_length": 0.6, "termination_compensation": "none" }""").Model.Lamellae;
        Assert.Equal(0.3, o.TerminationShare);
        Assert.Equal(0.6, o.TerminationMaxLength);
        Assert.Equal(TerminationCompensation.None, o.TerminationCompensation);
        Assert.False(o.IsReference);
        Assert.True(o.HasPieces);
        // Their parameters alone keep the reference model.
        Assert.True(Load("""{ "termination_max_length": 0.6, "termination_compensation": "none" }""").Model.IsReferenceModel);
        var cfg = Tiny("""{ "termination_share": 0.3 }""");
        cfg["model"] = JsonElement.Parse("""{ "lamellae": { "termination_share": 0.3 }, "mismatch_search_sweeps": 2 }""");
        var errors = Assert.Throws<ConfigValidationException>(() => ConfigLoader.FromMapping(cfg, TinyDir())).Errors;
        Assert.Contains(errors, e => e.Contains("mismatch_search_sweeps", StringComparison.Ordinal));
    }

    [Fact]
    public void SecondFamilyIsParsed()
    {
        var o = Load("""{ "second_family_probability": 0.4, "second_family_share": 0.2 }""", "annealing").Model.Lamellae;
        Assert.Equal(0.4, o.SecondFamilyProbability);
        Assert.Equal(0.2, o.SecondFamilyShare);
        Assert.True(o.HasPieces);
        Assert.True(Load("""{ "second_family_share": 0.2 }""").Model.IsReferenceModel);
    }
}
