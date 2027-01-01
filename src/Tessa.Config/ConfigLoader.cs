using System.Text.Json;

namespace Tessa.Config;

public static class ConfigLoader
{
    // Keys that are still accepted but superseded, mapped to their replacement.
    private static readonly IReadOnlyDictionary<string, string> DeprecatedKeys =
        new Dictionary<string, string>
        {
            ["use_simul_annealing"] = "solver_backend",
        };

    // inputsMustExist: false accepts input paths (tessellation, inner cells, orientations,
    // neighbour matrix) that don't exist yet, e.g. for `tessa generate-inputs`.
    public static AppConfig LoadConfig(string configPath, ConfigOverrides? overrides = null, bool inputsMustExist = true)
    {
        var path = Path.GetFullPath(configPath);
        var data = ReadRawConfig(path);

        ApplyOverrides(data, overrides);

        try
        {
            return FromMapping(data, Path.GetDirectoryName(path)!, inputsMustExist);
        }
        catch (ConfigValidationException ex)
        {
            var detail = string.Join("\n", ex.Errors.Select(e => $"- {e}"));
            throw new ConfigException($"Config validation failed for {path}:\n{detail}", ex);
        }
    }

    // Validates and resolves a config held in memory (e.g. while it is being edited).
    // Relative paths resolve against baseDirectory. Throws ConfigException whose inner
    // ConfigValidationException lists every problem.
    public static AppConfig LoadFromJson(
        System.Text.Json.Nodes.JsonObject json, string baseDirectory, ConfigOverrides? overrides = null,
        bool inputsMustExist = true)
    {
        var data = json.ToDictionary(
            kv => kv.Key,
            kv => kv.Value is null ? JsonSerializer.SerializeToElement<object?>(null) : JsonSerializer.SerializeToElement(kv.Value));
        ApplyOverrides(data, overrides);
        try
        {
            return FromMapping(data, Path.GetFullPath(baseDirectory), inputsMustExist);
        }
        catch (ConfigValidationException ex)
        {
            throw new ConfigException("Config validation failed:\n" + string.Join("\n", ex.Errors.Select(e => $"- {e}")), ex);
        }
    }

    public static AppConfig ValidateConfigFile(string configPath) =>
        LoadConfig(configPath, overrides: null);

    private static Dictionary<string, JsonElement> ReadRawConfig(string path)
    {
        if (!File.Exists(path))
            throw new ConfigException($"Config file not found: {path}");

        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".json")
            throw new ConfigException($"Unsupported config format '{ext}'. Only JSON is supported.");

        JsonDocument doc;
        try
        {
            using var stream = File.OpenRead(path);
            doc = JsonDocument.Parse(stream);
        }
        catch (JsonException ex)
        {
            throw new ConfigException(
                $"Invalid JSON in {path} at line {ex.LineNumber}, position {ex.BytePositionInLine}: {ex.Message}",
                ex);
        }

        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            throw new ConfigException($"Top-level config must be a JSON object: {path}");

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

    internal static AppConfig FromMapping(Dictionary<string, JsonElement> data, string baseDir, bool inputsMustExist = true)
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
            "run_id", "solver_backend", "use_simul_annealing", "model",
            "critical_propensity_smallest_cell", "critical_propensity_largest_cell",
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

