using System.Text.Json;

namespace Tessa.Config;

public static class ConfigLoader
{
    private sealed record DeprecatedFieldPolicy(
        string Key,
        string Replacement,
        string FirstWarningVersion,
        string RemovalVersion);

    private static readonly IReadOnlyDictionary<string, DeprecatedFieldPolicy> DeprecatedFields =
        new Dictionary<string, DeprecatedFieldPolicy>
        {
            ["use_simul_annealing"] = new("use_simul_annealing", "solver_backend", "0.1.0", "0.3.0")
        };

    public static AppConfig LoadConfig(
        string configPath,
        ConfigOverrides? overrides = null,
        DeprecationPhase? deprecationPhase = null)
    {
        var path = Path.GetFullPath(configPath);
        var data = ReadRawConfig(path);
        var phase = ResolveDeprecationPhase(deprecationPhase);

        ApplyOverrides(data, overrides);

        try
        {
            return FromMapping(data, Path.GetDirectoryName(path)!, phase);
        }
        catch (ConfigValidationError ex)
        {
            var detail = string.Join("\n", ex.Errors.Select(e => $"- {e}"));
            throw new ConfigError($"Config validation failed for {path}:\n{detail}", ex);
        }
    }

    public static AppConfig ValidateConfigFile(
        string configPath,
        DeprecationPhase? deprecationPhase = null)
        => LoadConfig(configPath, overrides: null, deprecationPhase: deprecationPhase);

    public static DeprecationPhase ResolveDeprecationPhase(
        DeprecationPhase? explicit_ = null,
        IReadOnlyDictionary<string, string>? env = null)
    {
        if (explicit_ is not null)
            return explicit_.Value;

        var environment = env ?? (IReadOnlyDictionary<string, string>)
            System.Environment.GetEnvironmentVariables().Cast<System.Collections.DictionaryEntry>()
                .ToDictionary(e => (string)e.Key, e => (string?)e.Value ?? "");

        environment.TryGetValue("TESSA_DEPRECATION_PHASE", out var raw);
        raw = (raw ?? "N").Trim();

        return raw switch
        {
            "N" => DeprecationPhase.N,
            "N+1" => DeprecationPhase.NPlusOne,
            "N+2" => DeprecationPhase.NPlusTwo,
            _ => throw new ConfigError(
                "Invalid deprecation phase in TESSA_DEPRECATION_PHASE; expected one of N, N+1, N+2")
        };
    }

    private static Dictionary<string, JsonElement> ReadRawConfig(string path)
    {
        if (!File.Exists(path))
            throw new ConfigError($"Config file not found: {path}");

        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".json")
            throw new ConfigError($"Unsupported config format '{ext}'. Only JSON is supported.");

        JsonDocument doc;
        try
        {
            using var stream = File.OpenRead(path);
            doc = JsonDocument.Parse(stream);
        }
        catch (JsonException ex)
        {
            throw new ConfigError(
                $"Invalid JSON in {path} at line {ex.LineNumber}, position {ex.BytePositionInLine}: {ex.Message}",
                ex);
        }

        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new ConfigError($"Top-level config must be a JSON object: {path}");

