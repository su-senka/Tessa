using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using Tessa.Config;
using Tessa.Design.Localization;

namespace Tessa.Desktop.ViewModels;

public enum FieldKind { Number, WholeNumber, OptionalInteger, Text, OptionalText, File, Folder, Toggle, Choice, NumberList, Vector }

public sealed record ChoiceOption(string Value, string Label);

// One editable config key. The text the user typed is kept as-is; it is written to the
// JSON on every change and the loader's validation message for the key is shown inline.
public sealed partial class ConfigField : ObservableObject
{
    private readonly ConfigEditorViewModel _owner;

    public ConfigField(ConfigEditorViewModel owner, string key, string label, FieldKind kind,
        string? help = null, IReadOnlyList<ChoiceOption>? choices = null, string? placeholder = null)
    {
        _owner = owner;
        Key = key;
        Label = label;
        Kind = kind;
        Help = help;
        Choices = choices ?? [];
        Placeholder = placeholder;
    }

    public string Key { get; }
    public string Label { get; }
    public FieldKind Kind { get; }
    public string? Help { get; }
    public string? Placeholder { get; }
    public IReadOnlyList<ChoiceOption> Choices { get; }

    public bool IsTextLike => Kind is not (FieldKind.Toggle or FieldKind.Choice);
    public bool IsNumeric => Kind is FieldKind.Number or FieldKind.WholeNumber or FieldKind.OptionalInteger;
    public bool IsPath => Kind is FieldKind.File or FieldKind.Folder;
    public bool HasError => Error is not null;

    [ObservableProperty] private string _text = "";
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private ChoiceOption? _selectedChoice;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasError))] private string? _error;

    internal bool Loading { get; set; }

    partial void OnTextChanged(string value) { if (!Loading) _owner.FieldChanged(this); }
    partial void OnIsCheckedChanged(bool value) { if (!Loading) _owner.FieldChanged(this); }
    partial void OnSelectedChoiceChanged(ChoiceOption? value) { if (!Loading) _owner.FieldChanged(this); }

    // JSON value for the current input, or null to remove the key.
    internal JsonNode? ToJson()
    {
        string t = Text.Trim();
        switch (Kind)
        {
            case FieldKind.Toggle: return JsonValue.Create(IsChecked);
            case FieldKind.Choice: return SelectedChoice is null ? null : JsonValue.Create(SelectedChoice.Value);
            case FieldKind.Number:
                return double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? JsonValue.Create(d)
                    : t.Length == 0 ? null : JsonValue.Create(t);
            case FieldKind.WholeNumber:
            case FieldKind.OptionalInteger:
                return int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) ? JsonValue.Create(i)
                    : t.Length == 0 ? null : JsonValue.Create(t);
            case FieldKind.NumberList:
            case FieldKind.Vector:
                var parts = t.Split([',', ' ', ';'], StringSplitOptions.RemoveEmptyEntries);
                var values = parts.Select(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? (JsonNode?)v : p).ToArray();
                return t.Length == 0 ? null : new JsonArray(values);
            default:
                return t.Length == 0 ? null : JsonValue.Create(Text);
        }
    }

    internal void Load(JsonNode? node)
    {
        Loading = true;
        try
        {
            switch (Kind)
            {
                case FieldKind.Toggle:
                    IsChecked = node is JsonValue v && v.TryGetValue<bool>(out var b) && b;
                    break;
                case FieldKind.Choice:
                    var s = node?.GetValueKind() == JsonValueKind.String ? node.GetValue<string>() : null;
                    SelectedChoice = Choices.FirstOrDefault(c => c.Value == s) ?? (Choices.Count > 0 ? Choices[0] : null);
                    break;
                case FieldKind.NumberList:
                    Text = node is JsonArray a ? string.Join(", ", a.Select(Format)) : "";
                    break;
                case FieldKind.Vector:
                    Text = node is JsonArray vec ? string.Join(" ", vec.Select(Format)) : "";
                    break;
                default:
                    Text = node is null ? "" : Format(node);
                    break;
            }
        }
        finally
        {
            Loading = false;
        }
    }

    private static string Format(JsonNode? node) => node switch
    {
        null => "",
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        JsonValue v when v.GetValueKind() == JsonValueKind.Number => v.GetValue<double>().ToString("R", CultureInfo.InvariantCulture),
        _ => node.ToJsonString(),
    };
}

