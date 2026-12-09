using System.Text.Json.Nodes;
using Tessa.Analysis;
using Tessa.Studies;

namespace Tessa.UnitTests;

public sealed class StudyTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-study-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static string TinyConfig()
    {
        var dir = Path.GetDirectoryName(typeof(StudyTests).Assembly.Location);
        while (dir is not null && !File.Exists(Path.Combine(dir, "examples", "tiny", "config.json")))
            dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir ?? throw new InvalidOperationException("examples/tiny not found"), "examples", "tiny", "config.json");
    }

    private StudyDefinition Write(string json, string name = "study")
    {
        var dir = Path.Combine(_dir, name);
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "study.json");
        File.WriteAllText(path, json.Replace("BASE", TinyConfig().Replace("\\", "\\\\")));
        return StudyDefinition.Load(path);
    }

    [Fact]
    public void SummaryUsesStudentT()
    {
        // n = 10: t(0.975, 9) = 2.2622.
        double[] x = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10];
        var s = Statistics.Summarize(x);
        Assert.Equal(10, s.N);
        Assert.Equal(5.5, s.Mean, 12);
        Assert.Equal(3.0276503540974917, s.StandardDeviation, 12);
        Assert.Equal(5.5 - 2.2621571627409915 * 3.0276503540974917 / Math.Sqrt(10), s.Low, 9);
        Assert.Equal(5.5 + 2.2621571627409915 * 3.0276503540974917 / Math.Sqrt(10), s.High, 9);

        var one = Statistics.Summarize([0.3, double.NaN]);
        Assert.Equal(1, one.N);
        Assert.True(double.IsNaN(one.StandardDeviation));
        Assert.Equal("0.300 (n = 1)", StudySummary.Cell(one, 3));
        Assert.Equal("5.50 (3.03)<br>(3.33, 7.67)", StudySummary.Cell(s, 2));
    }

    [Fact]
    public void TukeyFencesUseRsQuartiles()
    {
        // R: quantile(1:10) gives 3.25, 5.5, 7.75 (type 7).
        var f = TukeyFences.Of([10, 9, 8, 7, 6, 5, 4, 3, 2, 1])!;
        Assert.Equal((3.25, 5.5, 7.75), (f.Q1, f.Median, f.Q3));
        Assert.Equal((3.25 - 1.5 * 4.5, 7.75 + 1.5 * 4.5), (f.Lower, f.Upper));
        var g = TukeyFences.Of([1, 2, 3, 4, 100])!;
        Assert.True(g.IsOutlier(100));
        Assert.False(g.IsOutlier(4));
        Assert.Null(TukeyFences.Of([1, 2, 3, double.NaN]));
    }

    [Fact]
    public void PlanCrossesTheGridRealizationByRealization()
    {
        var d = Write("""
            { "base_config": "BASE", "realizations": 2, "seed": 5,
              "grid": { "kappa": [0, 20], "macroscopic_strain": [0.15, 0.2, 0.25] } }
            """);
        var plan = StudyPlan.Create(d, 5);
        Assert.Equal(12, plan.Runs.Count);
        Assert.Equal("kappa-0_eps-0p15_r01", plan.Runs[0].Id);
        Assert.Equal("kappa-0_eps-0p2_r01", plan.Runs[1].Id);
        Assert.Equal("kappa-20_eps-0p25_r01", plan.Runs[5].Id);
        Assert.Equal("kappa-0_eps-0p15_r02", plan.Runs[6].Id);
        Assert.Equal(12, plan.Runs.Select(r => r.Id).Distinct().Count());

        // One set of seeds per realization, shared by its grid points (paired design).
        Assert.Single(plan.Runs.Where(r => r.Realization == 0).Select(r => r.Seeds).Distinct());
        Assert.NotEqual(plan.Runs[0].Seeds, plan.Runs[6].Seeds);
        Assert.Equal(plan.Runs[6].Seeds, StudyPlan.Create(d, 5).Runs[6].Seeds);
        Assert.NotEqual(plan.Runs[0].Seeds, StudyPlan.Create(d, 6).Runs[0].Seeds);
    }

    [Theory]
    [InlineData("0.15", "0p15")]
    [InlineData("-1", "m1")]
    [InlineData("true", "true")]
    [InlineData("\"anisotropic\"", "anisotropic")]
    [InlineData("[0, 0, 1]", "0-0-1")]
    public void FolderValuesAreSafe(string json, string folder) =>
        Assert.Equal(folder, StudyDefinition.FolderValue(JsonNode.Parse(json)!));

    [Fact]
    public void DefinitionErrorsAreListed()
    {
        var ex = Assert.Throws<StudyException>(() => Write("""
            { "base_config": "BASE", "realizations": 0, "geometry": "random", "seeds": 1,
              "grid": { "seed": [1, 2], "kappa": [], "macroscopic_strain": [0.1, 0.1] } }
            """));
        Assert.Contains("unknown key 'seeds'", ex.Message);
        Assert.Contains("realizations", ex.Message);
        Assert.Contains("geometry", ex.Message);
        Assert.Contains("seed is set by the study", ex.Message);
        Assert.Contains("kappa needs a non-empty list", ex.Message);
        Assert.Contains("macroscopic_strain lists a value twice", ex.Message);
    }

    [Fact]
    public void InvalidGridValuesStopTheStudyBeforeItRuns()
    {
        var d = Write("""{ "base_config": "BASE", "realizations": 1, "seed": 1, "grid": { "max_lamellae_per_cell": [3, "many"] } }""");
        var ex = Assert.Throws<StudyException>(() => StudyRunner.Run(StudyRunner.Plan(d)));
        Assert.Contains("lmax-many_r01", ex.Message);
        Assert.False(Directory.Exists(StudyRunner.RunsDirectory(d)));
    }

    [Fact]
    public void ModelOptionsCanBeVaried()
    {
        var config = new JsonObject();
        StudyRunner.Set(config, "model.neper_regularization", true);
        StudyRunner.Set(config, "kappa", 3);
        Assert.Equal("""{"model":{"neper_regularization":true},"kappa":3}""", config.ToJsonString());
        Assert.Equal("true", StudyRunner.Get(config, "model.neper_regularization")!.ToJsonString());
        Assert.Equal("neper_regularization", new GridAxis("model.neper_regularization", []).Label);
        Assert.Equal("model_neper_regularization", StudySummary.ColumnName("model.neper_regularization"));
    }

    [Fact]
    public void StudyRunsContinuesAndSummarizes()
    {
        var d = Write("""
            { "base_config": "BASE", "realizations": 2, "seed": 11,
              "grid": { "kappa": [0, 20], "macroscopic_strain": [0.1, 0.2] } }
            """);
        var plan = StudyRunner.Plan(d);
        var outcome = StudyRunner.Run(plan, new StudyRunOptions { Jobs = 2 });
        Assert.Equal((8, 0, 0, false), (outcome.Done, outcome.Failed, outcome.Pending, outcome.Cancelled));

        // Runs of one realization share their orientation sample per texture.
        var r1 = Directory.GetFiles(Path.Combine(StudyRunner.InputsDirectory(d), "r01"), "orientations-*")
            .Where(f => !f.EndsWith(".json", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, r1.Count);
        string Orientations(PlannedRun run) => JsonNode.Parse(File.ReadAllText(
            Path.Combine(StudyRunner.RunDirectory(d, run), "run.json")))!["config"]!["orientation_sample_path"]!.GetValue<string>();
        Assert.Equal(Orientations(plan.Runs[0]), Orientations(plan.Runs[1]));   // κ = 0, ε = 0.1 and 0.2
        Assert.NotEqual(Orientations(plan.Runs[0]), Orientations(plan.Runs[2])); // κ = 20

        var csv = DataTable.LoadCsv(Path.Combine(d.Directory, StudySummary.RunsCsv));
        Assert.Equal(8, csv.Numeric("vl").Length);
        Assert.All(csv.Categorical("status"), s => Assert.Equal("done", s));
        var vl = csv.Numeric("vl");
        Assert.All(vl, v => Assert.InRange(v, 0, 1));

        var summary = DataTable.LoadCsv(Path.Combine(d.Directory, StudySummary.SummaryCsv));
        var rows = Enumerable.Range(0, summary.Numeric("n").Length)
            .Where(i => summary.Categorical("quantity")[i] == "vl").ToList();
        Assert.Equal(4, rows.Count);
        // Point 1 (κ = 0, ε = 0.1): runs 1 and 5 of study.csv.
        Assert.Equal((vl[0] + vl[4]) / 2, summary.Numeric("mean")[rows[0]], 12);
        Assert.Contains("| 0 | ", File.ReadAllText(Path.Combine(d.Directory, StudySummary.SummaryMd)));

        // Continuing: a finished run is kept, an unfinished one is redone identically.
        var keep = Path.Combine(StudyRunner.RunDirectory(d, plan.Runs[0]), "artifacts", "results.json");
        var redo = plan.Runs[7];
        var redoResults = Path.Combine(StudyRunner.RunDirectory(d, redo), "artifacts", "results.json");
        var before = (File.GetLastWriteTimeUtc(keep), File.ReadAllText(redoResults));
        File.Delete(Path.Combine(StudyRunner.RunDirectory(d, redo), "run.json"));
        var again = StudyRunner.Run(StudyRunner.Plan(d), new StudyRunOptions { Jobs = 2 });
        Assert.Equal(8, again.Done);
        Assert.Equal(before.Item1, File.GetLastWriteTimeUtc(keep));
        Assert.Equal(before.Item2, File.ReadAllText(redoResults));

        // A run made before a model option existed (run.json without its key) still belongs.
        var older = Path.Combine(StudyRunner.RunDirectory(d, plan.Runs[0]), "run.json");
        var json = JsonNode.Parse(File.ReadAllText(older))!;
        json["config"]!["model"]!.AsObject().Remove("neighbour_coupling");
        File.WriteAllText(older, json.ToJsonString());
        Assert.Equal(8, StudyRunner.Run(StudyRunner.Plan(d), new StudyRunOptions { Jobs = 2 }).Done);

        // An edited base config doesn't mix with the finished runs either.
        var baseCopy = Path.Combine(_dir, "base.json");
        File.WriteAllText(baseCopy, File.ReadAllText(TinyConfig())
            .Replace("./inputs/", Path.GetDirectoryName(TinyConfig())!.Replace("\\", "/") + "/inputs/")
            .Replace("../../assets", Path.GetFullPath(Path.Combine(Path.GetDirectoryName(TinyConfig())!, "../../assets")).Replace("\\", "/"))
            .Replace("\"min_lamella_width\": 0.05", "\"min_lamella_width\": 0.06"));
        File.WriteAllText(d.FilePath, File.ReadAllText(d.FilePath).Replace(TinyConfig().Replace("\\", "\\\\"), baseCopy.Replace("\\", "\\\\")));
        var edited = StudyDefinition.Load(d.FilePath);
        Assert.Contains("min_lamella_width", Assert.Throws<StudyException>(() => StudyRunner.Run(StudyRunner.Plan(edited))).Message);

        // Outlier flags: a column per quantity, 0 or 1 here (two finished runs per point
        // give no fences, so they are empty).
        Assert.All(csv.Categorical("vl_outlier"), v => Assert.Equal("", v));

        // The FEM package needs every run meshed; with stand-in meshes it packs them all.
        Assert.Contains("not meshed", Assert.Throws<StudyException>(() => StudyPackage.Write(plan, Path.Combine(_dir, "fem.zip"))).Message);
        foreach (var run in plan.Runs)
        {
            var mesh = Path.Combine(StudyRunner.RunDirectory(d, run), "artifacts", "mesh");
            Directory.CreateDirectory(mesh);
            File.WriteAllText(Path.Combine(mesh, "2scale.inp"), "*Heading\n");
            File.WriteAllText(Path.Combine(mesh, "mesh.msh"), "large intermediate");
        }
        var package = StudyPackage.Write(plan, Path.Combine(_dir, "fem.zip"));
        Assert.Equal(8, package.Runs);
        using (var zip = System.IO.Compression.ZipFile.OpenRead(package.ZipPath))
        {
            var names = zip.Entries.Select(e => e.FullName).ToHashSet();
            Assert.Contains("study/README.txt", names);
            Assert.Contains("study/study.csv", names);
            Assert.Contains($"study/runs/{plan.Runs[0].Id}/mesh/2scale.inp", names);
            Assert.Contains($"study/runs/{plan.Runs[0].Id}/run.json", names);
            Assert.Contains($"study/runs/{plan.Runs[0].Id}/geometry/nested.tess", names);
            Assert.DoesNotContain(names, n => n.EndsWith("mesh.msh", StringComparison.Ordinal));
        }

        // Selections for figures: by grid values (keys or short names), grouped by a key.
        var groups = StudySelection.Select(plan, [("eps", "0.2")], ["kappa"]);
        Assert.Equal(["kappa = 0", "kappa = 20"], groups.Select(g => g.Label));
        Assert.All(groups, g => Assert.Equal(2, g.Runs.Count));
        Assert.All(groups.SelectMany(g => g.Runs), r => Assert.Equal(0.2, r.Values[1].GetValue<double>()));
        Assert.Single(StudySelection.Select(plan, [("macroscopic_strain", "0.10"), ("kappa", "20")], []));
        Assert.Contains("no value 0.3", Assert.Throws<StudyException>(() => StudySelection.Select(plan, [("eps", "0.3")], [])).Message);
        Assert.Contains("not a grid key", Assert.Throws<StudyException>(() => StudySelection.Select(plan, [], ["zeta1"])).Message);
        var provenance = StudySelection.Provenance(plan, groups[0].Runs, ["tessa", "plot"], ["a.png"]);
        Assert.Equal(2, provenance["runs"]!.AsArray().Count);
        Assert.Equal(64, provenance["runs"]![0]!["run_json_sha256"]!.GetValue<string>().Length);
        Assert.NotNull(provenance["study"]!["manifest_sha256"]);

        // tessa plot from the study: Fig. 7 over ε per κ, and the pooled histograms.
        var prefix = Path.Combine(_dir, "fig");
        Assert.Equal(0, Tessa.Cli.Commands.PlotCommand.Handle(
            ["lamella-counts", "--study", d.Directory, "--by", "kappa", "--x", "eps", "--out", prefix]));
        Assert.True(new FileInfo(prefix + "-lamella-counts.png").Length > 1000);
        var used = JsonNode.Parse(File.ReadAllText(prefix + "-lamella-counts-provenance.json"))!["runs"]!.AsArray();
        Assert.Equal(8, used.Count);
        Assert.Equal(0, Tessa.Cli.Commands.PlotCommand.Handle(
            ["distributions", "--study", d.Directory, "--where", "eps=0.1", "--by", "kappa", "--labels", "κ = 0,κ = 20", "--out", prefix]));
        Assert.True(File.Exists(prefix + "-volume-fraction.png"));
        Assert.Equal(4, JsonNode.Parse(File.ReadAllText(prefix + "-distributions-provenance.json"))!["runs"]!.AsArray().Count);
        Assert.Equal(2, Tessa.Cli.Commands.PlotCommand.Handle(
            ["distributions", "--study", d.Directory, "--by", "kappa", "--labels", "one", "--out", prefix]));

        // A changed seed doesn't mix with the finished runs.
        File.WriteAllText(d.FilePath, File.ReadAllText(d.FilePath).Replace("\"seed\": 11", "\"seed\": 12"));
        var changed = StudyDefinition.Load(d.FilePath);
        Assert.Contains("seed changed", Assert.Throws<StudyException>(() => StudyRunner.Run(StudyRunner.Plan(changed))).Message);
    }

    [Fact]
    public void RandomSeedIsRecordedAndReused()
    {
        var d = Write("""{ "base_config": "BASE", "realizations": 1, "grid": { "macroscopic_strain": [0.1] } }""");
        var plan = StudyRunner.Plan(d);
        Assert.True(plan.SeedWasRandom);
        StudyRunner.Run(plan);
        var manifest = StudyRunner.ReadManifest(d)!;
        Assert.Equal(plan.Seed, manifest["seed"]!.GetValue<int>());
        Assert.Equal("complete", manifest["status"]!.GetValue<string>());
        Assert.Equal(plan.Seed, StudyRunner.Plan(d).Seed);
    }

    [Fact]
    public void RegeneratedGeometryDiffersByRealization()
    {
        var d = Write("""
            { "base_config": "BASE", "realizations": 2, "seed": 3, "geometry": "regenerate",
              "generation": { "intensity": 20 }, "grid": { "macroscopic_strain": [0.1, 0.2] } }
            """);
        var plan = StudyRunner.Plan(d);
        Assert.Equal(4, StudyRunner.Run(plan).Done);
        string Tessellation(int realization) => File.ReadAllText(Path.Combine(
            StudyRunner.InputsDirectory(d), $"r0{realization}", "geometry", "tessellation"));
        Assert.NotEqual(Tessellation(1), Tessellation(2));
        var config = JsonNode.Parse(File.ReadAllText(Path.Combine(StudyRunner.RunDirectory(d, plan.Runs[1]), "run.json")))!["config"]!;
        Assert.Contains(Path.Combine("inputs", "r01", "geometry"), config["tessellation_path"]!.GetValue<string>());
    }

    // Aspect regenerates one tessellation per value; size correlation couples each texture's
    // sample among the inner cells (same orientations, different assignment).
    [Fact]
    public void AspectAndSizeCorrelationAreStudyAxes()
    {
        var d = Write("""
            { "base_config": "BASE", "realizations": 1, "seed": 3, "geometry": "regenerate",
              "generation": { "intensity": 40 },
              "grid": { "generation.aspect": [1, 2], "size_correlation": [0, 0.9] } }
            """);
        var plan = StudyRunner.Plan(d);
        Assert.Equal(["aspect-1_rho-0_r01", "aspect-1_rho-0p9_r01", "aspect-2_rho-0_r01", "aspect-2_rho-0p9_r01"],
            plan.Runs.Select(r => r.Id).Order().ToArray());
        Assert.Equal(4, StudyRunner.Run(plan).Done);

        var r01 = Path.Combine(StudyRunner.InputsDirectory(d), "r01");
        var stretched = JsonNode.Parse(File.ReadAllText(Path.Combine(r01, "geometry-aspect-2", "microstructure.json")))!;
        Assert.Equal(2, stretched["parameters"]!["aspect"]!.GetValue<double>());
        Assert.Null(JsonNode.Parse(File.ReadAllText(Path.Combine(r01, "geometry-aspect-1", "microstructure.json")))!["parameters"]!["aspect"]);

        string Orientations(string id)
        {
            var config = JsonNode.Parse(File.ReadAllText(Path.Combine(
                StudyRunner.RunDirectory(d, plan.Runs.Single(r => r.Id == id)), "run.json")))!["config"]!;
            return config["orientation_sample_path"]!.GetValue<string>();
        }
        var plain = File.ReadAllLines(Orientations("aspect-1_rho-0_r01"));
        var coupled = File.ReadAllLines(Orientations("aspect-1_rho-0p9_r01"));
        Assert.NotEqual(plain, coupled);
        Assert.Equal(plain.Order(), coupled.Order());
        var record = JsonNode.Parse(File.ReadAllText(Orientations("aspect-1_rho-0p9_r01") + ".json"))!;
        Assert.InRange(record["size_alignment_spearman_inner"]!.GetValue<double>(), 0.5, 1);
        Assert.Null(JsonNode.Parse(File.ReadAllText(Orientations("aspect-1_rho-0_r01") + ".json"))!["size_correlation"]);
    }

    // A base config without an orientation sample (the study samples them) also works with
    // regenerated geometry.
    [Fact]
    public void RegeneratedGeometryNeedsNoOrientationSampleInTheBase()
    {
        var tiny = TinyConfig();
        var json = JsonNode.Parse(File.ReadAllText(tiny))!.AsObject();
        json.Remove("orientation_sample_path");
        foreach (var key in json.Select(kv => kv.Key).Where(k => k.EndsWith("_path", StringComparison.Ordinal)).ToList())
            if (json[key] is JsonValue v && v.TryGetValue<string>(out var p) && !Path.IsPathRooted(p))
                json[key] = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(tiny)!, p));
        var baseConfig = Path.Combine(_dir, "no-sample.json");
        File.WriteAllText(baseConfig, json.ToJsonString());
        var d = Write("""
            { "base_config": "NOSAMPLE", "realizations": 1, "seed": 3, "geometry": "regenerate",
              "generation": { "intensity": 40 }, "grid": { "generation.aspect": [1, 2] } }
            """.Replace("NOSAMPLE", baseConfig.Replace("\\", "\\\\")));
        Assert.Equal(2, StudyRunner.Run(StudyRunner.Plan(d)).Done);
    }

    [Fact]
    public void AspectNeedsRegeneratedGeometry()
    {
        var ex = Assert.Throws<StudyException>(() => Write("""
            { "base_config": "BASE", "realizations": 1, "grid": { "generation.aspect": [2], "size_correlation": [2] } }
            """));
        Assert.Contains("generation.aspect needs \"geometry\": \"regenerate\"", ex.Message);
        Assert.Contains("size_correlation values must be numbers in [-1, 1]", ex.Message);
    }
}
