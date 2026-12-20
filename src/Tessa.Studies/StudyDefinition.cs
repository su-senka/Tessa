using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tessa.Microstructure;

namespace Tessa.Studies;

// How the realizations of a study differ. Fixed (as in the paper's simulation set): the
// tessellation of the base config for every run; each realization draws a new orientation
// sample and a new run seed. Regenerate: each realization also generates a new tessellation
// (inner cells and neighbour matrix) from the thesis model.
public enum StudyGeometry { Fixed, Regenerate }

// One axis of the parameter grid: a config key (or model.<option>), or one of the study's
// own input keys (Aspect, SizeCorrelation), and its values.
public sealed record GridAxis(string Key, IReadOnlyList<JsonNode> Values)
{
    // The stretch of the regenerated tessellation (PglParameters.Aspect; "regenerate" only).
    public const string Aspect = "generation.aspect";

    // ρ of SizeOrientationCoupling, applied to each texture's orientation sample.
    public const string SizeCorrelation = "size_correlation";

    // Keys the study applies to its inputs instead of the run config.
    public bool IsInputKey => Key is Aspect or SizeCorrelation;

    // Short name used in run folder names.
    public string Label => Key switch
    {
        "macroscopic_strain" => "eps",
        "min_lamella_width" => "zeta1",
        "max_lamella_width" => "zeta2",
        "max_lamellae_per_cell" => "lmax",
        Aspect => "aspect",
        SizeCorrelation => "rho",
        _ when Key.StartsWith("model.", StringComparison.Ordinal) => Key[(Key.LastIndexOf('.') + 1)..],
        _ => Key,
    };
}

// A study: a base config, a grid over config keys and a number of realizations per grid
// point (study.json; see docs/06-studies.md). The study's folder is the one holding study.json.
public sealed record StudyDefinition
{
    public required string FilePath { get; init; }
    public required string BaseConfigPath { get; init; }
    public required JsonObject BaseConfig { get; init; }
    public required IReadOnlyList<GridAxis> Grid { get; init; }
    public required int Realizations { get; init; }
    public int? Seed { get; init; }
    public StudyGeometry Geometry { get; init; } = StudyGeometry.Fixed;
    public PglParameters Generation { get; init; } = new();
    public bool RunNeper { get; init; }
    public required JsonObject Source { get; init; }

    public string Directory => Path.GetDirectoryName(FilePath)!;
    public string Name => Path.GetFileName(Directory);
    public string BaseDirectory => Path.GetDirectoryName(BaseConfigPath)!;

    private static readonly HashSet<string> Keys =
        ["base_config", "realizations", "seed", "geometry", "grid", "generation", "neper", "description"];

    // Config keys the study sets itself.
    private static readonly HashSet<string> Reserved =
        ["seed", "target_path", "run_id", "run_workdir_policy", "orientation_sample_path"];

    private static readonly HashSet<string> GeneratedPaths = ["tessellation_path", "inner_cells_path", "neighbor_matrix_path"];

    public static StudyDefinition Load(string path)
    {
        path = Path.GetFullPath(path);
        if (!File.Exists(path)) throw new StudyException($"{path} does not exist.");
        JsonObject json;
        try
        {
            json = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
                   ?? throw new StudyException($"{path}: expected a JSON object.");
        }
        catch (JsonException ex)
        {
            throw new StudyException($"{path}: {ex.Message}", ex);
        }
        return Parse(json, path);
    }