        return doc.RootElement.EnumerateObject()
            .ToDictionary(p => p.Name, p => p.Value.Clone());
    }

    private static void ApplyOverrides(Dictionary<string, JsonElement> data, ConfigOverrides? overrides)
    {
        if (overrides is null) return;

        if (overrides.Seed is int seed)
            data["seed"] = JsonSerializer.SerializeToElement(seed);
        if (overrides.RunId is string runId)
            data["run_id"] = JsonSerializer.SerializeToElement(runId);
        if (overrides.RunWorkdirPolicy is RunWorkdirPolicy rwp)
            data["run_workdir_policy"] = JsonSerializer.SerializeToElement(RunWorkdirPolicyToString(rwp));
        if (overrides.SolverBackend is SolverBackend sb)
            data["solver_backend"] = JsonSerializer.SerializeToElement(SolverBackendToString(sb));
    }

    internal static AppConfig FromMapping(
        Dictionary<string, JsonElement> data,
        string baseDir,
        DeprecationPhase phase)
    {
        var errors = new List<string>();
        var deprecationNotices = new List<string>();

        var required = new HashSet<string>
        {
            "macroscopic_strain", "orientation_sample_path", "tessellation_path",
            "inner_cells_path", "max_lamellae_per_cell", "min_distance_from_endpoints",
            "min_distance_among_lamellae", "min_lamella_width", "max_lamella_width",
            "growth_rates", "kappa", "us", "vs", "use_moving_average", "neighbor_matrix_path"
        };
        var optional = new HashSet<string>
        {
            "target_path", "param_path", "strain", "seed", "run_workdir_policy",
            "run_id", "solver_backend", "use_simul_annealing"
        };

        var unknown = data.Keys
            .Where(k => !required.Contains(k) && !optional.Contains(k))
            .OrderBy(k => k)
            .ToList();
        if (unknown.Count > 0)
            errors.Add("Unknown config keys: " + string.Join(", ", unknown));

        var missing = required
            .Where(k => !data.ContainsKey(k))
            .OrderBy(k => k)
            .ToList();
        if (missing.Count > 0)
            errors.Add("Missing required keys: " + string.Join(", ", missing));

        foreach (var (key, policy) in DeprecatedFields)
        {
            if (!data.ContainsKey(key)) continue;

            if (phase is DeprecationPhase.N or DeprecationPhase.NPlusOne)
            {
                var details =
                    $"Deprecated config key '{policy.Key}' detected. " +
                    $"Use '{policy.Replacement}' instead. " +
                    $"First warned in {policy.FirstWarningVersion}, " +
                    $"removal planned for {policy.RemovalVersion}.";
                if (phase == DeprecationPhase.NPlusOne)
                    details += " This key will fail validation in the next deprecation stage.";
                deprecationNotices.Add(details);
            }
            else if (phase == DeprecationPhase.NPlusTwo)
            {
                errors.Add(
                    $"{policy.Key}: removed in deprecation stage N+2; " +
                    $"use '{policy.Replacement}' instead");
            }
        }

        // ---- type-coercion helpers (mirror Python's as_* nested functions) ----

        static string KindName(JsonValueKind kind) => kind switch
        {
            JsonValueKind.True or JsonValueKind.False => "bool",
            JsonValueKind.Number => "number",
            JsonValueKind.String => "string",
            JsonValueKind.Array => "list",
            JsonValueKind.Object => "dict",
            JsonValueKind.Null => "null",
            _ => kind.ToString().ToLowerInvariant()
        };

        double AsFloat(string name, double? defaultValue = null)
        {
            if (!data.TryGetValue(name, out var el))
            {
                if (defaultValue is null) { errors.Add($"{name}: missing value"); return 0.0; }
                return defaultValue.Value;
            }
            if (el.ValueKind == JsonValueKind.Number) return el.GetDouble();
            errors.Add($"{name}: expected number, got {KindName(el.ValueKind)}");
            return 0.0;
        }

        int AsInt(string name, int? defaultValue = null)
        {
            if (!data.TryGetValue(name, out var el))
            {
                if (defaultValue is null) { errors.Add($"{name}: missing value"); return 0; }
                return defaultValue.Value;
            }
            if (el.ValueKind is JsonValueKind.True or JsonValueKind.False)
            {
                errors.Add($"{name}: expected integer, got bool");
                return 0;
            }
            if (el.ValueKind == JsonValueKind.Number)
            {
                if (el.TryGetInt32(out int iv)) return iv;
                double d = el.GetDouble();
                if (d == Math.Floor(d) && !double.IsInfinity(d) && d >= int.MinValue && d <= int.MaxValue)
                    return (int)d;
            }
            errors.Add($"{name}: expected integer, got {KindName(el.ValueKind)}");
            return 0;
        }

        bool AsBool(string name, bool? defaultValue = null)
        {
            if (!data.TryGetValue(name, out var el))
            {
                if (defaultValue is null) { errors.Add($"{name}: missing value"); return false; }
                return defaultValue.Value;
            }
            if (el.ValueKind == JsonValueKind.True) return true;
            if (el.ValueKind == JsonValueKind.False) return false;
            errors.Add($"{name}: expected bool, got {KindName(el.ValueKind)}");
            return false;
        }

        string AsStr(string name, string? defaultValue = null)
        {
            if (!data.TryGetValue(name, out var el))
            {
                if (defaultValue is null) { errors.Add($"{name}: missing value"); return ""; }
                return defaultValue;
            }
            if (el.ValueKind == JsonValueKind.String && el.GetString()!.Trim().Length > 0)
                return el.GetString()!;
            errors.Add($"{name}: expected non-empty string");
            return "";
        }

        string? AsOptionalStr(string name, string? defaultValue = null)
        {
            if (!data.TryGetValue(name, out var el)) return defaultValue;
            if (el.ValueKind == JsonValueKind.Null) return null;
            if (el.ValueKind == JsonValueKind.String)
            {
                var v = el.GetString()!.Trim();
                if (v.Length > 0) return v;
            }
            errors.Add($"{name}: expected non-empty string");
            return null;
        }

        List<double> AsVec3(string name, List<double>? defaultValue = null)
        {
            if (!data.TryGetValue(name, out var el))
            {
                if (defaultValue is null) { errors.Add($"{name}: missing value"); return [0.0, 0.0, 0.0]; }
                return defaultValue;
            }
            if (el.ValueKind != JsonValueKind.Array || el.GetArrayLength() != 3)
            {
                errors.Add($"{name}: expected list of 3 numbers");
                return [0.0, 0.0, 0.0];
            }
            var parsed = new List<double>(3);
            int i = 0;
            foreach (var item in el.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Number)
                    parsed.Add(item.GetDouble());
                else
                {
                    errors.Add($"{name}[{i}]: expected number");
                    parsed.Add(0.0);
                }
                i++;
            }
            return parsed;
        }

        List<double> AsRates(string name)
        {
            if (!data.TryGetValue(name, out var el) ||
                el.ValueKind != JsonValueKind.Array || el.GetArrayLength() == 0)
            {
                errors.Add($"{name}: expected non-empty list of numbers");
                return [];
            }
            var parsed = new List<double>();
            int i = 0;
            foreach (var item in el.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Number)
                {
                    errors.Add($"{name}[{i}]: expected number");
                    i++;
                    continue;
                }
                double val = item.GetDouble();
                if (val <= 0) errors.Add($"{name}[{i}]: must be > 0");
                parsed.Add(val);
                i++;
            }
            return parsed;
        }

        string AsPath(string name, string? defaultValue = null, bool mustExist = true)
        {
            string? raw;
            if (data.TryGetValue(name, out var el))
            {
                if (el.ValueKind == JsonValueKind.Null)
                {
                    errors.Add($"{name}: missing path");
                    return baseDir;
                }
                if (el.ValueKind != JsonValueKind.String || el.GetString()!.Trim().Length == 0)
                {
                    errors.Add($"{name}: expected path string");
                    return baseDir;
                }
                raw = el.GetString()!;
            }
            else
            {
                raw = defaultValue;
            }

            if (raw is null)
            {
                errors.Add($"{name}: missing path");
                return baseDir;
            }

            var candidate = Path.IsPathRooted(raw) ? raw : Path.GetFullPath(raw, baseDir);
            if (mustExist && !File.Exists(candidate) && !Directory.Exists(candidate))
                errors.Add($"{name}: path does not exist: {candidate}");
            return candidate;
        }

        RunWorkdirPolicy AsWorkdirPolicy()
        {
            if (!data.TryGetValue("run_workdir_policy", out var el))
                return RunWorkdirPolicy.RunsSubdir;
            if (el.ValueKind != JsonValueKind.String)
            {
                errors.Add("run_workdir_policy: expected string");
                return RunWorkdirPolicy.RunsSubdir;
            }
            var policy = el.GetString()!.Trim();
            if (policy == "runs_subdir") return RunWorkdirPolicy.RunsSubdir;
            if (policy == "target_subdir") return RunWorkdirPolicy.TargetSubdir;
            errors.Add("run_workdir_policy: expected one of runs_subdir, target_subdir");
            return RunWorkdirPolicy.RunsSubdir;
        }

        SolverBackend AsSolverBackend(bool useSa)
        {
            var fallback = useSa ? SolverBackend.Annealing : SolverBackend.Deterministic;
            if (!data.TryGetValue("solver_backend", out var el)) return fallback;
            if (el.ValueKind != JsonValueKind.String)
            {
                errors.Add("solver_backend: expected string");
                return fallback;
            }
            var backend = el.GetString()!.Trim();
            if (backend == "deterministic") return SolverBackend.Deterministic;
            if (backend == "annealing") return SolverBackend.Annealing;
            errors.Add("solver_backend: expected one of annealing, deterministic");
            return fallback;
        }

        // ---- field parsing ----

        var macroscopicStrain = AsFloat("macroscopic_strain");
        var maxLamellaePerCell = AsInt("max_lamellae_per_cell");
        var minDistanceFromEndpoints = AsFloat("min_distance_from_endpoints");
        var minDistanceAmongLamellae = AsFloat("min_distance_among_lamellae");
        var minLamellaWidth = AsFloat("min_lamella_width");
        var maxLamellaWidth = AsFloat("max_lamella_width");

        if (maxLamellaePerCell <= 0)
            errors.Add("max_lamellae_per_cell: must be > 0");
        foreach (var (fieldName, value) in new[]
        {
            ("min_distance_from_endpoints", minDistanceFromEndpoints),
            ("min_distance_among_lamellae", minDistanceAmongLamellae),
            ("min_lamella_width", minLamellaWidth),
            ("max_lamella_width", maxLamellaWidth),
        })
        {
            if (value <= 0) errors.Add($"{fieldName}: must be > 0");
        }

        if (maxLamellaWidth < minLamellaWidth)
            errors.Add("max_lamella_width: must be >= min_lamella_width");

        // seed: absent or null JSON → null; otherwise parse as int with >= 0 check
        int? seedValue = null;
        if (data.TryGetValue("seed", out var seedEl) && seedEl.ValueKind != JsonValueKind.Null)
        {
            seedValue = AsInt("seed");
            if (seedValue < 0) errors.Add("seed: must be >= 0");
        }

        var useSimulAnnealing = AsBool("use_simul_annealing", defaultValue: true);

        var config = new AppConfig
        {
            MacroscopicStrain = macroscopicStrain,
            OrientationSamplePath = AsPath("orientation_sample_path"),
            TessellationPath = AsPath("tessellation_path"),
            InnerCellsPath = AsPath("inner_cells_path"),
            TargetPath = AsPath("target_path", defaultValue: "./result", mustExist: false),
            ParamPath = AsPath("param_path", defaultValue: "./params"),
            NeighborMatrixPath = AsPath("neighbor_matrix_path"),
            MaxLamellaePerCell = maxLamellaePerCell,
            MinDistanceFromEndpoints = minDistanceFromEndpoints,
            MinDistanceAmongLamellae = minDistanceAmongLamellae,
            MinLamellaWidth = minLamellaWidth,
            MaxLamellaWidth = maxLamellaWidth,
            GrowthRates = AsRates("growth_rates"),
            Kappa = AsFloat("kappa", defaultValue: 0.0),
            Us = AsVec3("us", defaultValue: [0.0, 0.0, 1.0]),
            Vs = AsVec3("vs", defaultValue: [1.0, 1.0, 1.0]),
            UseMovingAverage = AsBool("use_moving_average", defaultValue: false),
            UseSimulAnnealing = useSimulAnnealing,
            SolverBackend = AsSolverBackend(useSimulAnnealing),
            Strain = AsStr("strain", defaultValue: "StrainSymGLTwin"),
            Seed = seedValue,
            RunWorkdirPolicy = AsWorkdirPolicy(),
            RunId = AsOptionalStr("run_id", defaultValue: null),
            DeprecationNotices = deprecationNotices,
        };

        if (errors.Count > 0)
            throw new ConfigValidationError(errors);

        return config;
    }

    private static string SolverBackendToString(SolverBackend sb) => sb switch
    {
        SolverBackend.Deterministic => "deterministic",
        SolverBackend.Annealing => "annealing",
        _ => throw new ArgumentOutOfRangeException(nameof(sb))
    };

    private static string RunWorkdirPolicyToString(RunWorkdirPolicy policy) => policy switch
    {
        RunWorkdirPolicy.RunsSubdir => "runs_subdir",
        RunWorkdirPolicy.TargetSubdir => "target_subdir",
        _ => throw new ArgumentOutOfRangeException(nameof(policy))
    };
}
