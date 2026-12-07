using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Analysis;
using Tessa.Desktop.Services;

namespace Tessa.Desktop.ViewModels;

public enum RunTab { Overview, Grains, Section, Charts, Files, Log }

public sealed record StatTile(string Label, string Value, string? Caption = null);

public sealed record StageTiming(string Stage, double Seconds, double Fraction)
{
    public string SecondsText => Seconds < 1
        ? string.Create(CultureInfo.InvariantCulture, $"{Seconds * 1000:0} ms")
        : string.Create(CultureInfo.InvariantCulture, $"{Seconds:0.00} s");
}

// One grain row of the table view (also the accessible alternative to the charts).
public sealed record GrainRow(
    int Grain, bool Inner, double Propensity, double Threshold, double VolumeFraction,
    double Volume, double FeretLength, int Lamellae)
{
    public bool Twinned => Lamellae > 0;
    public string InnerText => Inner ? "Yes" : "No";
}

// A sortable column header of the grains table. Clicking it sorts by the column; clicking
// again reverses the order. Text carries the arrow of the current order. The header shows
// Title and Arrow separately, the arrow always laid out (transparent when unsorted), because
// auto-sized columns keep the width they were first measured at.
public sealed partial class GrainColumn(string title, Comparison<GrainRow> compare, bool numeric = true) : ObservableObject
{
    public string Title { get; } = title;
    public bool IsNumeric { get; } = numeric;
    public string Arrow => Direction == ListSortDirection.Descending ? "▼" : "▲";
    public double ArrowOpacity => Direction is null ? 0 : 1;
    public Comparison<GrainRow> Compare { get; } = compare;

    [ObservableProperty] private ListSortDirection? _direction;

    public string Text => Direction switch
    {
        ListSortDirection.Ascending => Title + " ▲",
        ListSortDirection.Descending => Title + " ▼",
        _ => Title,
    };

    // For screen readers: the header button's name says what clicking does.
    public string AccessibleName => Direction == ListSortDirection.Ascending
        ? $"{Title}, sorted ascending; sort descending"
        : $"{Title}{(Direction is null ? "" : ", sorted descending")}; sort ascending";

    partial void OnDirectionChanged(ListSortDirection? value)
    {
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(Arrow));
        OnPropertyChanged(nameof(ArrowOpacity));
        OnPropertyChanged(nameof(AccessibleName));
    }
}

public sealed record OutputFile(string Name, string Description, string Path, string Size);

public sealed partial class RunDetailViewModel : ObservableObject, IPage
{
    private readonly List<GrainRow> _allGrains;

    public RunDetailViewModel(RunSummary summary)
    {
        Summary = summary;
        Run = RunData.Load(summary.ResultsPath, summary.Name);
        Manifest = Run.Manifest;

        _allGrains = Run.Cells.Select(c => new GrainRow(c.Cid, c.IsInner, c.TwinningPropensity, c.TwinningThreshold,
            c.VolumeFraction, c.Volume, c.Rho, c.Lamellae.Count)).ToList();
        ApplyFilter();

        var inner = Run.Cells.Where(c => c.IsInner).ToList();
        Tiles =
        [
            new("Grains", Run.Cells.Count.ToString(CultureInfo.InvariantCulture), $"{inner.Count} inner"),
            new("Twinned grains", inner.Count(c => c.Lamellae.Count > 0).ToString(CultureInfo.InvariantCulture),
                inner.Count == 0 ? null : Invariant($"{100.0 * inner.Count(c => c.Lamellae.Count > 0) / inner.Count:0}% of inner grains")),
            new("Lamellae", Run.Cells.Sum(c => c.Lamellae.Count).ToString(CultureInfo.InvariantCulture)),
            new("Twinned volume fraction", inner.Count == 0 ? "–" : Invariant($"{Statistics.LamellaVolumeFraction(inner):0.000}"),
                "Lamella volume / inner-grain volume"),
        ];

        var stages = Manifest?["stages"]?.AsArray()
            .Select(s => (Name: s!["stage"]!.GetValue<string>(), Seconds: s["seconds"]!.GetValue<double>()))
            .ToList() ?? [];
        double total = stages.Sum(s => s.Seconds);
        Stages = stages.Select(s => new StageTiming(StageLabel(s.Name), s.Seconds, total > 0 ? s.Seconds / total : 0)).ToList();

        Section = new SectionViewModel(summary.WorkspaceDir, Run);
        Section.ShowInGrainsRequested += ShowSelectedInGrains;
        Section.GrainSelected += cid => SelectedGrain = cid is { } c ? _allGrains.FirstOrDefault(g => g.Grain == c) : null;

        Files = BuildFiles();
        Inspector = BuildInspector();
        LogText = File.Exists(Path.Combine(summary.WorkspaceDir, "logs", "run.log"))
            ? File.ReadAllText(Path.Combine(summary.WorkspaceDir, "logs", "run.log"))
            : "No run log (runs made before Tessa 0.2 have none).";
    }

    public RunSummary Summary { get; }
    public SectionViewModel Section { get; }
    public RunData Run { get; }
    public JsonNode? Manifest { get; }

