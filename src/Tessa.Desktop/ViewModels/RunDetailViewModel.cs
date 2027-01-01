using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Analysis;
using Tessa.Desktop.Services;
using Tessa.Design.Localization;

namespace Tessa.Desktop.ViewModels;

// The views of Analyze; Files and Log are in the Details popover.
public enum RunTab { Overview, Grains, Section, Charts }

public enum DetailsTab { Files, Log }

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
    public string InnerText => Inner ? L.T("Yes") : L.T("No");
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
        ? L.F("{0}, sorted ascending; sort descending", Title)
        : Direction is null ? L.F("{0}; sort ascending", Title) : L.F("{0}, sorted descending; sort ascending", Title);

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
            new(L.T("Grains"), Run.Cells.Count.ToString(CultureInfo.InvariantCulture), L.P(inner.Count, "{0} inner")),
            new(L.T("Twinned grains"), inner.Count(c => c.Lamellae.Count > 0).ToString(CultureInfo.InvariantCulture),
                inner.Count == 0 ? null : L.F("{0:0}% of inner grains", 100.0 * inner.Count(c => c.Lamellae.Count > 0) / inner.Count)),
            new(L.T("Lamellae"), Run.Cells.Sum(c => c.Lamellae.Count).ToString(CultureInfo.InvariantCulture)),
            new(L.T("Twinned volume fraction"), inner.Count == 0 ? "–" : Invariant($"{Statistics.LamellaVolumeFraction(inner):0.000}"),
                L.T("Lamella volume / inner-grain volume")),
        ];

        var stages = Manifest?["stages"]?.AsArray()
            .Select(s => (Name: s!["stage"]!.GetValue<string>(), Seconds: s["seconds"]!.GetValue<double>()))
            .ToList() ?? [];
        double total = stages.Sum(s => s.Seconds);
        Stages = stages.Select(s => new StageTiming(StageLabel(s.Name), s.Seconds, total > 0 ? s.Seconds / total : 0)).ToList();

        Section = new SectionViewModel(summary.WorkspaceDir, Run);
        Section.ShowInGrainsRequested += ShowSelectedInGrains;
        Section.GrainSelected += cid => SelectedGrain = cid is { } c ? _allGrains.FirstOrDefault(g => g.Grain == c) : null;
        Section.EnsureLoaded(); // the Overview (the first tab) shows the section

        Files = BuildFiles();
        Inspector = BuildInspector();
        LogText = File.Exists(Path.Combine(summary.WorkspaceDir, "logs", "run.log"))
            ? File.ReadAllText(Path.Combine(summary.WorkspaceDir, "logs", "run.log"))
            : L.T("No run log (runs made before Tessa 0.2 have none).");
    }

    public RunSummary Summary { get; }
    public SectionViewModel Section { get; }
    public RunData Run { get; }
    public JsonNode? Manifest { get; }

    public string Title => Summary.Name;
    public string? Subtitle => Summary.Subtitle;
    public object? Inspector { get; }

    public IReadOnlyList<StatTile> Tiles { get; }
    // The summary's one lead figure (the twinned volume fraction, the run's result) and the rest.
    public StatTile LeadTile => Tiles[^1];
    public IReadOnlyList<StatTile> SecondaryTiles => Tiles.Take(Tiles.Count - 1).ToList();
    // Model · placement · seed, under the summary (the inspector has the details).
    public string RunFacts => string.Join(" · ", new[] { ModelLabel, SolverLabel, SeedLabel }.Where(t => t.Length > 0));
    public IReadOnlyList<StageTiming> Stages { get; }
    public bool HasStages => Stages.Count > 0;
    public IReadOnlyList<OutputFile> Files { get; }
    public string LogText { get; }
    public bool HasManifest => Manifest is not null;

    public bool IsReferenceModel => Manifest?["model"]?["is_reference_model"]?.GetValue<bool>() ?? true;
    public string ModelLabel => Manifest is null ? L.T("Legacy run") : IsReferenceModel ? L.T("Reference model") : L.T("Modified model");
    public string SolverLabel => Manifest?["solver"]?["backend"]?.GetValue<string>() is { } b
        ? b switch
        {
            "deterministic" => L.T("Deterministic placement"),
            "annealing" => L.T("Simulated annealing placement"),
            _ => L.F("{0} placement", b),
        }
        : "";
    // A config choice as the config editor names it.
    private static string Choice(string value) => value switch
    {
        "tessa" => L.T("Tessa (reference)"),
        "lamella-2.2" => L.T("Original Lamella 2.2"),
        "deterministic" => L.T("Deterministic"),
        "annealing" => L.T("Simulated annealing"),
        _ => value,
    };

    // A lamella model option (model.lamellae.<key>) as the config editor labels it.
    private static string LamellaOptionLabel(string key) => key switch
    {
        "spacing" => L.T("Spacing of parallel lamellae"),
        "spacing_jitter" => L.T("Spacing jitter"),
        "cluster_count" => L.T("Packets per grain"),
        "cluster_spread" => L.T("Packet spread"),
        "count_law" => L.T("Lamellae per grain"),
        "count_mean" => L.T("Mean count of a median grain"),
        "count_size_exponent" => L.T("Count exponent a"),
        "band_count" => L.T("Twins per band"),
        "band_gap_ratio" => L.T("Gap in a band"),
        "nucleation" => L.T("Nucleation sites"),
        "termination_share" => L.T("Lamellae ending inside the grain"),
        "termination_min_length" => L.T("Shortest ending lamella"),
        "termination_max_length" => L.T("Longest ending lamella"),
        "termination_compensation" => L.T("Twinned volume of ending lamellae"),
        "second_family_probability" => L.T("Grains with a second twin family"),
        "second_family_share" => L.T("Second family's share"),
        "continuation_probability" => L.T("Lamellae continuing into neighbours"),
        "continuation_max_disorientation" => L.T("Largest disorientation for continuing (°)"),
        _ => key,
    };

    public string SeedLabel => Manifest?["seed"] is { } seed
        ? L.F("Seed {0}", seed.GetValue<int>()) + (Manifest["seed_was_random"]?.GetValue<bool>() == true ? L.T(" (random)") : "")
        : "";

    [ObservableProperty] private RunTab _selectedTab = RunTab.Overview;
    [ObservableProperty] private DetailsTab _detailsTab = DetailsTab.Files;
    [ObservableProperty] private bool _detailsOpen;

    // View ▸ Files / Log (⌘5, ⌘6): the Details popover at that tab.
    public void ShowDetails(DetailsTab tab)
    {
        DetailsTab = tab;
        DetailsOpen = true;
    }
    [ObservableProperty] private bool _twinnedOnly;
    [ObservableProperty] private string _grainSearch = "";
    [ObservableProperty] private GrainRow? _selectedGrain;

    // The Overview shows the Section tab's current cut too.
    partial void OnSelectedTabChanged(RunTab value)
    {
        if (value is RunTab.Section or RunTab.Overview) Section.EnsureLoaded();
    }

    [RelayCommand]
    private void ShowSection() => SelectedTab = RunTab.Section;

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
        new(L.T("Grain"), (a, b) => a.Grain.CompareTo(b.Grain)) { Direction = ListSortDirection.Ascending },
        new(L.T("Inner"), (a, b) => a.Inner.CompareTo(b.Inner), numeric: false),
        new(L.T("Propensity"), (a, b) => a.Propensity.CompareTo(b.Propensity)),
        new(L.T("Threshold"), (a, b) => a.Threshold.CompareTo(b.Threshold)),
        new(L.T("Vol. fraction"), (a, b) => a.VolumeFraction.CompareTo(b.VolumeFraction)),
        new(L.T("Volume"), (a, b) => a.Volume.CompareTo(b.Volume)),
        new(L.T("Feret length"), (a, b) => a.FeretLength.CompareTo(b.FeretLength)),
        new(L.T("Lamellae"), (a, b) => a.Lamellae.CompareTo(b.Lamellae)),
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
            ("results.json", L.T("Twinning, thresholds and lamellae of every grain"), Path.Combine(artifacts, "results.json")),
            ("2scale.tess", L.T("Neper: grains split into twin lamellae"), Path.Combine(artifacts, "2scale.tess")),
            ("small.tess", L.T("Neper: grains clipped to the unit cube"), Path.Combine(artifacts, "small.tess")),
            ("run.json", L.T("Manifest: version, seed, config, inputs, timings"), Path.Combine(Summary.WorkspaceDir, "run.json")),
            ("run.log", L.T("Run log"), Path.Combine(Summary.WorkspaceDir, "logs", "run.log")),
            ("neper/", L.T("Neper input files"), Path.Combine(artifacts, "neper")),
            ("data/", L.T("Intermediate data (normals, Feret intervals, volume functions)"), Path.Combine(artifacts, "data")),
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
            return [new(L.T("Run"), [new InfoRow(L.T("Folder"), Summary.WorkspaceDir), new InfoRow(L.T("Manifest"), L.T("None (made before Tessa 0.2)"))])];

        var config = m["config"]!;
        var model = m["model"]!;
        string Num(JsonNode? n) => n is null ? "–" : n.GetValue<double>().ToString("0.####", CultureInfo.InvariantCulture);
        string Short(string? hash) => hash is null ? "" : hash[..12] + "…";

        // Every model option, and which of them differ from the reference model (shown first).
        var modelRows = new List<InfoRow>();
        var changed = new List<InfoRow>();
        void Option(InfoRow row, bool isReference)
        {
            modelRows.Add(row);
            if (!isReference) changed.Add(row);
        }
        // Runs without a twin_variant_order entry predate the option: they used tessa.
        var order = model["twin_variant_order"]?.GetValue<string>() ?? "tessa";
        Option(new(L.T("Twin variant order"), Choice(order)), order == "tessa");
        var placement = model["placement_rules"]!.GetValue<string>();
        Option(new(L.T("Placement rules"), Choice(placement)), placement == "tessa");
        // Runs without a threshold_cells entry predate the option: they used all grains.
        var thresholdCells = model["threshold_cells"]?.GetValue<string>() ?? "all";
        Option(new(L.T("Threshold volumes"), thresholdCells == "inner" ? L.T("Inner grains (reference)") : L.T("All grains (original Lamella 2.2)")),
            thresholdCells == "inner");
        // Runs made before Tessa 0.3 have no random_streams entry: they used one stream.
        bool perGrain = model["random_streams"]?.GetValue<string>() == "per-grain";
        Option(new(L.T("Random numbers"), perGrain ? L.T("One stream per grain") : L.T("One stream")), !perGrain);
        // The Neper export options don't change the simulation results.
        modelRows.Add(new(L.T("Neper input"), model["consistent_neper_export"]?.GetValue<bool>() == true ? L.T("Consistent") : L.T("As the original code")));
        // Older runs have no neper_regularization entry: they used it.
        modelRows.Add(new(L.T("Neper regularization"), model["neper_regularization"]?.GetValue<bool>() ?? true ? L.T("On (original)") : L.T("Off")));
        foreach (var (key, label, defaultOn) in new[] { ("exact_cell_volume", L.T("Exact grain volumes"), true), ("full_precision_geometry", L.T("Full-precision geometry"), false), ("canonical_normal_sign", L.T("Canonical normal sign"), false) })
        {
            bool on = model[key]!.GetValue<bool>();
            Option(new InfoRow(label, on ? L.T("On") : L.T("Off")), on == defaultOn);
        }
        if (model["lamella_width_exponent"]?.GetValue<double>() is double alpha && alpha != 1)
            Option(new InfoRow(L.T("Width exponent α"), Num(alpha)), false);
        // The lamella model group: every option that differs from the paper's model. Runs made
        // before the group have no "lamellae" entry: they used the paper's model.
        if (model["lamellae"] is JsonObject lamellae)
        {
            var defaults = Tessa.Config.LamellaOptionsJson.ToJson(Tessa.Config.LamellaOptions.Default);
            foreach (var (key, value) in lamellae)
            {
                if (value is null || JsonNode.DeepEquals(value, defaults[key])) continue;
                Option(new InfoRow(LamellaOptionLabel(key), value.ToJsonString().Trim('"')), false);
            }
        }
        // Runs made before the option have no mismatch_search_sweeps entry: the search was off.
        if (model["mismatch_search_sweeps"]?.GetValue<int>() is int sweeps and > 0)
        {
            var search = m["mismatch_search"];
            Option(new InfoRow(L.T("Min-TSED search"), L.P(sweeps, "{0} sweep|{0} sweeps|{0} sweeps") + (search is null ? ""
                : L.F(", mismatch {0:G3} → {1:G3}",
                    search["initial_mean_square"]!.GetValue<double>(), search["final_mean_square"]!.GetValue<double>()))), false);
        }

        if (model["mismatch_cube_faces"]?.GetValue<string>() is { } faces and not "free")
            Option(new InfoRow(L.T("Search at the cube's faces"), faces), false);
        if (model["neighbour_coupling"]?.GetValue<string>() is { } coupling and not "none")
        {
            var c = m["neighbour_coupling"];
            Option(new InfoRow(L.T("Neighbour-aware lamellae (prototype)"),
                L.F("{0}, θ = {1:G3}", coupling, model["neighbour_coupling_strength"]?.GetValue<double>() ?? 0) + (c is null ? ""
                    : L.F(", meeting share {0:0.000} → {1:0.000}, mismatch {2:G3} → {3:G3}",
                        c["initial_meeting_share"]!.GetValue<double>(), c["final_meeting_share"]!.GetValue<double>(),
                        c["initial_mean_square"]!.GetValue<double>(), c["final_mean_square"]!.GetValue<double>()))), false);
        }
        bool reference = model["is_reference_model"]!.GetValue<bool>();
        var version = m["tessa_version"]!.GetValue<string>();

        return
        [
            new(L.T("Run"),
            [
                new InfoRow(L.T("Started"), Summary.CreatedText),
                new InfoRow(L.T("Duration"), Numbers.Duration(m["duration_seconds"]!.GetValue<double>())),
                new InfoRow(L.T("Seed"), SeedLabel.Replace(L.F("Seed {0}", ""), "", StringComparison.Ordinal)),
                // The version with a short commit; the full one in the tooltip.
                new InfoRow("Tessa", version.Length > 14 && version.IndexOf('+') is int plus and > 0 && version.Length > plus + 8
                    ? version[..(plus + 8)] : version, version),
            ]),
            new(L.T("Parameters"),
            [
                new InfoRow(L.T("Macroscopic strain"), Num(config["macroscopic_strain"])),
                new InfoRow(L.T("Solver"), Choice(config["solver_backend"]!.GetValue<string>())),
                new InfoRow(L.T("Max lamellae / grain"), config["max_lamellae_per_cell"]!.ToJsonString()),
                new InfoRow(L.T("Half-width"), $"{Num(config["min_lamella_width"])} – {Num(config["max_lamella_width"])}"),
                new InfoRow(L.T("Growth rates"), string.Join(", ", config["growth_rates"]!.AsArray().Select(Num))),
                // Older runs have no entry: they used 0.4 (smallest) and 0.2 (largest).
                new InfoRow(L.T("Twinning threshold"), L.F("{0} (smallest grain) – {1} (largest)", Num(config["critical_propensity_smallest_cell"] ?? 0.4), Num(config["critical_propensity_largest_cell"] ?? 0.2))),
            ]),
            new(L.T("Model"), [new InfoRow(L.T("Status"), reference ? L.T("Reference model") : L.T("Modified")), .. changed]),
            new(L.T("All model options"), modelRows, Collapsed: true),
            new(L.T("Inputs"), m["inputs"]!.AsArray().Select(i => new InfoRow(
                Path.GetFileName(i!["path"]!.GetValue<string>()), Short(i["sha256"]?.GetValue<string>()),
                i["path"]!.GetValue<string>())).ToList(), Collapsed: true),
            new(L.T("Platform"),
            [
                new InfoRow(L.T("System"), m["platform"]!["os"]!.GetValue<string>()),
                new InfoRow(L.T("Architecture"), m["platform"]!["architecture"]!.GetValue<string>()),
                new InfoRow(".NET", m["platform"]!["dotnet"]!.GetValue<string>()),
            ], Collapsed: true),
        ];
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

    private static string StageLabel(string stage) => stage switch
    {
        "reading_inputs" => L.T("Reading inputs"),
        "twinning_analysis" => L.T("Twinning analysis"),
        "feret_geometry" => L.T("Feret geometry (voro++)"),
        "placing_lamellae" => L.T("Placing lamellae"),
        "writing_results" => L.T("Writing results"),
        "exact_geometry" => L.T("Exact nested geometry"),
        "two_scale_tessellation" => L.T("Neper tessellation"),
        _ => stage,
    };

    internal static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => Invariant($"{bytes / 1024.0:0.#} KB"),
        _ => Invariant($"{bytes / (1024.0 * 1024):0.#} MB"),
    };
}