        foreach (var (key, replacement) in DeprecatedKeys)
        {
            if (data.ContainsKey(key))
                deprecationNotices.Add($"Config key '{key}' is deprecated; use '{replacement}' instead.");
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

        ModelOptions AsModelOptions()
        {
            if (!data.TryGetValue("model", out var el) || el.ValueKind == JsonValueKind.Null)
                return ModelOptions.Default;
            if (el.ValueKind != JsonValueKind.Object)
            {
                errors.Add("model: expected an object");
                return ModelOptions.Default;
            }

            var known = new[]
            {
                "exact_cell_volume", "full_precision_geometry", "canonical_normal_sign", "twin_variant_order", "placement_rules",
                "threshold_cells",
                "random_streams", "consistent_neper_export", "neper_regularization", "mismatch_search_sweeps", "mismatch_fluctuation_scale",
                "mismatch_cube_faces", "neighbour_coupling", "neighbour_coupling_strength", "neighbour_coupling_sweeps",
                "lamella_width_exponent", "lamellae",
            };
            var unknownModelKeys = el.EnumerateObject()
                .Select(p => p.Name)
                .Where(k => !known.Contains(k))
                .Order()
                .ToList();
            if (unknownModelKeys.Count > 0)
                errors.Add("model: unknown keys: " + string.Join(", ", unknownModelKeys));

            bool Flag(string key, bool absent = false)
            {
                if (!el.TryGetProperty(key, out var v)) return absent;
                if (v.ValueKind is JsonValueKind.True or JsonValueKind.False) return v.GetBoolean();
                errors.Add($"model.{key}: expected bool, got {KindName(v.ValueKind)}");
                return absent;
            }

            var variantOrder = TwinVariantOrder.Tessa;
            if (el.TryGetProperty("twin_variant_order", out var orderEl))
            {
                switch (orderEl.ValueKind == JsonValueKind.String ? orderEl.GetString()!.Trim() : null)
                {
                    case "tessa": variantOrder = TwinVariantOrder.Tessa; break;
                    case "lamella-2.2": variantOrder = TwinVariantOrder.Lamella22; break;
                    default: errors.Add("model.twin_variant_order: expected one of tessa, lamella-2.2"); break;
                }
            }

            var rules = PlacementRules.Tessa;
            if (el.TryGetProperty("placement_rules", out var rulesEl))
            {
                switch (rulesEl.ValueKind == JsonValueKind.String ? rulesEl.GetString()!.Trim() : null)
                {
                    case "tessa": rules = PlacementRules.Tessa; break;
                    case "lamella-2.2": rules = PlacementRules.Lamella22; break;
                    default: errors.Add("model.placement_rules: expected one of tessa, lamella-2.2"); break;
                }
            }

            var thresholdCells = ThresholdCells.Inner;
            if (el.TryGetProperty("threshold_cells", out var thresholdEl))
            {
                switch (thresholdEl.ValueKind == JsonValueKind.String ? thresholdEl.GetString()!.Trim() : null)
                {
                    case "inner": thresholdCells = ThresholdCells.Inner; break;
                    case "all": thresholdCells = ThresholdCells.All; break;
                    default: errors.Add("model.threshold_cells: expected one of inner, all"); break;
                }
            }

            var streams = RandomStreams.Shared;
            if (el.TryGetProperty("random_streams", out var streamsEl))
            {
                switch (streamsEl.ValueKind == JsonValueKind.String ? streamsEl.GetString()!.Trim() : null)
                {
                    case "shared": streams = RandomStreams.Shared; break;
                    case "per-grain": streams = RandomStreams.PerGrain; break;
                    default: errors.Add("model.random_streams: expected one of shared, per-grain"); break;
                }
            }

            int sweeps = 0;
            if (el.TryGetProperty("mismatch_search_sweeps", out var sweepsEl))
            {
                if (sweepsEl.ValueKind == JsonValueKind.Number && sweepsEl.TryGetInt32(out var n) && n >= 0)
                    sweeps = n;
                else
                    errors.Add("model.mismatch_search_sweeps: expected a whole number >= 0");
            }

            double fluctuationScale = 0;
            if (el.TryGetProperty("mismatch_fluctuation_scale", out var scaleEl))
            {
                if (scaleEl.ValueKind == JsonValueKind.Number && scaleEl.TryGetDouble(out var l) && l >= 0 && double.IsFinite(l))
                    fluctuationScale = l;
                else
                    errors.Add("model.mismatch_fluctuation_scale: expected a number >= 0");
            }

            var cubeFaces = MismatchCubeFaces.Free;
            if (el.TryGetProperty("mismatch_cube_faces", out var facesEl))
            {
                switch (facesEl.ValueKind == JsonValueKind.String ? facesEl.GetString()!.Trim() : null)
                {
                    case "free": cubeFaces = MismatchCubeFaces.Free; break;
                    case "periodic": cubeFaces = MismatchCubeFaces.Periodic; break;
                    case "frozen": cubeFaces = MismatchCubeFaces.Frozen; break;
                    case "keep-in-cube": cubeFaces = MismatchCubeFaces.KeepInCube; break;
                    default: errors.Add("model.mismatch_cube_faces: expected one of free, periodic, frozen, keep-in-cube"); break;
                }
            }

            var coupling = NeighbourCouplingKind.None;
            if (el.TryGetProperty("neighbour_coupling", out var couplingEl))
            {
                switch (couplingEl.ValueKind == JsonValueKind.String ? couplingEl.GetString()!.Trim() : null)
                {
                    case "none": coupling = NeighbourCouplingKind.None; break;
                    case "positions": coupling = NeighbourCouplingKind.Positions; break;
                    case "variants": coupling = NeighbourCouplingKind.Variants; break;
                    case "continuation": coupling = NeighbourCouplingKind.Continuation; break;
                    default: errors.Add("model.neighbour_coupling: expected one of none, positions, variants, continuation"); break;
                }
            }
            double strength = 0;
            if (el.TryGetProperty("neighbour_coupling_strength", out var strengthEl))
            {
                if (strengthEl.ValueKind == JsonValueKind.Number && strengthEl.TryGetDouble(out var t) && double.IsFinite(t))
                    strength = t;
                else
                    errors.Add("model.neighbour_coupling_strength: expected a number");
            }
            double widthExponent = ModelOptions.Default.LamellaWidthExponent;
            if (el.TryGetProperty("lamella_width_exponent", out var exponentEl))
            {
                if (exponentEl.ValueKind == JsonValueKind.Number && exponentEl.TryGetDouble(out var a) && a > 0 && a <= 2)
                    widthExponent = a;
                else
                    errors.Add("model.lamella_width_exponent: expected a number in (0, 2]");
            }
            int couplingSweeps = ModelOptions.Default.NeighbourCouplingSweeps;
            if (el.TryGetProperty("neighbour_coupling_sweeps", out var couplingSweepsEl))
            {
                if (couplingSweepsEl.ValueKind == JsonValueKind.Number && couplingSweepsEl.TryGetInt32(out var m) && m >= 1)
                    couplingSweeps = m;
                else
                    errors.Add("model.neighbour_coupling_sweeps: expected a whole number >= 1");
            }
            if (coupling != NeighbourCouplingKind.None && sweeps > 0)
                errors.Add("model.neighbour_coupling: can't be combined with mismatch_search_sweeps > 0");
            var lamellae = el.TryGetProperty("lamellae", out var lamellaeEl)
                ? LamellaOptionsJson.Parse(lamellaeEl, errors)
                : LamellaOptions.Default;

            return new ModelOptions
            {
                NeighbourCoupling = coupling,
                NeighbourCouplingStrength = strength,
                NeighbourCouplingSweeps = couplingSweeps,
                LamellaWidthExponent = widthExponent,
                Lamellae = lamellae,
                MismatchSearchSweeps = sweeps,
                MismatchCubeFaces = cubeFaces,
                MismatchFluctuationScale = fluctuationScale,
                ExactCellVolume = Flag("exact_cell_volume", absent: ModelOptions.Default.ExactCellVolume),
                ThresholdCells = thresholdCells,
                FullPrecisionGeometry = Flag("full_precision_geometry"),
                CanonicalNormalSign = Flag("canonical_normal_sign"),
                TwinVariantOrder = variantOrder,
                PlacementRules = rules,
                RandomStreams = streams,
                ConsistentNeperExport = Flag("consistent_neper_export"),
                NeperRegularization = Flag("neper_regularization"),
            };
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

        var criticalSmallest = AsFloat("critical_propensity_smallest_cell",
            defaultValue: AppConfig.DefaultCriticalPropensitySmallestCell);
        var criticalLargest = AsFloat("critical_propensity_largest_cell",
            defaultValue: AppConfig.DefaultCriticalPropensityLargestCell);
        foreach (var (fieldName, value) in new[]
        {
            ("critical_propensity_smallest_cell", criticalSmallest),
            ("critical_propensity_largest_cell", criticalLargest),
        })
        {
            if (!(value > 0 && value < 1)) errors.Add($"{fieldName}: must be > 0 and < 1");
        }

        // Lamella j uses growth_rates[j], so every possible lamella needs a rate.
        var growthRates = AsRates("growth_rates");
        if (growthRates.Count > 0 && maxLamellaePerCell > 0 && growthRates.Count < maxLamellaePerCell)
            errors.Add(
                $"growth_rates: needs at least max_lamellae_per_cell ({maxLamellaePerCell}) values, got {growthRates.Count}");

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
            OrientationSamplePath = AsPath("orientation_sample_path", mustExist: inputsMustExist),
            TessellationPath = AsPath("tessellation_path", mustExist: inputsMustExist),
            InnerCellsPath = AsPath("inner_cells_path", mustExist: inputsMustExist),
            TargetPath = AsPath("target_path", defaultValue: "./result", mustExist: false),
            ParamPath = AsPath("param_path", defaultValue: "./params"),
            NeighborMatrixPath = AsPath("neighbor_matrix_path", mustExist: inputsMustExist),
            MaxLamellaePerCell = maxLamellaePerCell,
            MinDistanceFromEndpoints = minDistanceFromEndpoints,
            MinDistanceAmongLamellae = minDistanceAmongLamellae,
            MinLamellaWidth = minLamellaWidth,
            MaxLamellaWidth = maxLamellaWidth,
            GrowthRates = growthRates,
            CriticalPropensitySmallestCell = criticalSmallest,
            CriticalPropensityLargestCell = criticalLargest,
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
            Model = AsModelOptions(),
            DeprecationNotices = deprecationNotices,
        };

        errors.AddRange(LamellaOptionsJson.Conflicts(config));
        if (errors.Count > 0)
            throw new ConfigValidationException(errors);

        return config;
    }

