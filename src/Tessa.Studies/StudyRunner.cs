using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.Infra;
using Tessa.Microstructure;
using Tessa.Runner;
using Tessa.Texture;
using Tessa.Voronoi;

namespace Tessa.Studies;

public enum StudyRunState { Pending, Running, Done, Failed }

// Reported when a run starts or ends (RunId and State set) and at the start and end.
public sealed record StudyProgress(int Done, int Failed, int Total, string? Message,
    string? RunId = null, StudyRunState? State = null, string? Error = null);

public sealed record StudyRunOptions
{
    // Runs at a time (each run also uses all cores in parts of its pipeline).
    public int Jobs { get; init; } = DefaultJobs;
    public static int DefaultJobs => Math.Max(1, Environment.ProcessorCount / 2);
    public IProgress<StudyProgress>? Progress { get; init; }
    // Neper for studies with "neper": true (tests pass a stub).
    public Func<Tessa.Neper.INeperRunner>? Neper { get; init; }
    public CancellationToken CancellationToken { get; init; }
}

public sealed record StudyOutcome(int Done, int Failed, int Pending, bool Cancelled, IReadOnlyList<string> SummaryFiles);

// Runs a study in its folder:
//   runs/<id>/            one Tessa run per grid point × realization
//   inputs/r<k>/          the realization's orientation samples (one per texture) and, for
//                         regenerated geometry, its tessellation (geometry/)
//   study_manifest.json   version, seed, plan and the state of every run
//   study.csv, summary.csv, summary.md   (StudySummary)
// A run is done when its run.json exists. Running a study again continues it: done runs
// are kept (they must match the plan), unfinished run folders are deleted and redone.
public static class StudyRunner
{
    public const string ManifestFile = "study_manifest.json";

    public static string RunsDirectory(StudyDefinition d) => Path.Combine(d.Directory, "runs");
    public static string InputsDirectory(StudyDefinition d) => Path.Combine(d.Directory, "inputs");
    public static string RunDirectory(StudyDefinition d, PlannedRun run) => Path.Combine(RunsDirectory(d), run.Id);

    public static string TessaVersion { get; } =
        typeof(StudyRunner).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // The plan with the study seed: study.json's, else the one recorded by an earlier run of
    // this study (so continuing gives the same runs), else a new random one.
    public static StudyPlan Plan(StudyDefinition definition)
    {
        if (definition.Seed is { } seed) return StudyPlan.Create(definition, seed);
        var manifest = ReadManifest(definition);
        if (manifest?["seed"] is JsonValue recorded && recorded.TryGetValue(out int earlier))
            return StudyPlan.Create(definition, earlier, seedWasRandom: true);
        return StudyPlan.Create(definition, Random.Shared.Next(), seedWasRandom: true);
    }

