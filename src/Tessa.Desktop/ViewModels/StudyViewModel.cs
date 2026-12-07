using System.Collections.ObjectModel;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Analysis;
using Tessa.Config;
using Tessa.Desktop.Services;
using Tessa.Studies;

namespace Tessa.Desktop.ViewModels;

public enum StudyTab { Definition, Runs, Results }

// One parameter of the grid: a config key and its values as typed (comma-separated JSON
// values; bare words are strings).
public sealed partial class StudyGridRow(StudyViewModel owner) : ObservableObject
{
    [ObservableProperty] private string _key = "";
    [ObservableProperty] private string _values = "";

    partial void OnKeyChanged(string value) => owner.DefinitionEdited();
    partial void OnValuesChanged(string value) => owner.DefinitionEdited();

    public StudyViewModel Owner => owner;

    // "0, 10, 20" → [0, 10, 20]; "[0,0,1], [1,1,0]" → two vectors; "per-grain, single" → strings.
    public static JsonArray Parse(string text)
    {
        if (text.Trim().Length == 0) return [];
        try
        {
            if (JsonNode.Parse("[" + text + "]") is JsonArray array) return array;
        }
        catch (JsonException)
        {
            // Not plain JSON: split and keep bare words as strings.
        }
        var result = new JsonArray();
        foreach (var part in text.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            JsonNode? node;
            try { node = JsonNode.Parse(part); }
            catch (JsonException) { node = JsonValue.Create(part); }
            result.Add(node);
        }
        return result;
    }

    public static string Format(JsonArray values) =>
        string.Join(", ", values.Select(v => v is null ? "null" : StudyDefinition.Display(v)));
}

// One run in the status matrix.
public sealed partial class StudyRunCell(PlannedRun run) : ObservableObject
{
    public PlannedRun Run { get; } = run;
    public string Id => Run.Id;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDone), nameof(IsRunning), nameof(IsFailed), nameof(Tooltip))]
    private StudyRunState _state;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Tooltip))] private string? _error;

    public bool IsDone => State == StudyRunState.Done;
    public bool IsRunning => State == StudyRunState.Running;
    public bool IsFailed => State == StudyRunState.Failed;

    public string Tooltip => State switch
    {
        StudyRunState.Done => $"{Id}: done (click to open)",
        StudyRunState.Running => $"{Id}: running",
        StudyRunState.Failed => $"{Id}: failed — {Error}",
        _ => $"{Id}: not run yet",
    };
}

// A grid point and its realizations.
public sealed record StudyPointRow(string Label, IReadOnlyList<StudyRunCell> Cells);

// A row of the summary table: label and one cell per column (mean (SD), then the interval).
public sealed record StudyResultRow(string Label, IReadOnlyList<StudyResultCell> Cells);

public sealed record StudyResultCell(string Mean, string Interval, string Tooltip);

// A study (study.json): edit its definition, run it, follow its runs and read its summary.
public sealed partial class StudyViewModel : ObservableObject, IPage, IDisposable
{
    private static readonly JsonSerializerOptions Indented = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    // Config keys the study sets itself (StudyDefinition rejects them in the grid).
    private static readonly HashSet<string> Reserved =
        ["seed", "target_path", "run_id", "run_workdir_policy", "orientation_sample_path"];

    private static readonly string[] CommonKeys =
        ["macroscopic_strain", "kappa", "min_lamella_width", "max_lamella_width", "max_lamellae_per_cell"];

    private bool _loading;
    private CancellationTokenSource? _cancellation;
    private JsonObject _extra = [];

    public StudyViewModel(string path)
    {
        FilePath = Path.GetFullPath(path);
        Load();
    }

    public string FilePath { get; }
    public string Directory => Path.GetDirectoryName(FilePath)!;
    public string Name => Path.GetFileName(Directory);

    public string Title => Name;
    public string? Subtitle => Plan is null
        ? "Study"
        : string.Create(CultureInfo.InvariantCulture, $"Study · {DoneCount} of {Plan.Runs.Count} runs done");

