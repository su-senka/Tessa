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
using Tessa.Desktop.Localization;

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
        StudyRunState.Done => L.F("{0}: done (click to open)", Id),
        StudyRunState.Running => L.F("{0}: running", Id),
        StudyRunState.Failed => L.F("{0}: failed — {1}", Id, Error),
        _ => L.F("{0}: not run yet", Id),
    };
}

// A grid point and its realizations.
public sealed record StudyPointRow(string Label, IReadOnlyList<StudyRunCell> Cells);

// A row of the summary table: label and one cell per column (mean (SD), then the interval).
public sealed record StudyResultRow(string Label, IReadOnlyList<StudyResultCell> Cells);

public sealed record StudyResultCell(string Mean, string Interval, string Tooltip);

// One drawn paper figure (a study can give several for Fig. 8, one per grid point). Drawn at
// 2× and shown at half its pixel width, so it is sharp on high-density screens.
public sealed record StudyFigureImage(string? Label, Avalonia.Media.Imaging.Bitmap Image, Tessa.Plotting.StudyFigures.Kind Kind,
    string? X, int Index, string FileName)
{
    public double Width => Image.PixelSize.Width / 2.0;
    public bool HasLabel => Label is not null;
}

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
        ? L.T("Study")
        : L.P(Plan.Runs.Count, "Study · {0} of {1} runs done", DoneCount, Plan.Runs.Count);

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
                       ?? throw new InvalidDataException(L.F("{0} is not a JSON object.", FilePath));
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
            PlanText = L.P(points, "{0} grid point|{0} grid points") + " × " +
                L.P(d.Realizations, "{0} realization|{0} realizations") + " = " +
                L.P(points * d.Realizations, "{0} run|{0} runs");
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
        : L.F("{0} done · {1} running · {2} failed · {3} to run", DoneCount, RunningCount, FailedCount, Plan.Runs.Count - DoneCount - RunningCount - FailedCount);

    public string RunButtonText => DoneCount > 0 ? L.T("Continue") : L.T("Run Study");

    private void BuildPlan(StudyDefinition d)
    {
        Plan = StudyRunner.Plan(d);
        Matrix.Clear();
        var points = d.Points();
        foreach (var group in Plan.Runs.GroupBy(r => r.Point))
        {
            var label = d.Grid.Count == 0
                ? L.T("base config")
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
            Error = L.T("Fix the study definition first.");
            SelectedTab = StudyTab.Definition;
            return;
        }
        BuildPlan(d);
        var plan = Plan!;
        SelectedTab = StudyTab.Runs;
        IsRunning = true;
        StatusText = L.T("Starting…");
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
            if (p.Message is not null && p.RunId is { } runId)
                StatusText = p.State == StudyRunState.Failed ? L.F("{0} failed: {1}", runId, p.Error) : L.F("{0} done", runId);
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
                ? L.T("Stopped. Unfinished runs run again when you continue.")
                : L.F("Finished: {0} done, {1} failed. Summary written to summary.md.", outcome.Done, outcome.Failed);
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
        StatusText = L.T("Stopping…");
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

    public IReadOnlyList<string> MetricTitles { get; } = StudySummary.Metrics.Select(m => L.T(m.Title)).ToList();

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
            UpdateFigureKeys(Plan.Definition);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
        {
            Error = L.F("Could not read the runs: {0}", ex.Message);
            return;
        }
        BuildResultRows();
    }

    // ── Paper figures (the article's Figs 5–8) ─────────────────────────────

    public IReadOnlyList<string> FigureTitles { get; } =
    [
        L.T("Fig. 5 · Propensity for twinning"),
        L.T("Fig. 6 · Lamella volume fraction"),
        L.T("Fig. 7 · Lamellae per grain"),
        L.T("Fig. 8 · Positions of two lamellae"),
    ];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FigureNeedsX))] private int _selectedFigure;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FigureNeedsX))] private IReadOnlyList<string> _figureXLabels = [];
    [ObservableProperty] private int _selectedFigureX;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasFigures))] private IReadOnlyList<StudyFigureImage> _figureImages = [];
    [ObservableProperty] private string? _figureText;
    [ObservableProperty] private bool _isDrawingFigure;
    private IReadOnlyList<string> _figureXKeys = [];

    public bool FigureNeedsX => SelectedFigure == 2 && FigureXLabels.Count > 0;
    public bool HasFigures => FigureImages.Count > 0;

    private Tessa.Plotting.StudyFigures.Kind FigureKind => (Tessa.Plotting.StudyFigures.Kind)Math.Clamp(SelectedFigure, 0, 3);

    private string? FigureX => FigureKind == Tessa.Plotting.StudyFigures.Kind.LamellaCounts && _figureXKeys.Count > 0
        ? _figureXKeys[Math.Clamp(SelectedFigureX, 0, _figureXKeys.Count - 1)] : null;

    private void UpdateFigureKeys(StudyDefinition d)
    {
        _figureXKeys = Tessa.Plotting.StudyFigures.NumericKeys(d);
        FigureXLabels = _figureXKeys.Select(k => d.Grid.First(a => a.Key == k).Label).ToList();
    }

    // Draws the chosen figure from the finished runs into a scratch folder and shows it.
    [RelayCommand]
    private async Task DrawFigureAsync()
    {
        if (Plan is not { } plan || IsDrawingFigure) return;
        var (kind, x) = (FigureKind, FigureX);
        IsDrawingFigure = true;
        FigureText = L.T("Drawing the figure from the finished runs…");
        try
        {
            var (paths, labels) = await Task.Run(() =>
            {
                using var scaled = Tessa.Plotting.Figures.Scaled(2);
                var paths = Tessa.Plotting.StudyFigures.Draw(plan, kind, FigurePrefix(kind, ScratchFolder()), x);
                var labels = kind == Tessa.Plotting.StudyFigures.Kind.LamellaPositions
                    ? Tessa.Plotting.StudyFigures.GroupLabels(plan) : null;
                return (paths, labels);
            });
            string Name(int i) => $"{plan.Definition.Name}-fig{Tessa.Plotting.StudyFigures.Number(kind)}" +
                                  (paths.Count > 1 ? $"-{i + 1}" : "") + ".png";
            FigureImages = paths.Select((p, i) => new StudyFigureImage(
                labels is null ? null : (i < labels.Count ? labels[i] : null),
                new Avalonia.Media.Imaging.Bitmap(p), kind, x, i, Name(i))).ToList();
            FigureText = paths.Count == 0
                ? L.T("No grain has two lamellae in these runs, so there is nothing to draw.")
                : L.P(Results?.Values.Count ?? 0, "From {0} finished run.|From {0} finished runs; each panel pools its realizations.", Results?.Values.Count ?? 0);
        }
        catch (Exception ex) when (ex is StudyException or IOException or InvalidOperationException or ArgumentException or JsonException)
        {
            FigureImages = [];
            FigureText = ex.Message;
        }
        finally
        {
            IsDrawingFigure = false;
        }
    }

    // Draws the figure again at the scale and copies the image to path.
    public async Task SaveFigureAsync(StudyFigureImage image, string path, double scale)
    {
        if (Plan is not { } plan) return;
        try
        {
            await Task.Run(() =>
            {
                using var scaled = Tessa.Plotting.Figures.Scaled(scale);
                var paths = Tessa.Plotting.StudyFigures.Draw(plan, image.Kind, FigurePrefix(image.Kind, ScratchFolder()), image.X);
                File.Copy(paths[image.Index], path, overwrite: true);
            });
            FigureText = L.F("Saved {0}.", Path.GetFileName(path));
        }
        catch (Exception ex) when (ex is StudyException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            FigureText = L.F("Could not save the image: {0}", ex.Message);
        }
    }

    private static string FigurePrefix(Tessa.Plotting.StudyFigures.Kind kind, string folder) =>
        Path.Combine(folder, $"fig{Tessa.Plotting.StudyFigures.Number(kind)}");

    private static string ScratchFolder() =>
        System.IO.Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "tessa-figures", Guid.NewGuid().ToString("N"))).FullName;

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
                    0 => new StudyResultCell("–", L.T("no finished runs"), L.T("No finished runs")),
                    1 => new StudyResultCell(F(s.Mean), "n = 1", L.T("One finished run")),
                    _ => new StudyResultCell($"{F(s.Mean)} ({F(s.StandardDeviation)})", $"({F(s.Low)}, {F(s.High)})",
                        L.F("n = {0}; mean (SD), then the 95% t interval for the mean", s.N)),
                };
            }).ToList())).ToList();
        ResultsCaption = L.P(results.Plan.Runs.Count, "{0} of {1} runs. Mean (SD) over the realizations; below, the 95% confidence interval for the mean (Student's t, n − 1 degrees of freedom).", results.Values.Count, results.Plan.Runs.Count);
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
        StatusText = L.F("Wrote {0}.", string.Join(", ", files.Select(Path.GetFileName)));
        ComputeResults();
    }

    // The FEM package (see StudyPackage): what it would hold, and writing it.
    [ObservableProperty] private string? _packageText;
    [ObservableProperty] private bool _isPackaging;

    public string PackageReadiness()
    {
        if (Plan is null) return "";
        var missing = StudyPackage.Missing(Plan);
        int notMeshed = missing.Count(m => m.Reason == L.T("not meshed")), notRun = missing.Count - notMeshed;
        return missing.Count == 0
            ? L.F("All {0} runs are meshed.", Plan.Runs.Count)
            : L.P(Plan.Runs.Count, "{0} of {1} runs are meshed ({2} not run, {3} not meshed); the package will hold those and list the rest as missing.", Plan.Runs.Count - missing.Count, Plan.Runs.Count, notRun, notMeshed);
    }

    public async Task PackageAsync(string zipPath)
    {
        if (Plan is not { } plan || IsPackaging) return;
        IsPackaging = true;
        PackageText = L.T("Packing…");
        try
        {
            var outcome = await Task.Run(() => StudyPackage.Write(plan, zipPath, finishedOnly: true));
            PackageText = L.P(plan.Runs.Count, "Wrote {0}: {1} of {2} runs, {3:F1} MB.", Path.GetFileName(outcome.ZipPath), outcome.Runs, plan.Runs.Count, outcome.Bytes / 1e6);
        }
        catch (Exception ex) when (ex is StudyException or IOException or UnauthorizedAccessException)
        {
            PackageText = L.F("Could not write the package: {0}", ex.Message);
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
                new(L.T("Folder"), Directory),
                new(L.T("Base config"), Definition?.BaseConfigPath ?? BaseConfig),
            };
            if (Plan is { } plan)
            {
                study.Add(new InfoRow(L.T("Seed"), plan.SeedWasRandom
                    ? plan.Seed.ToString(CultureInfo.InvariantCulture) + L.T(" (random, recorded)")
                    : plan.Seed.ToString(CultureInfo.InvariantCulture)));
                study.Add(new InfoRow(L.T("Geometry"), plan.Definition.Geometry == StudyGeometry.Fixed
                    ? L.T("Fixed (the base config's tessellation)")
                    : L.T("Regenerated per realization")));
                study.Add(new InfoRow(L.T("Neper"), plan.Definition.RunNeper ? L.T("In every run") : L.T("Off")));
            }
            var sections = new List<InfoSection> { new(L.T("Study"), study) };
            if (Plan is not null)
                sections.Add(new InfoSection(L.T("Runs"),
                [
                    new InfoRow(L.T("Planned"), PlanText),
                    new InfoRow(L.T("State"), CountsText),
                    new InfoRow(L.T("Folder names"), L.T("Grid values, then the realization: ") + Plan.Runs[0].Id),
                ]));
            sections.Add(new InfoSection(L.T("Paired design"),
            [
                new InfoRow(L.T("Realization"), L.T("All grid points of a realization share its orientation sample (per texture), its solver seed and, regenerated, its tessellation.")),
                new InfoRow(L.T("Command"), $"tessa study {FilePath}"),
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