    public string Title => Summary.Name;
    public string? Subtitle => Summary.Subtitle;
    public object? Inspector { get; }

    public IReadOnlyList<StatTile> Tiles { get; }
    public IReadOnlyList<StageTiming> Stages { get; }
    public bool HasStages => Stages.Count > 0;
    public IReadOnlyList<OutputFile> Files { get; }
    public string LogText { get; }
    public bool HasManifest => Manifest is not null;

    public bool IsReferenceModel => Manifest?["model"]?["is_reference_model"]?.GetValue<bool>() ?? true;
    public string ModelLabel => Manifest is null ? "Legacy run" : IsReferenceModel ? "Reference model" : "Modified model";
    public string SolverLabel => Manifest?["solver"]?["backend"]?.GetValue<string>() is { } b
        ? char.ToUpperInvariant(b[0]) + b[1..] + " placement"
        : "";
    public string SeedLabel => Manifest?["seed"] is { } seed
        ? $"Seed {seed.GetValue<int>()}" + (Manifest["seed_was_random"]?.GetValue<bool>() == true ? " (random)" : "")
        : "";

    [ObservableProperty] private RunTab _selectedTab = RunTab.Overview;
    [ObservableProperty] private bool _twinnedOnly;
    [ObservableProperty] private string _grainSearch = "";
    [ObservableProperty] private GrainRow? _selectedGrain;

    partial void OnSelectedTabChanged(RunTab value)
    {
        if (value == RunTab.Section) Section.EnsureLoaded();
    }

    partial void OnSelectedGrainChanged(GrainRow? value) => Section.SelectFromTable(value?.Grain);

    [RelayCommand]
    private void ShowSelectedInGrains()
    {
        if (SelectedGrain is { } g && !Grains.Contains(g))
        {
            TwinnedOnly = false;
            GrainSearch = "";
        }
        SelectedTab = RunTab.Grains;
    }

    public ObservableCollection<GrainRow> Grains { get; } = [];

    // Columns in table order: Grain, Inner, Propensity, Threshold, Vol. fraction, Volume,
    // Feret length, Lamellae. The table starts sorted by grain.
    public IReadOnlyList<GrainColumn> GrainColumns { get; } =
    [
        new("Grain", (a, b) => a.Grain.CompareTo(b.Grain)) { Direction = ListSortDirection.Ascending },
        new("Inner", (a, b) => a.Inner.CompareTo(b.Inner), numeric: false),
        new("Propensity", (a, b) => a.Propensity.CompareTo(b.Propensity)),
        new("Threshold", (a, b) => a.Threshold.CompareTo(b.Threshold)),
        new("Vol. fraction", (a, b) => a.VolumeFraction.CompareTo(b.VolumeFraction)),
        new("Volume", (a, b) => a.Volume.CompareTo(b.Volume)),
        new("Feret length", (a, b) => a.FeretLength.CompareTo(b.FeretLength)),
        new("Lamellae", (a, b) => a.Lamellae.CompareTo(b.Lamellae)),
    ];

    [RelayCommand]
    private void SortGrains(GrainColumn column)
    {
        var direction = column.Direction == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        foreach (var c in GrainColumns) c.Direction = null;
        column.Direction = direction;
        ApplyFilter();
    }