    [ObservableProperty] private StudyTab _selectedTab = StudyTab.Definition;

    // ── Definition ──────────────────────────────────────────────────────────

    [ObservableProperty] private string _baseConfig = "";
    [ObservableProperty] private string _realizations = "10";
    [ObservableProperty] private string _seed = "";
    [ObservableProperty] private bool _regenerate;
    [ObservableProperty] private bool _runNeper;
    [ObservableProperty] private string _description = "";
    [ObservableProperty] private string _intensity = "";
    [ObservableProperty] private string _mu = "";
    [ObservableProperty] private string _sigma = "";
    [ObservableProperty] private string _tolerance = "";

    public ObservableCollection<StudyGridRow> GridRows { get; } = [];
    public bool HasGridRows => GridRows.Count > 0;

    // Config keys offered for the grid: the base config's and model.<option>.
    [ObservableProperty] private IReadOnlyList<string> _knownKeys = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Title))] private bool _isDirty;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsValid))] private StudyDefinition? _definition;
    [ObservableProperty] private string? _definitionErrors;
    [ObservableProperty] private string _planText = "";

    public bool IsValid => Definition is not null;

    partial void OnBaseConfigChanged(string value) { DefinitionEdited(); UpdateKnownKeys(); }
    partial void OnRealizationsChanged(string value) => DefinitionEdited();
    partial void OnSeedChanged(string value) => DefinitionEdited();
    partial void OnRegenerateChanged(bool value) => DefinitionEdited();
    partial void OnRunNeperChanged(bool value) => DefinitionEdited();
    partial void OnDescriptionChanged(string value) => DefinitionEdited();
    partial void OnIntensityChanged(string value) => DefinitionEdited();
    partial void OnMuChanged(string value) => DefinitionEdited();
    partial void OnSigmaChanged(string value) => DefinitionEdited();
    partial void OnToleranceChanged(string value) => DefinitionEdited();

    internal void DefinitionEdited()
    {
        OnPropertyChanged(nameof(HasGridRows));
        if (_loading) return;
        IsDirty = true;
        Validate();
    }

    [RelayCommand]
    private void AddGridRow()
    {
        var used = GridRows.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        var key = CommonKeys.FirstOrDefault(k => !used.Contains(k)) ?? "";
        GridRows.Add(new StudyGridRow(this) { Key = key });
        DefinitionEdited();
    }

    [RelayCommand]
    private void RemoveGridRow(StudyGridRow row)
    {
        GridRows.Remove(row);
        DefinitionEdited();
    }

    // study.json as edited. Unknown keys of the file are kept.
    public JsonObject ToJson()
    {
        var json = (JsonObject)_extra.DeepClone();
        json["base_config"] = BaseConfig.Trim();
        json["realizations"] = int.TryParse(Realizations, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r)
            ? r : JsonValue.Create(Realizations);
        if (Seed.Trim().Length > 0)
            json["seed"] = int.TryParse(Seed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s : JsonValue.Create(Seed);
        if (Regenerate)
        {
            json["geometry"] = "regenerate";
            var generation = new JsonObject();
            foreach (var (key, text) in new[] { ("intensity", Intensity), ("mu", Mu), ("sigma", Sigma), ("tolerance", Tolerance) })
                if (text.Trim().Length > 0)
                    generation[key] = double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                        ? v : JsonValue.Create(text);
            if (generation.Count > 0) json["generation"] = generation;
        }
        if (RunNeper) json["neper"] = true;
        if (Description.Trim().Length > 0) json["description"] = Description.Trim();
        var grid = new JsonObject();
        foreach (var row in GridRows.Where(r => r.Key.Trim().Length > 0))
            grid[row.Key.Trim()] = StudyGridRow.Parse(row.Values);
        json["grid"] = grid;
        return json;
    }

    private void Load()
    {
        _loading = true;
        try
        {
            var json = JsonNode.Parse(File.ReadAllText(FilePath)) as JsonObject
                       ?? throw new InvalidDataException($"{FilePath} is not a JSON object.");
            string Text(string key) => json[key] switch
            {
                null => "",
                JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
                var n => n.ToJsonString(),
            };
            BaseConfig = Text("base_config");
            Realizations = Text("realizations");
            Seed = Text("seed");
            Regenerate = Text("geometry") == "regenerate";
            RunNeper = json["neper"] is JsonValue n && n.TryGetValue(out bool neper) && neper;
            Description = Text("description");
            if (json["generation"] is JsonObject g)
            {
                Intensity = g["intensity"]?.ToJsonString() ?? "";
                Mu = g["mu"]?.ToJsonString() ?? "";
                Sigma = g["sigma"]?.ToJsonString() ?? "";
                Tolerance = g["tolerance"]?.ToJsonString() ?? "";
            }
            GridRows.Clear();
            if (json["grid"] is JsonObject grid)
                foreach (var (key, values) in grid)
                    GridRows.Add(new StudyGridRow(this)
                    {
                        Key = key,
                        Values = values is JsonArray a ? StudyGridRow.Format(a) : values?.ToJsonString() ?? "",
                    });
            foreach (var key in new[] { "base_config", "realizations", "seed", "geometry", "generation", "neper", "description", "grid" })
                json.Remove(key);
            _extra = json;
        }
        finally
        {
            _loading = false;
        }
        IsDirty = false;
        UpdateKnownKeys();
        Validate();
        SelectedTab = Plan is not null && DoneCount > 0 ? StudyTab.Results : Plan is not null ? StudyTab.Runs : StudyTab.Definition;
    }

    private void UpdateKnownKeys()
    {
        var keys = new List<string>();
        try
        {
            var path = Path.GetFullPath(Path.Combine(Directory, BaseConfig));
            if (File.Exists(path) && JsonNode.Parse(File.ReadAllText(path)) is JsonObject config)
                keys.AddRange(config.Select(kv => kv.Key).Where(k => k != "model" && !Reserved.Contains(k)));
        }
        catch (Exception ex) when (ex is IOException or JsonException or ArgumentException or UnauthorizedAccessException)
        {
            // No suggestions until the base config can be read.
        }
        keys.AddRange(ConfigWriter.ModelToJson(new ModelOptions()).Select(kv => "model." + kv.Key));
        KnownKeys = keys;
    }

    private void Validate()
    {
        try
        {
            Definition = StudyDefinition.Parse(ToJson(), FilePath);
            DefinitionErrors = null;
        }
        catch (StudyException ex)
        {
            Definition = null;
            // The first line names the file.
            var lines = ex.Message.Split('\n');
            DefinitionErrors = string.Join("\n", lines.Length > 1 ? lines[1..] : lines).Replace("- ", "", StringComparison.Ordinal);
        }
        if (Definition is { } d)
        {
            int points = d.Points().Count;
            PlanText = string.Create(CultureInfo.InvariantCulture,
                $"{points} grid point{(points == 1 ? "" : "s")} × {d.Realizations} realization{(d.Realizations == 1 ? "" : "s")} = {points * d.Realizations} runs");
            // The matrix follows the saved definition.
            if (!IsDirty) BuildPlan(d);
        }
        else PlanText = "";
        OnPropertyChanged(nameof(Inspector));
    }

    [RelayCommand]
    public void Save()
    {
        File.WriteAllText(FilePath, ToJson().ToJsonString(Indented) + "\n");
        IsDirty = false;
        Validate();
    }

    [RelayCommand]
    private void Revert() => Load();

    // ── Runs ────────────────────────────────────────────────────────────────

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle), nameof(HasPlan))]
    private StudyPlan? _plan;

    public bool HasPlan => Plan is not null;
    public ObservableCollection<StudyPointRow> Matrix { get; } = [];
    [ObservableProperty] private IReadOnlyList<string> _realizationLabels = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Subtitle), nameof(ProgressFraction), nameof(CountsText), nameof(RunButtonText))]
    private int _doneCount;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CountsText), nameof(HasFailed))] private int _failedCount;

    public bool HasFailed => FailedCount > 0;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CountsText))] private int _runningCount;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(StopCommand))]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    private bool _isRunning;

    public bool IsIdle => !IsRunning;

    [ObservableProperty] private decimal? _jobs = StudyRunOptions.DefaultJobs;
    [ObservableProperty] private string? _statusText;
    [ObservableProperty] private string? _error;

    public ObservableCollection<StudyRunCell> FailedRuns { get; } = [];

    public double ProgressFraction => Plan is null || Plan.Runs.Count == 0 ? 0 : (double)DoneCount / Plan.Runs.Count;

    public string CountsText => Plan is null
        ? ""
        : string.Create(CultureInfo.InvariantCulture,
            $"{DoneCount} done · {RunningCount} running · {FailedCount} failed · {Plan.Runs.Count - DoneCount - RunningCount - FailedCount} to run");

    public string RunButtonText => DoneCount > 0 ? "Continue" : "Run Study";

    private void BuildPlan(StudyDefinition d)
    {
        Plan = StudyRunner.Plan(d);
        Matrix.Clear();
        var points = d.Points();
        foreach (var group in Plan.Runs.GroupBy(r => r.Point))
        {
            var label = d.Grid.Count == 0
                ? "base config"
                : string.Join(", ", d.Grid.Select((axis, i) => $"{axis.Label} = {StudyDefinition.Display(points[group.Key][i])}"));
            Matrix.Add(new StudyPointRow(label, group.OrderBy(r => r.Realization).Select(r => new StudyRunCell(r)).ToList()));
        }
        RealizationLabels = Enumerable.Range(1, d.Realizations).Select(i => i.ToString(CultureInfo.InvariantCulture)).ToList();
        RefreshStates();
    }

    // Reads the runs' states from disk (done) and the manifest (failed).
    [RelayCommand]
    public void RefreshStates()
    {
        if (Plan is null) return;
        var states = StudyRunner.States(Plan);
        foreach (var cell in Matrix.SelectMany(r => r.Cells))
        {
            if (IsRunning && cell.State == StudyRunState.Running) continue;
            (cell.State, cell.Error) = states[cell.Id];
        }
        UpdateCounts();
    }

    private void UpdateCounts()
    {
        var cells = Matrix.SelectMany(r => r.Cells).ToList();
        DoneCount = cells.Count(c => c.IsDone);
        FailedCount = cells.Count(c => c.IsFailed);
        RunningCount = cells.Count(c => c.IsRunning);
        FailedRuns.Clear();
        foreach (var c in cells.Where(c => c.IsFailed)) FailedRuns.Add(c);
        OnPropertyChanged(nameof(Inspector));
    }

    private bool CanRun() => !IsRunning;

    [RelayCommand(CanExecute = nameof(CanRun))]
    public async Task RunAsync()
    {
        Error = null;
        if (IsDirty) Save();
        if (Definition is not { } d)
        {
            Error = "Fix the study definition first.";
            SelectedTab = StudyTab.Definition;
            return;
        }
        BuildPlan(d);
        var plan = Plan!;
        SelectedTab = StudyTab.Runs;
        IsRunning = true;
        StatusText = "Starting…";
        _cancellation = new CancellationTokenSource();
        var cells = Matrix.SelectMany(r => r.Cells).ToDictionary(c => c.Id);
        // Progress<T> reports on the UI thread.
        var progress = new Progress<StudyProgress>(p =>
        {
            if (p.RunId is { } id && cells.TryGetValue(id, out var cell) && p.State is { } state)
            {
                cell.State = state;
                cell.Error = p.Error;
                UpdateCounts();
            }
            if (p.Message is { } message && p.RunId is not null) StatusText = message;
        });
        var options = new StudyRunOptions
        {
            Jobs = (int)Math.Max(1, Jobs ?? 1),
            Progress = progress,
            CancellationToken = _cancellation.Token,
        };
        try
        {
            var outcome = await Task.Run(() => StudyRunner.Run(plan, options));
            StatusText = outcome.Cancelled
                ? "Stopped. Unfinished runs run again when you continue."
                : string.Create(CultureInfo.InvariantCulture,
                    $"Finished: {outcome.Done} done, {outcome.Failed} failed. Summary written to summary.md.");
        }
        catch (StudyException ex)
        {
            StatusText = null;
            Error = ex.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ConfigException)
        {
            StatusText = null;
            Error = ex.Message;
        }
        finally
        {
            IsRunning = false;
            _cancellation.Dispose();
            _cancellation = null;
        }
        RefreshStates();
        ComputeResults();
        if (Error is null && FailedCount == 0 && DoneCount == plan.Runs.Count) SelectedTab = StudyTab.Results;
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop()
    {
        _cancellation?.Cancel();
        StatusText = "Stopping…";
    }

    // Raised to open a finished run (its workspace folder).
    public event EventHandler<string>? OpenRunRequested;

    [RelayCommand]
    private void OpenRun(StudyRunCell cell)
    {
        if (cell.IsDone && Plan is not null)
            OpenRunRequested?.Invoke(this, StudyRunner.RunDirectory(Plan.Definition, cell.Run));
    }

    // ── Results ─────────────────────────────────────────────────────────────

    public IReadOnlyList<string> MetricTitles { get; } = StudySummary.Metrics.Select(m => m.Title).ToList();

    [ObservableProperty] private int _selectedMetric;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasResults))] private StudyResults? _results;
    [ObservableProperty] private SummaryLayout? _layout;
    [ObservableProperty] private IReadOnlyList<StudyResultRow> _resultRows = [];
    [ObservableProperty] private string _resultsCaption = "";

    public bool HasResults => Results is { Values.Count: > 0 };

    // Raised when the results or the chosen quantity change (the view redraws its chart).
    public event EventHandler? ResultsChanged;

    partial void OnSelectedMetricChanged(int value) => BuildResultRows();

    partial void OnSelectedTabChanged(StudyTab value)
    {
        if (value == StudyTab.Results && Results is null) ComputeResults();
    }

    [RelayCommand]
    public void ComputeResults()
    {
        if (Plan is null) return;
        try
        {
            Results = StudySummary.Compute(Plan);
            Layout = SummaryLayout.Of(Plan.Definition);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
        {
            Error = $"Could not read the runs: {ex.Message}";
            return;
        }
        BuildResultRows();
    }

    private void BuildResultRows()
    {
        if (Results is not { } results || Layout is not { } layout) return;
        int m = Math.Clamp(SelectedMetric, 0, StudySummary.Metrics.Count - 1);
        var metric = StudySummary.Metrics[m];
        string F(double v) => double.IsNaN(v) ? "–" : v.ToString("F" + metric.Digits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        ResultRows = Enumerable.Range(0, layout.Rows).Select(r => new StudyResultRow(layout.RowLabels[r],
            Enumerable.Range(0, layout.Columns).Select(c =>
            {
                var s = results.Summaries[(layout.Point(r, c), m)];
                return s.N switch
                {
                    0 => new StudyResultCell("–", "no finished runs", "No finished runs"),
                    1 => new StudyResultCell(F(s.Mean), "n = 1", "One finished run"),
                    _ => new StudyResultCell($"{F(s.Mean)} ({F(s.StandardDeviation)})", $"({F(s.Low)}, {F(s.High)})",
                        string.Create(CultureInfo.InvariantCulture, $"n = {s.N}; mean (SD), then the 95% t interval for the mean")),
                };
            }).ToList())).ToList();
        ResultsCaption = string.Create(CultureInfo.InvariantCulture,
            $"{results.Values.Count} of {results.Plan.Runs.Count} runs. Mean (SD) over the realizations; below, the 95% confidence interval for the mean (Student's t, n − 1 degrees of freedom).");
        ResultsChanged?.Invoke(this, EventArgs.Empty);
    }

    // Raised to open study.csv in the Regression tool.
    public event EventHandler<string>? RegressionRequested;

    [RelayCommand]
    private void OpenInRegression()
    {
        var csv = Path.Combine(Directory, StudySummary.RunsCsv);
        if (File.Exists(csv)) RegressionRequested?.Invoke(this, csv);
    }

    [RelayCommand]
    private void OpenSummary()
    {
        var md = Path.Combine(Directory, StudySummary.SummaryMd);
        if (!File.Exists(md) && Plan is not null) StudySummary.Write(Plan);
        if (File.Exists(md)) Shell.Open(md);
    }

    [RelayCommand]
    private void WriteTables()
    {
        if (Plan is null) return;
        var files = StudySummary.Write(Plan);
        StatusText = $"Wrote {string.Join(", ", files.Select(Path.GetFileName))}.";
        ComputeResults();
    }

    // The FEM package (see StudyPackage): what it would hold, and writing it.
    [ObservableProperty] private string? _packageText;
    [ObservableProperty] private bool _isPackaging;

    public string PackageReadiness()
    {
        if (Plan is null) return "";
        var missing = StudyPackage.Missing(Plan);
        int notMeshed = missing.Count(m => m.Reason == "not meshed"), notRun = missing.Count - notMeshed;
        return missing.Count == 0
            ? $"All {Plan.Runs.Count} runs are meshed."
            : string.Create(CultureInfo.InvariantCulture,
                $"{Plan.Runs.Count - missing.Count} of {Plan.Runs.Count} runs are meshed ({notRun} not run, {notMeshed} not meshed); the package will hold those and list the rest as missing.");
    }

    public async Task PackageAsync(string zipPath)
    {
        if (Plan is not { } plan || IsPackaging) return;
        IsPackaging = true;
        PackageText = "Packing…";
        try
        {
            var outcome = await Task.Run(() => StudyPackage.Write(plan, zipPath, finishedOnly: true));
            PackageText = string.Create(CultureInfo.InvariantCulture,
                $"Wrote {Path.GetFileName(outcome.ZipPath)}: {outcome.Runs} of {plan.Runs.Count} runs, {outcome.Bytes / 1e6:F1} MB.");
        }
        catch (Exception ex) when (ex is StudyException or IOException or UnauthorizedAccessException)
        {
            PackageText = $"Could not write the package: {ex.Message}";
        }
        finally
        {
            IsPackaging = false;
        }
    }

    // ── Inspector ───────────────────────────────────────────────────────────

    public object? Inspector
    {
        get
        {
            var study = new List<InfoRow>
            {
                new("Folder", Directory),
                new("Base config", Definition?.BaseConfigPath ?? BaseConfig),
            };
            if (Plan is { } plan)
            {
                study.Add(new InfoRow("Seed", plan.SeedWasRandom
                    ? plan.Seed.ToString(CultureInfo.InvariantCulture) + " (random, recorded)"
                    : plan.Seed.ToString(CultureInfo.InvariantCulture)));
                study.Add(new InfoRow("Geometry", plan.Definition.Geometry == StudyGeometry.Fixed
                    ? "Fixed (the base config's tessellation)"
                    : "Regenerated per realization"));
                study.Add(new InfoRow("Neper", plan.Definition.RunNeper ? "In every run" : "Off"));
            }
            var sections = new List<InfoSection> { new("Study", study) };
            if (Plan is not null)
                sections.Add(new InfoSection("Runs",
                [
                    new InfoRow("Planned", PlanText),
                    new InfoRow("State", CountsText),
                    new InfoRow("Folder names", "Grid values, then the realization: " + Plan.Runs[0].Id),
                ]));
            sections.Add(new InfoSection("Paired design",
            [
                new InfoRow("Realization", "All grid points of a realization share its orientation sample (per texture), its solver seed and, regenerated, its tessellation."),
                new InfoRow("Command", $"tessa study {FilePath}"),
            ]));
            return sections;
        }
    }

    public void Dispose()
    {
        _cancellation?.Cancel();
        _cancellation?.Dispose();
    }
}