    public static JsonNode? ReadManifest(StudyDefinition definition)
    {
        var path = Path.Combine(definition.Directory, ManifestFile);
        try { return File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) : null; }
        catch (JsonException) { return null; }
    }

    public static StudyRunState StateOf(StudyDefinition definition, PlannedRun run)
    {
        var dir = RunDirectory(definition, run);
        if (File.Exists(Path.Combine(dir, "run.json"))) return StudyRunState.Done;
        return StudyRunState.Pending;
    }

    // The state of every run as stored: done (run.json), failed (recorded in the manifest,
    // with its error) or pending.
    public static IReadOnlyDictionary<string, (StudyRunState State, string? Error)> States(StudyPlan plan)
    {
        var failed = new Dictionary<string, string?>();
        if (ReadManifest(plan.Definition)?["runs"] is JsonArray recorded)
            foreach (var entry in recorded.OfType<JsonObject>())
                if (entry["status"]?.GetValue<string>() == "failed" && entry["id"]?.GetValue<string>() is { } id)
                    failed[id] = entry["error"]?.GetValue<string>();
        return plan.Runs.ToDictionary(r => r.Id, r =>
            StateOf(plan.Definition, r) == StudyRunState.Done ? (StudyRunState.Done, (string?)null)
            : failed.TryGetValue(r.Id, out var error) ? (StudyRunState.Failed, error)
            : (StudyRunState.Pending, null));
    }

    // Checks the plan before anything runs: every run's config is valid, and every done run
    // was made with the planned grid values and seed.
    public static void Validate(StudyPlan plan)
    {
        var d = plan.Definition;
        var errors = new List<string>();
        foreach (var point in plan.Runs.Where(r => r.Realization == 0))
        {
            try
            {
                BuildConfig(plan, point, orientations: Path.Combine(InputsDirectory(d), "orientations"),
                    generated: d.Geometry == StudyGeometry.Regenerate ? InputPaths.In(InputsDirectory(d)) : null,
                    inputsMustExist: false);
            }
            catch (ConfigException ex)
            {
                errors.Add($"{point.Id}: {ex.Message}");
            }
        }
        foreach (var run in plan.Runs.Where(r => StateOf(d, r) == StudyRunState.Done))
        {
            var mismatch = Mismatch(plan, run);
            if (mismatch is not null) errors.Add($"{run.Id}: {mismatch}");
        }
        if (errors.Count > 0)
            throw new StudyException("The study can't run:\n" + string.Join("\n", errors.Select(e => "- " + e)));
    }

    // Why a finished run doesn't belong to this plan (or null).
    private static string? Mismatch(StudyPlan plan, PlannedRun run)
    {
        JsonNode? config;
        try { config = JsonNode.Parse(File.ReadAllText(Path.Combine(RunDirectory(plan.Definition, run), "run.json")))?["config"]; }
        catch (JsonException ex) { return $"run.json can't be read ({ex.Message})"; }
        if (config is null) return "run.json has no config";
        if (config["seed"]?.ToJsonString() != run.Seeds.Run.ToString(CultureInfo.InvariantCulture))
            return $"made with seed {config["seed"]?.ToJsonString()}, the study plans {run.Seeds.Run}; " +
                   "the study's seed changed. Move the runs folder away or restore study.json.";
        for (int i = 0; i < plan.Definition.Grid.Count; i++)
        {
            var key = plan.Definition.Grid[i].Key;
            var actual = Get(config, key);
            if (actual is null || !JsonNode.DeepEquals(Normalize(actual), Normalize(run.Values[i])))
                return $"made with {key} = {actual?.ToJsonString() ?? "(none)"}, the study plans {run.Values[i].ToJsonString()}";
        }

        // Everything else must be the base config's (it may have been edited since).
        AppConfig planned;
        try { planned = BuildConfig(plan, run, "-", GeometryPaths(plan.Definition, run), inputsMustExist: false); }
        catch (ConfigException) { return null; } // reported by Validate
        var expected = JsonNode.Parse(ConfigWriter.ToJson(planned with { Seed = run.Seeds.Run }).ToJsonString())!.AsObject();
        foreach (var (key, value) in expected)
        {
            if (key is "orientation_sample_path" or "target_path" or "run_workdir_policy") continue;
            var actual = config[key];
            if (key.EndsWith("_path", StringComparison.Ordinal) && SamePath(actual, value)) continue;
            // Model options added since the run was made took their default (reference) value.
            if (key == "model" && actual is JsonObject recorded) actual = WithDefaults(recorded);
            if (actual?.ToJsonString() != value?.ToJsonString())
                return $"made with {key} = {actual?.ToJsonString() ?? "(none)"}, the base config now gives " +
                       $"{value?.ToJsonString() ?? "(none)"}. Move the runs folder away or restore the base config.";
        }
        return null;
    }

    private static JsonObject WithDefaults(JsonObject model)
    {
        var full = ConfigWriter.ModelToJson(ModelOptions.Default);
        foreach (var (k, v) in model) full[k] = v?.DeepClone();
        return full;
    }

    // Paths compare as full paths ("D:/a/x" and "D:\a\x" are the same file on Windows).
    private static bool SamePath(JsonNode? a, JsonNode? b) =>
        a is JsonValue va && b is JsonValue vb && va.TryGetValue(out string? pa) && vb.TryGetValue(out string? pb) &&
        string.Equals(Path.GetFullPath(pa), Path.GetFullPath(pb),
            OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    // Where a realization's generated geometry goes (null for fixed geometry); one per aspect
    // when the grid varies it.
    private static InputPaths? GeometryPaths(StudyDefinition d, PlannedRun run) =>
        d.Geometry == StudyGeometry.Regenerate
            ? InputPaths.In(Path.Combine(RealizationDirectory(d, run),
                InputValue(d, run, GridAxis.Aspect) is { } a
                    ? "geometry-aspect-" + a.ToString("R", CultureInfo.InvariantCulture).Replace('.', 'p')
                    : "geometry"))
            : null;

    // The run's value of a study input key, or null when the grid doesn't vary it.
    internal static double? InputValue(StudyDefinition d, PlannedRun run, string key)
    {
        int i = d.Grid.ToList().FindIndex(a => a.Key == key);
        return i < 0 ? null : run.Values[i].GetValue<double>();
    }

    // The tessellation parameters of a run: the study's, with the run's aspect.
    private static PglParameters GenerationFor(StudyDefinition d, PlannedRun run) =>
        InputValue(d, run, GridAxis.Aspect) is { } a ? d.Generation with { Aspect = a } : d.Generation;

    private static string RealizationDirectory(StudyDefinition d, PlannedRun run) =>
        Path.Combine(InputsDirectory(d), "r" + (run.Realization + 1).ToString("D2", CultureInfo.InvariantCulture));

    // Numbers compare by value (0.10 = 0.1).
    private static JsonNode Normalize(JsonNode node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.Number && v.TryGetValue(out double d)
            ? JsonValue.Create(d)
            : node;

    public static StudyOutcome Run(StudyPlan plan, StudyRunOptions? options = null)
    {
        options ??= new StudyRunOptions();
        var d = plan.Definition;
        Validate(plan);
        Directory.CreateDirectory(RunsDirectory(d));

        var states = new ConcurrentDictionary<string, (StudyRunState State, string? Error, double? Seconds)>();
        foreach (var run in plan.Runs)
            states[run.Id] = (StateOf(d, run), null, null);
        var started = DateTimeOffset.Now;
        var manifestLock = new object();
        void SaveManifest(string status)
        {
            lock (manifestLock) WriteManifest(plan, states, status, started, options.Jobs);
        }

        int total = plan.Runs.Count;
        int Count(StudyRunState s) => states.Values.Count(v => v.State == s);
        void Report(string? message, PlannedRun? run = null) =>
            options.Progress?.Report(new StudyProgress(Count(StudyRunState.Done), Count(StudyRunState.Failed), total, message,
                run?.Id, run is null ? null : states[run.Id].State, run is null ? null : states[run.Id].Error));

        SaveManifest("running");
        Report(null);

        var inputs = new StudyInputs(plan);
        var pending = plan.Runs.Where(r => states[r.Id].State != StudyRunState.Done).ToList();
        bool cancelled = false;
        try
        {
            Parallel.ForEach(pending, new ParallelOptions
            {
                MaxDegreeOfParallelism = Math.Max(1, options.Jobs),
                CancellationToken = options.CancellationToken,
            }, run =>
            {
                var dir = RunDirectory(d, run);
                if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); // unfinished earlier
                states[run.Id] = (StudyRunState.Running, null, null);
                Report(null, run);
                var clock = Stopwatch.StartNew();
                try
                {
                    var (orientations, generated) = inputs.For(run);
                    var config = BuildConfig(plan, run, orientations, generated, inputsMustExist: true);
                    SimulationRunner.RunSimulation(config, runIdOverride: run.Id, runNeper: d.RunNeper,
                        neper: d.RunNeper ? options.Neper?.Invoke() : null,
                        cancellationToken: options.CancellationToken);
                    states[run.Id] = (StudyRunState.Done, null, clock.Elapsed.TotalSeconds);
                    Report($"{run.Id} done", run);
                }
                catch (OperationCanceledException)
                {
                    states[run.Id] = (StudyRunState.Pending, null, null);
                    Report(null, run);
                    throw;
                }
#pragma warning disable CA1031 // one failed run must not stop the others; it is recorded
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    states[run.Id] = (StudyRunState.Failed, ex.Message, clock.Elapsed.TotalSeconds);
                    Report($"{run.Id} failed: {ex.Message}", run);
                }
                SaveManifest("running");
            });
        }
        catch (OperationCanceledException)
        {
            cancelled = true;
        }

        int done = Count(StudyRunState.Done), failed = Count(StudyRunState.Failed);
        int left = total - done - failed;
        SaveManifest(cancelled || left > 0 ? "incomplete" : failed > 0 ? "failed" : "complete");
        var files = StudySummary.Write(plan);
        Report(cancelled ? "stopped" : "finished");
        return new StudyOutcome(done, failed, left, cancelled, files);
    }

    // The run's config: the base config with the run's grid values, seed, inputs and folder.
    internal static AppConfig BuildConfig(StudyPlan plan, PlannedRun run, string orientations, InputPaths? generated, bool inputsMustExist)
    {
        var d = plan.Definition;
        var json = (JsonObject)d.BaseConfig.DeepClone();
        for (int i = 0; i < d.Grid.Count; i++)
            if (!d.Grid[i].IsInputKey)
                Set(json, d.Grid[i].Key, run.Values[i].DeepClone());
        json["seed"] = run.Seeds.Run;
        json["target_path"] = RunsDirectory(d);
        json["run_workdir_policy"] = ConfigLoader.RunWorkdirPolicyToString(RunWorkdirPolicy.TargetSubdir);
        json.Remove("run_id");
        json["orientation_sample_path"] = orientations;
        if (generated is not null)
        {
            json["tessellation_path"] = generated.Tessellation;
            json["inner_cells_path"] = generated.InnerCells;
            json["neighbor_matrix_path"] = generated.NeighborMatrix;
        }
        return ConfigLoader.LoadFromJson(json, d.BaseDirectory, inputsMustExist: inputsMustExist);
    }

    // Config keys are top level, or model.<option>.
    internal static void Set(JsonObject config, string key, JsonNode value)
    {
        if (key.StartsWith("model.", StringComparison.Ordinal))
        {
            if (config["model"] is not JsonObject model) config["model"] = model = new JsonObject();
            model[key["model.".Length..]] = value;
        }
        else config[key] = value;
    }

    internal static JsonNode? Get(JsonNode config, string key) =>
        key.StartsWith("model.", StringComparison.Ordinal) ? config["model"]?[key["model.".Length..]] : config[key];

    private static void WriteManifest(StudyPlan plan,
        ConcurrentDictionary<string, (StudyRunState State, string? Error, double? Seconds)> states,
        string status, DateTimeOffset started, int jobs)
    {
        var d = plan.Definition;
        var runs = new JsonArray();
        foreach (var run in plan.Runs)
        {
            var (state, error, seconds) = states[run.Id];
            var values = new JsonObject();
            for (int i = 0; i < d.Grid.Count; i++) values[d.Grid[i].Key] = run.Values[i].DeepClone();
            var entry = new JsonObject
            {
                ["id"] = run.Id,
                ["point"] = run.Point + 1,
                ["realization"] = run.Realization + 1,
                ["seed"] = run.Seeds.Run,
                ["values"] = values,
                ["status"] = state.ToString().ToLowerInvariant(),
            };
            if (error is not null) entry["error"] = error;
            if (seconds is not null) entry["seconds"] = Math.Round(seconds.Value, 3);
            runs.Add(entry);
        }
        var manifest = new JsonObject
        {
            ["tessa_version"] = TessaVersion,
            ["study"] = d.Name,
            ["status"] = status,
            ["started"] = started.ToString("o", CultureInfo.InvariantCulture),
            ["updated"] = DateTimeOffset.Now.ToString("o", CultureInfo.InvariantCulture),
            ["seed"] = plan.Seed,
            ["seed_was_random"] = plan.SeedWasRandom,
            ["jobs"] = jobs,
            ["points"] = plan.PointCount,
            ["realizations"] = d.Realizations,
            ["geometry"] = d.Geometry == StudyGeometry.Fixed ? "fixed" : "regenerate",
            ["definition"] = d.Source.DeepClone(),
            ["base_config"] = d.BaseConfigPath,
            ["runs"] = runs,
        };
        Filesystem.WriteText(Path.Combine(d.Directory, ManifestFile), manifest.ToJsonString(Indented) + "\n");
    }

    // Inputs shared between runs: each realization's geometry (regenerated mode) and its
    // orientation sample per texture. Made once, by whichever run needs them first; files are
    // written under a temporary name and renamed, so a stopped study never leaves a partial
    // input behind.
    private sealed class StudyInputs(StudyPlan plan)
    {
        private readonly ConcurrentDictionary<string, Lazy<string>> _files = new();

        public (string Orientations, InputPaths? Generated) For(PlannedRun run)
        {
            var d = plan.Definition;
            var dir = RealizationDirectory(d, run);
            var generated = GeometryPaths(d, run);
            if (generated is not null)
            {
                var geometryDir = Path.GetDirectoryName(generated.Tessellation)!;
                _ = _files.GetOrAdd(geometryDir, _ => new Lazy<string>(() => Generate(geometryDir, run))).Value;
            }

            // The texture of this run decides its sample.
            var config = BuildConfig(plan, run, orientations: "-", generated, inputsMustExist: false);
            var neighbours = generated?.NeighborMatrix ?? config.NeighborMatrixPath;
            var texture = new JsonObject
            {
                ["kappa"] = config.Kappa,
                ["us"] = new JsonArray(config.Us.Select(u => (JsonNode)u).ToArray()),
                ["vs"] = new JsonArray(config.Vs.Select(v => (JsonNode)v).ToArray()),
                ["use_moving_average"] = config.UseMovingAverage,
                ["neighbor_matrix_path"] = Path.GetFullPath(neighbours),
                ["seed"] = run.Seeds.Orientations,
            };
            // Only when set, so samples of studies without it keep their names.
            double rho = InputValue(d, run, GridAxis.SizeCorrelation) ?? 0;
            if (rho != 0)
            {
                if (config.UseMovingAverage)
                    throw new StudyException($"{run.Id}: a size correlation can't be combined with the moving average.");
                texture["size_correlation"] = rho;
                texture["inner_cells_path"] = Path.GetFullPath(generated?.InnerCells ?? config.InnerCellsPath);
                texture["tessellation_path"] = Path.GetFullPath(generated?.Tessellation ?? config.TessellationPath);
            }
            var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(texture.ToJsonString())))[..10];
            var path = Path.Combine(dir, $"orientations-{hash}");
            var orientations = _files.GetOrAdd(path, p => new Lazy<string>(() =>
            {
                if (File.Exists(p)) return p;
                var components = new List<TextureComponent> { new(config.Kappa, [.. config.Us], [.. config.Vs]) };
                var sample = OrientationSampling.Run(new SamplingRequest
                {
                    Components = components,
                    Neighbors = OrientationSampling.ReadNeighborMatrix(neighbours),
                    MovingAverage = config.UseMovingAverage,
                    Seed = run.Seeds.Orientations,
                });
                if (rho != 0)
                {
                    var (generators, radii) = Pipeline.ReadTessellation(generated?.Tessellation ?? config.TessellationPath);
                    var volumes = LaguerreCells.Compute(generators, radii).Volumes;
                    var inner = Pipeline.ReadInnerCells(generated?.InnerCells ?? config.InnerCellsPath).Order().ToList(); // 0-based
                    var component = InputFiles.CouplingComponent(components);
                    sample = SizeOrientationCoupling.CoupleInner(sample, volumes, inner, component, rho,
                        SizeOrientationCoupling.SeedFor(run.Seeds.Orientations));
                    texture["size_alignment_spearman_inner"] = SizeOrientationCoupling.Realized(sample, volumes, inner, component);
                }
                Filesystem.WriteText(p + ".json", texture.ToJsonString(Indented) + "\n");
                Filesystem.WriteText(p + ".tmp", OrientationSampling.Format(sample));
                File.Move(p + ".tmp", p, overwrite: true);
                return p;
            })).Value;
            return (orientations, generated);
        }

        private string Generate(string geometryDir, PlannedRun run)
        {
            var seeds = run.Seeds;
            var generation = GenerationFor(plan.Definition, run);
            if (File.Exists(Path.Combine(geometryDir, "microstructure.json"))) return geometryDir;
            var d = plan.Definition;
            var temp = geometryDir + ".tmp";
            if (Directory.Exists(temp)) Directory.Delete(temp, recursive: true);
            var grains = PglTessellation.Generate(generation, seeds.Tessellation);
            // Only the texture is read here; a base config without an orientation sample (the
            // study supplies them) is fine, as in BuildConfig.
            var json = (JsonObject)d.BaseConfig.DeepClone();
            json["orientation_sample_path"] = "-";
            var baseConfig = ConfigLoader.LoadFromJson(json, d.BaseDirectory, inputsMustExist: false);
            InputFiles.Write(grains, generation, seeds.Tessellation,
                new OrientationSettings([new TextureComponent(baseConfig.Kappa, [.. baseConfig.Us], [.. baseConfig.Vs])],
                    baseConfig.UseMovingAverage, seeds.Orientations),
                InputPaths.In(temp));
            if (Directory.Exists(geometryDir)) Directory.Delete(geometryDir, recursive: true);
            Directory.Move(temp, geometryDir);
            return geometryDir;
        }
    }
}
