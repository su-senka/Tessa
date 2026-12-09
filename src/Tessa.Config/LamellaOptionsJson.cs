using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tessa.Config;

// Reads and writes the "lamellae" group of the "model" section (LamellaOptions). Errors are
// reported as "model.lamellae.<key>: …", the key path the desktop editor matches.
public static class LamellaOptionsJson
{
    private const string Prefix = "model.lamellae.";

    public static JsonObject ToJson(LamellaOptions options) => new()
    {
        ["spacing"] = SpacingToString(options.Spacing),
        ["spacing_jitter"] = options.SpacingJitter,
        ["cluster_count"] = options.ClusterCount,
        ["cluster_spread"] = options.ClusterSpread,
        ["count_law"] = CountLawToString(options.CountLaw),
        ["count_mean"] = options.CountMean,
        ["count_size_exponent"] = options.CountSizeExponent,
        ["band_count"] = options.BandCount,
        ["band_gap_ratio"] = options.BandGapRatio,
        ["nucleation"] = NucleationToString(options.Nucleation),
        ["termination_share"] = options.TerminationShare,
        ["termination_min_length"] = options.TerminationMinLength,
        ["termination_max_length"] = options.TerminationMaxLength,
        ["termination_compensation"] = options.TerminationCompensation == TerminationCompensation.Widen ? "widen" : "none",
        ["second_family_probability"] = options.SecondFamilyProbability,
        ["second_family_share"] = options.SecondFamilyShare,
        ["continuation_probability"] = options.ContinuationProbability,
        ["continuation_max_disorientation"] = options.ContinuationMaxDisorientation,
    };

    public static string CountLawToString(LamellaCountLaw law) => law switch
    {
        LamellaCountLaw.Reference => "reference",
        LamellaCountLaw.SizePower => "size-power",
        _ => throw new ArgumentOutOfRangeException(nameof(law)),
    };

    public static string NucleationToString(LamellaNucleation nucleation) => nucleation switch
    {
        LamellaNucleation.Uniform => "uniform",
        LamellaNucleation.Boundary => "boundary",
        LamellaNucleation.TripleJunction => "triple-junction",
        _ => throw new ArgumentOutOfRangeException(nameof(nucleation)),
    };

    public static string SpacingToString(LamellaSpacing spacing) => spacing switch
    {
        LamellaSpacing.Rsa => "rsa",
        LamellaSpacing.Regular => "regular",
        LamellaSpacing.Clustered => "clustered",
        _ => throw new ArgumentOutOfRangeException(nameof(spacing)),
    };

    internal static LamellaOptions Parse(JsonElement el, List<string> errors)
    {
        if (el.ValueKind == JsonValueKind.Null) return LamellaOptions.Default;
        if (el.ValueKind != JsonValueKind.Object)
        {
            errors.Add("model.lamellae: expected an object");
            return LamellaOptions.Default;
        }
        var reader = new Reader(el, errors);
        var unknown = el.EnumerateObject().Select(p => p.Name).Where(k => !Known.Contains(k)).Order().ToList();
        if (unknown.Count > 0)
            errors.Add("model.lamellae: unknown keys: " + string.Join(", ", unknown));

        var d = LamellaOptions.Default;
        return new LamellaOptions
        {
            Spacing = reader.Choice("spacing", d.Spacing,
                ("rsa", LamellaSpacing.Rsa), ("regular", LamellaSpacing.Regular), ("clustered", LamellaSpacing.Clustered)),
            SpacingJitter = reader.Number("spacing_jitter", d.SpacingJitter, 0, 1, "a number in [0, 1]"),
            ClusterCount = reader.Whole("cluster_count", d.ClusterCount, 1, "a whole number >= 1"),
            ClusterSpread = reader.Number("cluster_spread", d.ClusterSpread, 0, 1, "a number in (0, 1]", lowerOpen: true),
            CountLaw = reader.Choice("count_law", d.CountLaw,
                ("reference", LamellaCountLaw.Reference), ("size-power", LamellaCountLaw.SizePower)),
            CountMean = reader.Number("count_mean", d.CountMean, 1, 1000, "a number >= 1"),
            CountSizeExponent = reader.Number("count_size_exponent", d.CountSizeExponent, -3, 3, "a number in [-3, 3]"),
            BandCount = reader.Whole("band_count", d.BandCount, 1, "a whole number >= 1"),
            BandGapRatio = reader.Number("band_gap_ratio", d.BandGapRatio, 0, 100, "a number in (0, 100]", lowerOpen: true),
            Nucleation = reader.Choice("nucleation", d.Nucleation, ("uniform", LamellaNucleation.Uniform),
                ("boundary", LamellaNucleation.Boundary), ("triple-junction", LamellaNucleation.TripleJunction)),
            TerminationShare = reader.Number("termination_share", d.TerminationShare, 0, 1, "a number in [0, 1]"),
            TerminationMinLength = reader.Number("termination_min_length", d.TerminationMinLength, 0, 1, "a number in (0, 1]", lowerOpen: true),
            TerminationMaxLength = reader.Number("termination_max_length", d.TerminationMaxLength, 0, 1, "a number in (0, 1]", lowerOpen: true),
            TerminationCompensation = reader.Choice("termination_compensation", d.TerminationCompensation,
                ("widen", TerminationCompensation.Widen), ("none", TerminationCompensation.None)),
            SecondFamilyProbability = reader.Number("second_family_probability", d.SecondFamilyProbability, 0, 1, "a number in [0, 1]"),
            ContinuationProbability = reader.Number("continuation_probability", d.ContinuationProbability, 0, 1, "a number in [0, 1]"),
            ContinuationMaxDisorientation = reader.Number("continuation_max_disorientation", d.ContinuationMaxDisorientation, 0, 62.8,
                "a number of degrees in (0, 62.8]", lowerOpen: true),
            SecondFamilyShare = reader.Number("second_family_share", d.SecondFamilyShare, 0, 0.95, "a number in (0, 0.95]", lowerOpen: true),
        };
    }