    partial void OnTwinnedOnlyChanged(bool value) => ApplyFilter();
    partial void OnGrainSearchChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var selected = SelectedGrain;
        Grains.Clear();
        var search = GrainSearch.Trim();
        var sorted = GrainColumns.FirstOrDefault(c => c.Direction is not null);
        IEnumerable<GrainRow> rows = _allGrains;
        if (sorted is not null)
        {
            // Stable, ties in grain order.
            int sign = sorted.Direction == ListSortDirection.Descending ? -1 : 1;
            rows = _allGrains.Order(Comparer<GrainRow>.Create((a, b) =>
            {
                int c = sign * sorted.Compare(a, b);
                return c != 0 ? c : a.Grain.CompareTo(b.Grain);
            }));
        }
        foreach (var g in rows)
        {
            if (TwinnedOnly && !g.Twinned) continue;
            if (search.Length > 0 && !g.Grain.ToString(CultureInfo.InvariantCulture).StartsWith(search, StringComparison.Ordinal)) continue;
            Grains.Add(g);
        }
        if (selected is not null && Grains.Contains(selected)) SelectedGrain = selected;
    }

    [RelayCommand]
    private void Reveal() => Shell.Reveal(Summary.WorkspaceDir);

    [RelayCommand]
    private void RevealFile(OutputFile file) => Shell.Reveal(file.Path);

    [RelayCommand]
    private void OpenFile(OutputFile file) => Shell.Open(file.Path);

    private List<OutputFile> BuildFiles()
    {
        var artifacts = Path.Combine(Summary.WorkspaceDir, "artifacts");
        (string Name, string Description, string Path)[] candidates =
        [
            ("results.json", "Twinning, thresholds and lamellae of every grain", Path.Combine(artifacts, "results.json")),
            ("2scale.tess", "Neper: grains split into twin lamellae", Path.Combine(artifacts, "2scale.tess")),
            ("small.tess", "Neper: grains clipped to the unit cube", Path.Combine(artifacts, "small.tess")),
            ("run.json", "Manifest: version, seed, config, inputs, timings", Path.Combine(Summary.WorkspaceDir, "run.json")),
            ("run.log", "Run log", Path.Combine(Summary.WorkspaceDir, "logs", "run.log")),
            ("neper/", "Neper input files", Path.Combine(artifacts, "neper")),
            ("data/", "Intermediate data (normals, Feret intervals, volume functions)", Path.Combine(artifacts, "data")),
        ];
        return candidates
            .Where(c => File.Exists(c.Path) || Directory.Exists(c.Path))
            .Select(c => new OutputFile(c.Name, c.Description, c.Path,
                File.Exists(c.Path) ? FormatSize(new FileInfo(c.Path).Length) : ""))
            .ToList();
    }

    private InfoSection[] BuildInspector()
    {
        if (Manifest is not { } m)
            return [new("Run", [new InfoRow("Folder", Summary.WorkspaceDir), new InfoRow("Manifest", "None (made before Tessa 0.2)")])];

        var config = m["config"]!;
        var model = m["model"]!;
        string Num(JsonNode? n) => n is null ? "–" : n.GetValue<double>().ToString("0.####", CultureInfo.InvariantCulture);
        string Short(string? hash) => hash is null ? "" : hash[..12] + "…";

        var modelRows = new List<InfoRow>
        {
            new("Status", model["is_reference_model"]!.GetValue<bool>() ? "Reference model" : "Modified"),
            // Runs without a twin_variant_order entry predate the option: they used tessa.
            new("Twin variant order", model["twin_variant_order"]?.GetValue<string>() ?? "tessa"),
            new("Placement rules", model["placement_rules"]!.GetValue<string>()),
            // Runs made before Tessa 0.3 have no random_streams entry: they used one stream.
            new("Random numbers", model["random_streams"]?.GetValue<string>() == "per-grain" ? "One stream per grain" : "One stream"),
            new("Neper input", model["consistent_neper_export"]?.GetValue<bool>() == true ? "Consistent" : "As the original code"),
            // Older runs have no neper_regularization entry: they used it.
            new("Neper regularization", model["neper_regularization"]?.GetValue<bool>() ?? true ? "On (original)" : "Off"),
        };
        foreach (var (key, label) in new[] { ("exact_cell_volume", "Exact grain volumes"), ("full_precision_geometry", "Full-precision geometry"), ("canonical_normal_sign", "Canonical normal sign") })
            modelRows.Add(new InfoRow(label, model[key]!.GetValue<bool>() ? "On" : "Off"));

        return
        [
            new("Run",
            [
                new InfoRow("Started", Summary.CreatedText),
                new InfoRow("Duration", Invariant($"{m["duration_seconds"]!.GetValue<double>():0.00} s")),
                new InfoRow("Seed", SeedLabel.Replace("Seed ", "", StringComparison.Ordinal)),
                new InfoRow("Tessa", m["tessa_version"]!.GetValue<string>()),
            ]),
            new("Parameters",
            [
                new InfoRow("Macroscopic strain", Num(config["macroscopic_strain"])),
                new InfoRow("Solver", config["solver_backend"]!.GetValue<string>()),
                new InfoRow("Max lamellae / grain", config["max_lamellae_per_cell"]!.ToJsonString()),
                new InfoRow("Half-width", $"{Num(config["min_lamella_width"])} – {Num(config["max_lamella_width"])}"),
                new InfoRow("Growth rates", string.Join(", ", config["growth_rates"]!.AsArray().Select(Num))),
                // Older runs have no entry: they used 0.4 (smallest) and 0.2 (largest).
                new InfoRow("Twinning threshold", $"{Num(config["critical_propensity_smallest_cell"] ?? 0.4)} (smallest grain) – {Num(config["critical_propensity_largest_cell"] ?? 0.2)} (largest)"),
            ]),
            new("Model", modelRows),
            new("Inputs", m["inputs"]!.AsArray().Select(i => new InfoRow(
                Path.GetFileName(i!["path"]!.GetValue<string>()), Short(i["sha256"]?.GetValue<string>()),
                i["path"]!.GetValue<string>())).ToList()),
            new("Platform",
            [
                new InfoRow("System", m["platform"]!["os"]!.GetValue<string>()),
                new InfoRow("Architecture", m["platform"]!["architecture"]!.GetValue<string>()),
                new InfoRow(".NET", m["platform"]!["dotnet"]!.GetValue<string>()),
            ]),
        ];
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static string StageLabel(string stage) => stage switch
    {
        "reading_inputs" => "Reading inputs",
        "twinning_analysis" => "Twinning analysis",
        "feret_geometry" => "Feret geometry (voro++)",
        "placing_lamellae" => "Placing lamellae",
        "writing_results" => "Writing results",
        "exact_geometry" => "Exact nested geometry",
        "two_scale_tessellation" => "Neper tessellation",
        _ => stage,
    };

    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => Invariant($"{bytes / 1024.0:0.#} KB"),
        _ => Invariant($"{bytes / (1024.0 * 1024):0.#} MB"),
    };
}
