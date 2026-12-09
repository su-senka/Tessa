using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.Infra;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.Runner;

// run.json: everything needed to identify and repeat a run — code version, platform,
// the resolved config (loadable as a config file, with the effective seed filled in),
// model options, input checksums, solver outcome, stage timings and output locations.
internal sealed class RunManifest
{
    public const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        // Files for people to read: keep "+" in versions and non-ASCII text unescaped.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    private readonly List<(PipelineStage Stage, TimeSpan Elapsed)> _stages = [];

    public required AppConfig Config { get; init; }
    public required RunWorkspace Workspace { get; init; }
    public required int Seed { get; init; }
    public required DateTimeOffset StartedUtc { get; init; }

    // Summary of fraction_check.csv (FractionCheck.Summary), written as "fraction_check".
    public JsonObject? FractionCheck { get; set; }

    // Summary of the exact nested geometry (GeometryStage.Summary), written as "geometry".
    public JsonObject? Geometry { get; set; }

    // MismatchSearch.Result, written as "mismatch_search" when the search ran.
    public JsonObject? MismatchSearch { get; set; }

    // The Neper used and the syntax of its input files, written as "neper".
    public JsonObject? Neper { get; set; }

    // NeighbourCoupling.Result, written as "neighbour_coupling" when the coupled model ran.
    public JsonObject? NeighbourCoupling { get; set; }

    // What the lamella model steps after the solver did (Pipeline.ApplyLamellaModel), written
    // as "lamella_model" when any ran.
    public JsonObject? LamellaModel { get; set; }

    public void RecordStage(PipelineStage stage, TimeSpan elapsed) => _stages.Add((stage, elapsed));

    public string Write(
        SolverResult solver, IReadOnlyList<Cell> cells, IReadOnlyDictionary<string, string> outputs,
        TimeSpan duration)
    {
        var config = ConfigWriter.ToJson(Config with { Seed = Seed });
        var json = new JsonObject
        {
            ["schema_version"] = SchemaVersion,
            ["tessa_version"] = TessaVersion,
            ["run_id"] = Workspace.RunId,
            ["seed"] = Seed,
            ["seed_was_random"] = Config.Seed is null,
            ["started_utc"] = StartedUtc.ToString("O"),
            ["duration_seconds"] = Math.Round(duration.TotalSeconds, 3),
            ["platform"] = new JsonObject
            {
                ["os"] = RuntimeInformation.OSDescription,
                ["architecture"] = RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant(),
                ["dotnet"] = Environment.Version.ToString(),
                ["native_abi"] = FeretGeometry.EnsureNativeLibrary(),
            },
            ["model"] = ModelJson(Config.Model),
            ["config"] = config,
            ["inputs"] = new JsonArray(
                Input("tessellation_path", Config.TessellationPath),
                Input("orientation_sample_path", Config.OrientationSamplePath),
                Input("inner_cells_path", Config.InnerCellsPath)),
            ["solver"] = new JsonObject
            {
                ["backend"] = ConfigLoader.SolverBackendToString(solver.Backend),
                ["status"] = solver.Status,
                ["details"] = solver.Details,
            },
            ["counts"] = new JsonObject
            {
                ["cells"] = cells.Count,
                ["inner_cells"] = cells.Count(c => c.IsInner),
                ["twinned_cells"] = cells.Count(c => c.Lamellae.Count > 0),
                ["lamellae"] = cells.Sum(c => c.Lamellae.Count),
            },
            ["fraction_check"] = FractionCheck,
            ["geometry"] = Geometry,
            ["neper"] = Neper,
            ["stages"] = new JsonArray(_stages
                .Select(s => (JsonNode)new JsonObject
                {
                    ["stage"] = StageName(s.Stage),
                    ["seconds"] = Math.Round(s.Elapsed.TotalSeconds, 3),
                })
                .ToArray()),
            ["outputs"] = new JsonObject(outputs
                .Where(kv => kv.Value.Length > 0 && (File.Exists(kv.Value) || Directory.Exists(kv.Value)))
                .Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)Workspace.Relative(kv.Value)))),
        };

        if (MismatchSearch is not null)
            json["mismatch_search"] = MismatchSearch;
        if (NeighbourCoupling is not null)
            json["neighbour_coupling"] = NeighbourCoupling;
        if (LamellaModel is not null)
            json["lamella_model"] = LamellaModel;

        return Filesystem.WriteText(
            Path.Combine(Workspace.WorkspaceDir, "run.json"),
            json.ToJsonString(Indented) + "\n");
    }

    // Informational version, which includes the git commit of the build (e.g. 0.2.0+4a452f9…).
    public static string TessaVersion { get; } =
        typeof(RunManifest).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? "unknown";

    public static string StageName(PipelineStage stage) => stage switch
    {
        PipelineStage.ReadingInputs => "reading_inputs",
        PipelineStage.TwinningAnalysis => "twinning_analysis",
        PipelineStage.FeretGeometry => "feret_geometry",
        PipelineStage.PlacingLamellae => "placing_lamellae",
        PipelineStage.WritingResults => "writing_results",
        PipelineStage.ExactGeometry => "exact_geometry",
        PipelineStage.TwoScaleTessellation => "two_scale_tessellation",
        _ => throw new ArgumentOutOfRangeException(nameof(stage)),
    };

    private static JsonObject ModelJson(ModelOptions model)
    {
        var json = ConfigWriter.ModelToJson(model);
        json["is_reference_model"] = model.IsReferenceModel;
        return json;
    }

    private static JsonObject Input(string key, string path) => new()
    {
        ["key"] = key,
        ["path"] = path,
        ["sha256"] = Sha256(path),
    };

    private static string Sha256(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }
}