public sealed record ConfigSection(string Title, string? Footer, IReadOnlyList<ConfigField> Fields);

// An open config document: the JSON as written by the user, its validated form, and the
// fields that edit it.
public sealed partial class ConfigEditorViewModel : ObservableObject
{
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    private JsonObject _json = [];
    private readonly Dictionary<string, ConfigField> _byKey = new(StringComparer.Ordinal);

    public ObservableCollection<ConfigSection> Sections { get; } = [];
    public ObservableCollection<string> GeneralErrors { get; } = [];
    public ObservableCollection<string> Notices { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(DisplayName), nameof(HasFile))] private string? _filePath;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(DisplayName))] private bool _isDirty;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsValid), nameof(ErrorCount))] private AppConfig? _config;
    [ObservableProperty] private string _baseDirectory = Environment.CurrentDirectory;

    public ConfigEditorViewModel()
    {
        BuildSections();
    }

    public bool HasFile => FilePath is not null;
    public bool IsValid => Config is not null;
    public int ErrorCount => GeneralErrors.Count + _byKey.Values.Count(f => f.HasError);
    public string DisplayName => (FilePath is null ? L.T("Untitled config") : Path.GetFileName(FilePath)) + (IsDirty ? L.T(" — Edited") : "");

    public event EventHandler? Validated;

    public ConfigField? Field(string key) => _byKey.GetValueOrDefault(key);

    public void Load(string path)
    {
        var json = JsonNode.Parse(File.ReadAllText(path)) as JsonObject
            ?? throw new ConfigException(L.F("{0} is not a JSON object.", path));
        Load(json, Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetFullPath(path));
    }

    // filePath null: an unsaved document (e.g. the config of an earlier run).
    public void Load(JsonObject json, string baseDirectory, string? filePath)
    {
        _json = (JsonObject)json.DeepClone();
        BaseDirectory = baseDirectory;
        FilePath = filePath;
        foreach (var field in _byKey.Values)
            field.Load(Get(field.Key));
        IsDirty = false;
        Validate();
    }

    public void Save(string path)
    {
        File.WriteAllText(path, _json.ToJsonString(Indented) + "\n");
        FilePath = Path.GetFullPath(path);
        BaseDirectory = Path.GetDirectoryName(FilePath)!;
        IsDirty = false;
        Validate();
    }

    // Relative paths are resolved against the config's folder, so a document saved
    // elsewhere keeps pointing at the same files.
    public string ResolvePath(string text) =>
        Path.IsPathRooted(text) ? text : Path.GetFullPath(text, BaseDirectory);

    internal void FieldChanged(ConfigField field)
    {
        Set(field.Key, field.ToJson());
        IsDirty = true;
        Validate();
    }

    private void Validate()
    {
        foreach (var f in _byKey.Values) f.Error = null;
        GeneralErrors.Clear();
        Notices.Clear();
        try
        {
            Config = ConfigLoader.LoadFromJson(_json, BaseDirectory);
            foreach (var notice in Config.DeprecationNotices) Notices.Add(notice);
        }
        catch (ConfigException ex)
        {
            Config = null;
            var errors = ex.InnerException is ConfigValidationException validation ? validation.Errors : [ex.Message];
            foreach (var error in errors)
            {
                var key = error.Split(':')[0].Trim();
                var bracket = key.IndexOf('[');
                if (bracket > 0) key = key[..bracket];
                if (_byKey.TryGetValue(key, out var field))
                    field.Error = Humanize(error[(error.IndexOf(':') + 1)..].Trim());
                else
                    GeneralErrors.Add(error);
            }
        }
        OnPropertyChanged(nameof(ErrorCount));
        Validated?.Invoke(this, EventArgs.Empty);
    }

    private static string Humanize(string message) =>
        message.Length == 0 ? message : char.ToUpperInvariant(message[0]) + message[1..] + (message.EndsWith('.') ? "" : ".");

    private JsonNode? Get(string key) => ConfigPath.Get(_json, key);

    private void Set(string key, JsonNode? value) => ConfigPath.Set(_json, key, value);

    private void BuildSections()
    {
        ConfigField F(string key, string label, FieldKind kind, string? help = null,
            IReadOnlyList<ChoiceOption>? choices = null, string? placeholder = null)
        {
            var field = new ConfigField(this, key, label, kind, help, choices, placeholder);
            _byKey[key] = field;
            return field;
        }

        Sections.Add(new ConfigSection(L.T("Loading"), null,
        [
            F("macroscopic_strain", L.T("Macroscopic strain"), FieldKind.Number, L.T("Applied strain ε along the loading direction [0 0 1].")),
            F("solver_backend", L.T("Lamella placement"), FieldKind.Choice, null,
                [new("deterministic", L.T("Deterministic")), new("annealing", L.T("Simulated annealing"))]),
            F("seed", L.T("Random seed"), FieldKind.OptionalInteger, L.T("Leave empty for a random seed; run.json records the seed used."), placeholder: L.T("Random")),
        ]));
        Sections.Add(new ConfigSection(L.T("Lamellae"),
            L.T("Widths and distances are fractions of each grain's Feret length along its twinning normal."),
        [
            F("max_lamellae_per_cell", L.T("Maximum per grain"), FieldKind.WholeNumber),
            F("min_lamella_width", L.T("Minimum half-width"), FieldKind.Number),
            F("max_lamella_width", L.T("Maximum half-width"), FieldKind.Number),
            F("min_distance_from_endpoints", L.T("Distance from grain boundary"), FieldKind.Number),
            F("min_distance_among_lamellae", L.T("Distance between lamellae"), FieldKind.Number),
            F("growth_rates", L.T("Growth rates"), FieldKind.NumberList, L.T("One rate θ per lamella (comma-separated)."), placeholder: "1.0, 1.2, 1.2"),
            F("critical_propensity_smallest_cell", L.T("Twinning threshold, smallest grain"), FieldKind.Number,
                L.T("Critical propensity ψ of the smallest grain; other grains are interpolated by the Hall–Petch function."), placeholder: "0.4"),
            F("critical_propensity_largest_cell", L.T("Twinning threshold, largest grain"), FieldKind.Number,
                L.T("Critical propensity ψ of the largest grain."), placeholder: "0.2"),
        ]));
        Sections.Add(new ConfigSection(L.T("Inputs"), L.T("Relative paths are resolved against the config file's folder."),
        [
            F("tessellation_path", L.T("Tessellation"), FieldKind.File, L.T("Generators and Laguerre weights: “id x y z r” per line.")),
            F("orientation_sample_path", L.T("Orientations"), FieldKind.File, L.T("Bunge Euler angles (radians), one grain per line.")),
            F("inner_cells_path", L.T("Inner grains"), FieldKind.File, L.T("1-based ids of grains away from the boundary.")),
            F("neighbor_matrix_path", L.T("Neighbour matrix"), FieldKind.File),
            F("param_path", L.T("Material data"), FieldKind.Folder),
        ]));
        Sections.Add(new ConfigSection(L.T("Orientation sampling"),
            L.T("Used by Orientation Sampling to generate an orientation file for these grains."),
        [
            F("kappa", L.T("Texture strength κ"), FieldKind.Number),
            F("us", L.T("Crystal direction u"), FieldKind.Vector, placeholder: "0 0 1"),
            F("vs", L.T("Sample direction v"), FieldKind.Vector, placeholder: "1 1 1"),
            F("use_moving_average", L.T("Average over neighbours"), FieldKind.Toggle),
        ]));
        Sections.Add(new ConfigSection(L.T("Model"),
            L.T("The defaults are the reference model. Changes are recorded in run.json."),
        [
            F("model.exact_cell_volume", L.T("Exact grain volumes"), FieldKind.Toggle, L.T("Use voro++'s exact volume and all 101 volume-function samples.")),
            F("model.full_precision_geometry", L.T("Full-precision geometry"), FieldKind.Toggle, L.T("Don't round Feret values to 6 significant digits.")),
            F("model.canonical_normal_sign", L.T("Canonical normal sign"), FieldKind.Toggle, L.T("First non-zero component of each twinning normal positive.")),
            F("model.twin_variant_order", L.T("Twin variant order"), FieldKind.Choice,
                L.T("Decides the sign of each twinning normal. The original order reproduces the paper's normals and Feret intervals."),
                [new("tessa", L.T("Tessa (reference)")), new("lamella-2.2", L.T("Original Lamella 2.2"))]),
            F("model.placement_rules", L.T("Placement rules"), FieldKind.Choice, null,
                [new("tessa", L.T("Tessa (reference)")), new("lamella-2.2", L.T("Original Lamella 2.2"))]),
            F("model.threshold_cells", L.T("Threshold volumes"), FieldKind.Choice,
                L.T("Which grains give V_min and V_max of the Hall–Petch twinning threshold."),
                [new("inner", L.T("Inner grains (reference)")), new("all", L.T("All grains (original Lamella 2.2)"))]),
            F("model.random_streams", L.T("Random numbers"), FieldKind.Choice,
                L.T("One stream per grain places grains in parallel; a seed then gives a different realisation."),
                [new("shared", L.T("One stream (reference)")), new("per-grain", L.T("One stream per grain"))]),
            F("model.lamella_width_exponent", L.T("Width exponent α"), FieldKind.Number,
                L.T("Lamella widths grow with grain size L as L^α. 1: proportional (reference). 0.5: with √L, so larger grains get relatively thinner lamellae; a median grain keeps its widths."),
                placeholder: "1"),
            F("model.consistent_neper_export", L.T("Consistent Neper input"), FieldKind.Toggle,
                L.T("Drop very narrow segments from both Neper files. The original export makes Neper crash on some grains.")),
            F("model.neper_regularization", L.T("Neper regularization"), FieldKind.Toggle,
                L.T("The original export's \"-regularization 1\". It merges or removes thin lamellae; use it only to reproduce older runs.")),
            F("model.mismatch_search_sweeps", L.T("Min-TSED search"), FieldKind.OptionalInteger,
                L.T("Sweeps of simulated annealing that re-place single grains' lamellae to lower the eigenstrain mismatch on grain boundaries. Empty: off (reference)."),
                placeholder: L.T("Off")),
            F("model.mismatch_fluctuation_scale", L.T("Search energy scale"), FieldKind.Number,
                L.T("0: the search lowers the mean-square mismatch. ℓ > 0 (cube lengths): the uniform part plus the fluctuating part weighted by lamella thickness / ℓ, fitted to the linear-elastic energy at ℓ = 0.039.")),
            F("model.mismatch_cube_faces", L.T("Search at the cube's faces"), FieldKind.Choice,
                L.T("Grains cut by the cube: with no terms on its faces, the search can move their lamellae out of the cube."),
                [new("free", L.T("No terms (reference)")), new("periodic", L.T("Periodic")),
                 new("frozen", L.T("Don't move cut grains")), new("keep-in-cube", L.T("Keep their twinned volume in the cube"))]),
            F("model.neighbour_coupling", L.T("Neighbour-aware lamellae (prototype)"), FieldKind.Choice,
                L.T("A candidate model for discussion, not a decided one. Positions: lamellae of neighbouring grains tend to meet on their shared face. Variants: a grain can twin on any of its three best variants above its threshold, preferring ones compatible with its neighbours. Continuation: variants can change, and lamellae meeting on a shared face beyond chance are favoured, less so between strongly disoriented grains."),
                [new("none", L.T("Independent grains (reference)")), new("positions", L.T("Couple positions")),
                 new("variants", L.T("Couple variants")), new("continuation", L.T("Continue across boundaries"))]),
            F("model.neighbour_coupling_strength", L.T("Coupling strength θ"), FieldKind.Number,
                L.T("0: no coupling. Larger values favour meeting lamellae or compatible variants more strongly.")),
            F("model.neighbour_coupling_sweeps", L.T("Coupling sweeps"), FieldKind.WholeNumber,
                L.T("Metropolis moves per grain that has a choice.")),
        ]));
        Sections.Add(new ConfigSection(L.T("Lamella model"),
            L.T("Variants of the per-grain lamella model for the open physical questions. The defaults are the paper's model; changes are recorded in run.json."),
        [
            F("model.lamellae.spacing", L.T("Spacing of parallel lamellae"), FieldKind.Choice,
                L.T("Where a grain's lamellae lie along its twinning normal. All keep the minimum distance between lamellae."),
                [new("rsa", L.T("Random with a hard core (reference)")), new("regular", L.T("Near-equal spacing")),
                 new("clustered", L.T("In packets"))]),
            F("model.lamellae.spacing_jitter", L.T("Spacing jitter"), FieldKind.Number,
                L.T("Near-equal spacing: standard deviation of each lamella's shift, as a fraction of the spacing."), placeholder: "0.1"),
            F("model.lamellae.cluster_count", L.T("Packets per grain"), FieldKind.WholeNumber, placeholder: "1"),
            F("model.lamellae.cluster_spread", L.T("Packet spread"), FieldKind.Number,
                L.T("Standard deviation of the lamellae around their packet's centre, as a fraction of the grain's Feret length."), placeholder: "0.1"),
            F("model.lamellae.count_law", L.T("Lamellae per grain"), FieldKind.Choice,
                L.T("Whether larger grains get more lamellae. The widths are solved for the twin fraction, so more lamellae are thinner."),
                [new("reference", L.T("From the twin fraction only (reference)")), new("size-power", L.T("Grows with grain size"))]),
            F("model.lamellae.count_mean", L.T("Mean count of a median grain"), FieldKind.Number, placeholder: "2"),
            F("model.lamellae.count_size_exponent", L.T("Count exponent a"), FieldKind.Number,
                L.T("Mean count ∝ L^a, L the grain's Feret length. 2: ∝ grain area. Raise the maximum per grain to let it act."), placeholder: "1"),
            F("model.lamellae.band_count", L.T("Twins per band"), FieldKind.WholeNumber,
                L.T("Each lamella becomes a band of this many thin parallel twins with the same twinned volume. 1: single lamellae (reference)."), placeholder: "1"),
            F("model.lamellae.band_gap_ratio", L.T("Gap in a band"), FieldKind.Number,
                L.T("Matrix gap between the twins of a band, in twin thicknesses."), placeholder: "1"),
            F("model.lamellae.nucleation", L.T("Nucleation sites"), FieldKind.Choice,
                L.T("Where along the twinning normal lamellae are drawn: anywhere, or where the grain has much boundary area or many triple lines. Needs random or packet spacing."),
                [new("uniform", L.T("Anywhere (reference)")), new("boundary", L.T("At grain boundaries")),
                 new("triple-junction", L.T("At triple junctions"))]),
            F("model.lamellae.termination_share", L.T("Lamellae ending inside the grain"), FieldKind.Number,
                L.T("Share of lamellae cut by a plane across them, so that they end inside their grain. 0: every lamella crosses its grain (reference). Not exported to Neper: mesh the exact geometry."), placeholder: "0"),
            F("model.lamellae.termination_min_length", L.T("Shortest ending lamella"), FieldKind.Number,
                L.T("Length kept before the end, as a fraction of the lamella's extent in the grain (drawn uniformly between the shortest and the longest)."), placeholder: "0.2"),
            F("model.lamellae.termination_max_length", L.T("Longest ending lamella"), FieldKind.Number, placeholder: "0.8"),
            F("model.lamellae.termination_compensation", L.T("Twinned volume of ending lamellae"), FieldKind.Choice,
                L.T("Widen: the ending lamellae widen (and, if that isn't enough, reach further) until the grain holds its twin fraction again."),
                [new("widen", L.T("Kept by widening")), new("none", L.T("Lost with the cut"))]),
            F("model.lamellae.second_family_probability", L.T("Grains with a second twin family"), FieldKind.Number,
                L.T("Probability that a twinned grain also twins on its second-best variant, in the matrix between its first lamellae. 0: one family (reference). Not exported to Neper: mesh the exact geometry."), placeholder: "0"),
            F("model.lamellae.continuation_probability", L.T("Lamellae continuing into neighbours"), FieldKind.Number,
                L.T("Probability that a lamella continues across a grain boundary into the neighbour (whose nearest lamella moves to meet it). 0: grains place lamellae independently (reference)."), placeholder: "0"),
            F("model.lamellae.continuation_max_disorientation", L.T("Largest disorientation for continuing (°)"), FieldKind.Number,
                L.T("Lamellae continue only across boundaries with a smaller disorientation."), placeholder: "50"),
            F("model.lamellae.second_family_share", L.T("Second family's share"), FieldKind.Number,
                L.T("Share of the grain's twinned volume in the second family; the first family thins to keep the total."), placeholder: "0.3"),
        ]));
        Sections.Add(new ConfigSection(L.T("Output"), null,
        [
            F("target_path", L.T("Results folder"), FieldKind.Folder),
            F("run_workdir_policy", L.T("Layout"), FieldKind.Choice, null,
                [new("runs_subdir", "results/runs/<run>"), new("target_subdir", "results/<run>")]),
            F("run_id", L.T("Run name"), FieldKind.OptionalText, L.T("Leave empty for a timestamped name."), placeholder: L.T("Automatic")),
        ]));
    }
}