    // Combinations the lamella options don't support, as validation errors.
    internal static IEnumerable<string> Conflicts(AppConfig config)
    {
        var o = config.Model.Lamellae;
        if (config.SolverBackend != SolverBackend.Deterministic && o.Spacing != LamellaSpacing.Rsa)
            yield return "model.lamellae.spacing: only the deterministic solver (solver_backend \"deterministic\") places lamellae this way";
        if (o.Nucleation != LamellaNucleation.Uniform && config.SolverBackend != SolverBackend.Deterministic)
            yield return "model.lamellae.nucleation: only the deterministic solver (solver_backend \"deterministic\") draws lamella positions from nucleation sites";
        if (o.Nucleation != LamellaNucleation.Uniform && o.Spacing == LamellaSpacing.Regular)
            yield return "model.lamellae.nucleation: needs spacing \"rsa\" or \"clustered\" (\"regular\" spacing doesn't draw positions)";
        if (o.TerminationMinLength > o.TerminationMaxLength)
            yield return "model.lamellae.termination_min_length: must be <= termination_max_length";
        if (o.TerminationShare > 0 && o.SecondFamilyProbability > 0)
            yield return "model.lamellae: termination_share and second_family_probability can't be combined yet (a matrix piece would be split along two normals)";
        if (o.ContinuationProbability > 0 && config.Model.MismatchSearchSweeps > 0)
            yield return "model.lamellae.continuation_probability: can't be combined with mismatch_search_sweeps > 0 (the search re-places lamellae)";
        if (o.ContinuationProbability > 0 && config.Model.NeighbourCoupling != NeighbourCouplingKind.None)
            yield return "model.lamellae.continuation_probability: can't be combined with neighbour_coupling (use one model of neighbour-aware lamellae)";
        if (o.HasPieces && config.Model.MismatchSearchSweeps > 0)
            yield return "model.lamellae: terminating lamellae and a second twin family can't be combined with mismatch_search_sweeps > 0 (the search re-places slabs)";
        if (o.HasPieces && config.Model.NeighbourCoupling != NeighbourCouplingKind.None)
            yield return "model.lamellae: terminating lamellae and a second twin family can't be combined with neighbour_coupling (it re-places slabs)";
        if (config.SolverBackend != SolverBackend.Deterministic && o.CountLaw != LamellaCountLaw.Reference)
            yield return "model.lamellae.count_law: only the deterministic solver (solver_backend \"deterministic\") draws the count this way";
    }

    private static readonly HashSet<string> Known =
    [
        "spacing", "spacing_jitter", "cluster_count", "cluster_spread",
        "count_law", "count_mean", "count_size_exponent", "band_count", "band_gap_ratio",
        "nucleation", "termination_share", "termination_min_length", "termination_max_length", "termination_compensation",
        "second_family_probability", "second_family_share", "continuation_probability", "continuation_max_disorientation",
    ];

    private sealed class Reader(JsonElement el, List<string> errors)
    {
        public T Choice<T>(string key, T fallback, params (string Name, T Value)[] choices)
        {
            if (!el.TryGetProperty(key, out var v)) return fallback;
            var name = v.ValueKind == JsonValueKind.String ? v.GetString()!.Trim() : null;
            foreach (var (n, value) in choices)
                if (n == name) return value;
            errors.Add($"{Prefix}{key}: expected one of {string.Join(", ", choices.Select(c => c.Name))}");
            return fallback;
        }

        public double Number(string key, double fallback, double min, double max, string expected, bool lowerOpen = false)
        {
            if (!el.TryGetProperty(key, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetDouble(out var x) && double.IsFinite(x)
                && (lowerOpen ? x > min : x >= min) && x <= max)
                return x;
            errors.Add($"{Prefix}{key}: expected {expected}");
            return fallback;
        }

        public int Whole(string key, int fallback, int min, string expected)
        {
            if (!el.TryGetProperty(key, out var v)) return fallback;
            if (v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var n) && n >= min)
                return n;
            errors.Add($"{Prefix}{key}: expected {expected}");
            return fallback;
        }
    }
}