    public static string TwinVariantOrderToString(TwinVariantOrder order) => order switch
    {
        TwinVariantOrder.Tessa => "tessa",
        TwinVariantOrder.Lamella22 => "lamella-2.2",
        _ => throw new ArgumentOutOfRangeException(nameof(order))
    };

    public static string ThresholdCellsToString(ThresholdCells cells) => cells switch
    {
        ThresholdCells.Inner => "inner",
        ThresholdCells.All => "all",
        _ => throw new ArgumentOutOfRangeException(nameof(cells))
    };

    public static string PlacementRulesToString(PlacementRules rules) => rules switch
    {
        PlacementRules.Tessa => "tessa",
        PlacementRules.Lamella22 => "lamella-2.2",
        _ => throw new ArgumentOutOfRangeException(nameof(rules))
    };

    public static string NeighbourCouplingToString(NeighbourCouplingKind kind) => kind switch
    {
        NeighbourCouplingKind.None => "none",
        NeighbourCouplingKind.Positions => "positions",
        NeighbourCouplingKind.Variants => "variants",
        NeighbourCouplingKind.Continuation => "continuation",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };

    public static string MismatchCubeFacesToString(MismatchCubeFaces faces) => faces switch
    {
        MismatchCubeFaces.Free => "free",
        MismatchCubeFaces.Periodic => "periodic",
        MismatchCubeFaces.Frozen => "frozen",
        MismatchCubeFaces.KeepInCube => "keep-in-cube",
        _ => throw new ArgumentOutOfRangeException(nameof(faces))
    };

    public static string RandomStreamsToString(RandomStreams streams) => streams switch
    {
        RandomStreams.Shared => "shared",
        RandomStreams.PerGrain => "per-grain",
        _ => throw new ArgumentOutOfRangeException(nameof(streams))
    };

    public static string SolverBackendToString(SolverBackend sb) => sb switch
    {
        SolverBackend.Deterministic => "deterministic",
        SolverBackend.Annealing => "annealing",
        _ => throw new ArgumentOutOfRangeException(nameof(sb))
    };

    public static string RunWorkdirPolicyToString(RunWorkdirPolicy policy) => policy switch
    {
        RunWorkdirPolicy.RunsSubdir => "runs_subdir",
        RunWorkdirPolicy.TargetSubdir => "target_subdir",
        _ => throw new ArgumentOutOfRangeException(nameof(policy))
    };
}