    public static StudyDefinition Parse(JsonObject json, string path)
    {
        var errors = new List<string>();
        foreach (var key in json.Select(kv => kv.Key).Where(k => !Keys.Contains(k)))
            errors.Add($"unknown key '{key}' (allowed: {string.Join(", ", Keys.Order())})");

        string dir = Path.GetDirectoryName(path)!;
        string? baseConfigPath = null;
        JsonObject? baseConfig = null;
        if (json["base_config"]?.GetValueKind() != JsonValueKind.String)
            errors.Add("base_config: the path of the base config (relative to study.json) is required");
        else
        {
            baseConfigPath = Path.GetFullPath(Path.Combine(dir, json["base_config"]!.GetValue<string>()));
            if (!File.Exists(baseConfigPath)) errors.Add($"base_config: {baseConfigPath} does not exist");
            else
            {
                try { baseConfig = JsonNode.Parse(File.ReadAllText(baseConfigPath)) as JsonObject; }
                catch (JsonException ex) { errors.Add($"base_config: {ex.Message}"); }
                if (baseConfig is null && errors.Count == 0) errors.Add("base_config: expected a JSON object");
            }
        }

        int realizations = 0;
        if (json["realizations"] is not JsonValue r || !r.TryGetValue(out realizations) || realizations < 1)
            errors.Add("realizations: a positive integer is required");

        int? seed = null;
        if (json["seed"] is { } s)
        {
            if (s is JsonValue sv && sv.TryGetValue(out int si) && si >= 0) seed = si;
            else errors.Add("seed: a non-negative integer");
        }

        var geometry = StudyGeometry.Fixed;
        if (json["geometry"] is { } g)
        {
            switch (g.GetValueKind() == JsonValueKind.String ? g.GetValue<string>() : null)
            {
                case "fixed": geometry = StudyGeometry.Fixed; break;
                case "regenerate": geometry = StudyGeometry.Regenerate; break;
                default: errors.Add("geometry: \"fixed\" or \"regenerate\""); break;
            }
        }

        var grid = new List<GridAxis>();
        if (json["grid"] is { } gridNode)
        {
            if (gridNode is not JsonObject gridObject) errors.Add("grid: an object of config key → list of values");
            else
                foreach (var (key, values) in gridObject)
                {
                    if (Reserved.Contains(key))
                        errors.Add($"grid: {key} is set by the study and can't be varied");
                    else if (geometry == StudyGeometry.Regenerate && GeneratedPaths.Contains(key))
                        errors.Add($"grid: {key} is generated by the study (geometry \"regenerate\")");
                    else if (values is not JsonArray array || array.Count == 0)
                        errors.Add($"grid: {key} needs a non-empty list of values");
                    else if (array.Any(v => v is null))
                        errors.Add($"grid: {key} has a null value");
                    else if (array.Select(v => v!.ToJsonString()).Distinct().Count() != array.Count)
                        errors.Add($"grid: {key} lists a value twice");
                    else if (key == GridAxis.Aspect && geometry != StudyGeometry.Regenerate)
                        errors.Add($"grid: {key} needs \"geometry\": \"regenerate\"");
                    else if (key == GridAxis.Aspect && !array.All(v => v is JsonValue av && av.TryGetValue(out double a) && a > 0 && double.IsFinite(a)))
                        errors.Add($"grid: {key} values must be positive numbers");
                    else if (key == GridAxis.SizeCorrelation && !array.All(v => v is JsonValue av && av.TryGetValue(out double c) && c >= -1 && c <= 1))
                        errors.Add($"grid: {key} values must be numbers in [-1, 1]");
                    else
                        grid.Add(new GridAxis(key, array.Select(v => v!.DeepClone()).ToList()));
                }
        }

        var generation = new PglParameters();
        if (json["generation"] is { } gen)
        {
            if (geometry != StudyGeometry.Regenerate)
                errors.Add("generation: only used with \"geometry\": \"regenerate\"");
            else if (gen is not JsonObject genObject)
                errors.Add("generation: an object (intensity, mu, sigma, tolerance, aspect, axis)");
            else
            {
                double? Number(string key)
                {
                    if (genObject[key] is not { } v) return null;
                    if (v is JsonValue jv && jv.TryGetValue(out double d)) return d;
                    errors.Add($"generation.{key}: a number");
                    return null;
                }
                foreach (var key in genObject.Select(kv => kv.Key).Where(k => k is not ("intensity" or "mu" or "sigma" or "tolerance" or "aspect" or "axis")))
                    errors.Add($"generation: unknown key '{key}'");
                generation = generation with
                {
                    Intensity = Number("intensity") ?? generation.Intensity,
                    Mu = Number("mu") ?? generation.Mu,
                    Sigma = Number("sigma") ?? generation.Sigma,
                    VolumeTolerance = Number("tolerance") ?? generation.VolumeTolerance,
                    Aspect = Number("aspect") ?? generation.Aspect,
                };
                if (genObject["axis"] is { } axisNode)
                {
                    if (axisNode is JsonArray { Count: 3 } axis && axis.All(v => v is JsonValue av && av.TryGetValue(out double _)))
                        generation = generation with { Axis = axis.Select(v => v!.GetValue<double>()).ToArray() };
                    else
                        errors.Add("generation.axis: three numbers");
                }
                errors.AddRange(generation.Validate().Select(e => $"generation: {e}"));
            }
        }

        bool neper = false;
        if (json["neper"] is { } n && !(n is JsonValue nv && nv.TryGetValue(out neper)))
            errors.Add("neper: true or false");

        if (errors.Count > 0)
            throw new StudyException($"{path}:\n" + string.Join("\n", errors.Select(e => "- " + e)));

        return new StudyDefinition
        {
            FilePath = path,
            BaseConfigPath = baseConfigPath!,
            BaseConfig = baseConfig!,
            Grid = grid,
            Realizations = realizations,
            Seed = seed,
            Geometry = geometry,
            Generation = generation,
            RunNeper = neper,
            Source = (JsonObject)json.DeepClone(),
        };
    }

    // The grid points (the last axis varies fastest); one empty point without a grid.
    public IReadOnlyList<JsonNode[]> Points()
    {
        IEnumerable<JsonNode[]> points = [[]];
        foreach (var axis in Grid)
            points = points.SelectMany(p => axis.Values.Select(v => (JsonNode[])[.. p, v]));
        return points.ToList();
    }

    // Value as written in folder names: 0.15 → 0p15, -1 → m1, true → true.
    internal static string FolderValue(JsonNode value)
    {
        if (value.GetValueKind() == JsonValueKind.Array)
            return string.Join("-", value.AsArray().Select(v => v is null ? "null" : FolderValue(v)));
        string text = value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : value.ToJsonString();
        var chars = text.Select(c => c switch
        {
            '.' => 'p',
            '-' => 'm',
            _ when char.IsAsciiLetterOrDigit(c) => c,
            _ => '-',
        });
        return new string(chars.ToArray());
    }

    public static string Display(JsonNode value) => value.GetValueKind() == JsonValueKind.String
        ? value.GetValue<string>()
        : value.ToJsonString();

    internal static string Invariant(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);
}
