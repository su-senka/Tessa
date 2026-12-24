using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Analysis;
using Tessa.Config;
using Tessa.Desktop.Services;
using Tessa.Runner;
using Tessa.Design.Localization;

namespace Tessa.Desktop.ViewModels;

// File pickers, implemented by the window (StorageProvider).
public interface IDialogs
{
    Task<string?> OpenFileAsync(string title, IReadOnlyList<string>? patterns = null);
    Task<string?> SaveFileAsync(string title, string suggestedName, IReadOnlyList<string>? patterns = null);
    Task<string?> PickFolderAsync(string title);

    // A destructive action's confirmation (Cancel is the default).
    Task<bool> ConfirmAsync(string title, string message, string confirmLabel);
}

// A row of the sidebar: a tool page, or History with its run count.
public sealed partial class SidebarItem(string title, string iconKey, Func<IPage> page) : ObservableObject
{
    public string Title { get; } = title;
    public string IconKey { get; } = iconKey;
    public Func<IPage> Page { get; } = page;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasBadge))] private string? _badge;

    public bool HasBadge => Badge is not null;
}

// The modes of a run in the toolbar: edit its configuration, watch it run, look at the result.
public enum RunMode { Setup, Run, Analyze }

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly SettingsStore _settings;
    private readonly SimulationService _simulation;
    private CancellationTokenSource? _runCancellation;
    private readonly Dictionary<string, StudyViewModel> _studies = new(StringComparer.Ordinal);

    public MainWindowViewModel(SettingsStore settings)
    {
        _settings = settings;
        _simulation = new SimulationService(settings);
        NewRun = new NewRunViewModel(settings);
        NewRun.Editor.Validated += (_, _) => RunCommand.NotifyCanExecuteChanged();
        _sidebarVisible = settings.Current.SidebarVisible;
        _inspectorVisible = settings.Current.InspectorVisible;

        NewRunItem = new SidebarItem(L.T("New Run"), "IconNew", () => NewRun);
        GrainStructureItem = new SidebarItem(L.T("Grain Structure"), "IconGrains", () => GrainStructure);
        OrientationsItem = new SidebarItem(L.T("Orientation Sampling"), "IconOrientation", () => Orientations);
        RegressionItem = new SidebarItem(L.T("Regression"), "IconRegression", () => Regression);
        CompareItem = new SidebarItem(L.T("Compare"), "IconCompare", () => Compare);
        HistoryItem = new SidebarItem(L.T("History"), "IconHistory", () => History);
        ToolItems = [NewRunItem, GrainStructureItem, OrientationsItem, RegressionItem, CompareItem];
        FooterItems = [HistoryItem];

        History.OpenRequested += (_, row) => OpenRun(row.Run);
        History.CompareRequested += (_, pair) => CompareRuns(pair.Left.Run, pair.Right.Run);
        History.OpenStudyRequested += (_, study) => OpenStudy(study.File);
        History.OpenTessellationRequested += (_, tess) => OpenTessellation(tess.File);

        RefreshRuns();
        SelectedItem = NewRunItem;
    }

    public IDialogs? Dialogs { get; set; }

    public NewRunViewModel NewRun { get; }
    public RunProgressViewModel RunPage { get; } = new();
    public HistoryViewModel History { get; } = new();
    public GrainStructureViewModel GrainStructure { get; } = new();
    public OrientationsViewModel Orientations { get; } = new();
    public RegressionViewModel Regression { get; } = new();
    public CompareViewModel Compare { get; } = new();

    public SidebarItem NewRunItem { get; }
    public SidebarItem GrainStructureItem { get; }
    public SidebarItem OrientationsItem { get; }
    public SidebarItem RegressionItem { get; }
    public SidebarItem CompareItem { get; }
    public SidebarItem HistoryItem { get; }

    // The sidebar holds tools only; History (and Settings) sit at its foot.
    public IReadOnlyList<SidebarItem> ToolItems { get; }
    public IReadOnlyList<SidebarItem> FooterItems { get; }

    // The page chosen in the sidebar (null while a run is shown: the toolbar's modes say where
    // you are). The two sidebar lists each show the selection when it is one of theirs.
    [ObservableProperty] private SidebarItem? _selectedItem;
    [ObservableProperty] private SidebarItem? _selectedTool;
    [ObservableProperty] private SidebarItem? _selectedFooter;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Inspector), nameof(InspectorSections), nameof(InspectorPanel), nameof(InspectorShown), nameof(SectionControls), nameof(IsRunPage), nameof(IsStudyPage), nameof(ShowRunButton),
        nameof(Mode), nameof(ShowModes), nameof(ShowRunAgainButton), nameof(ShowProgress))]
    [NotifyCanExecuteChangedFor(nameof(HideCurrentRunCommand), nameof(TrashCurrentRunCommand))]
    private IPage? _currentPage;

    // The run the toolbar's modes are about: the one shown in Analyze, whose configuration
    // Setup edits and whose record Run shows. Null on a fresh New Run.
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CanAnalyze), nameof(ShowRunAgainButton))] private RunDetailViewModel? _contextRun;

    [ObservableProperty] private bool _sidebarVisible;
    [ObservableProperty] private bool _inspectorVisible;

    // Run state (shown in the toolbar on every page).
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(StopCommand))]
    [NotifyPropertyChangedFor(nameof(ShowRunButton), nameof(ShowRunAgainButton), nameof(ShowProgress))]
    private bool _isRunning;
    [ObservableProperty] private double _progressFraction;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowProgress))] private string? _progressText;
    [ObservableProperty] private string? _runError;

    public object? Inspector => CurrentPage?.Inspector;

    // The inspector shows label/value sections, or a page's own panel (History's studies and
    // tessellations), which then also closes on narrow windows and toggles with ⌥⌘I.
    public IEnumerable<InfoSection>? InspectorSections => Inspector as IEnumerable<InfoSection>;
    public object? InspectorPanel => Inspector is IEnumerable<InfoSection> ? null : Inspector;

    // The section and 3D controls, shown at the top of the inspector while a section is on
    // screen (a run's Section tab, a tessellation); the viewport keeps all the width.
    public SectionViewModel? SectionControls => CurrentPage switch
    {
        RunDetailViewModel { SelectedTab: RunTab.Section } run => run.Section,
        TessellationViewModel tessellation => tessellation.Section,
        _ => null,
    };

    // Pages without an inspector (Compare, History) show no empty panel.
    public bool InspectorShown => InspectorVisible && Inspector is not null;
    public bool IsRunPage => CurrentPage is RunDetailViewModel;
    public bool IsStudyPage => CurrentPage is StudyViewModel;

    // Setup | Run | Analyze: shown on the pages of a run.
    public bool ShowModes => CurrentPage is NewRunViewModel or RunProgressViewModel or RunDetailViewModel;
    public bool CanAnalyze => ContextRun is not null;

    public RunMode Mode
    {
        get => CurrentPage switch
        {
            RunProgressViewModel => RunMode.Run,
            RunDetailViewModel => RunMode.Analyze,
            _ => RunMode.Setup,
        };
        set
        {
            if (value != Mode) ShowMode(value);
        }
    }

    // The primary action: Run in Setup; Run Again… (back to Setup with the run's settings)
    // for a finished run. Stop and the progress stay visible everywhere while running.
    public bool ShowRunButton => CurrentPage is NewRunViewModel && !IsRunning;
    public bool ShowRunAgainButton => !IsRunning && ContextRun is { HasManifest: true } && CurrentPage is RunDetailViewModel or RunProgressViewModel;

    // The Run page shows the progress itself.
    public bool ShowProgress => ProgressText is not null && CurrentPage is not RunProgressViewModel;

    public int RunCount => History.AllRuns.Count;
    public bool HasRuns => RunCount > 0;

    // Raised for the view to open windows.
    public event EventHandler? SettingsRequested;
    public event EventHandler? AboutRequested;

    private bool _navigating;

    partial void OnSelectedItemChanged(SidebarItem? value)
    {
        SelectedTool = value is not null && ToolItems.Contains(value) ? value : null;
        SelectedFooter = value is not null && FooterItems.Contains(value) ? value : null;
        if (_navigating || value is null) return;
        // New Run from the sidebar starts afresh: no run in context.
        if (value == NewRunItem)
        {
            ContextRun = null;
            _setupFor = null;
        }
        try
        {
            CurrentPage = value.Page();
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException)
        {
            RunError = L.F("Could not open {0}: {1}", value.Title, ex.Message);
        }
    }

    // A list writes null back when the selection moves to the other list: ignore that.
    partial void OnSelectedToolChanged(SidebarItem? value)
    {
        if (value is not null) SelectedItem = value;
    }

    partial void OnSelectedFooterChanged(SidebarItem? value)
    {
        if (value is not null) SelectedItem = value;
    }

    partial void OnCurrentPageChanged(IPage? oldValue, IPage? newValue)
    {
        if (oldValue is System.ComponentModel.INotifyPropertyChanged o) o.PropertyChanged -= PageChanged;
        if (newValue is System.ComponentModel.INotifyPropertyChanged n) n.PropertyChanged += PageChanged;
    }

    private void PageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RunDetailViewModel.SelectedTab)) OnPropertyChanged(nameof(SectionControls));
        if (e.PropertyName == nameof(IPage.Inspector))
        {
            OnPropertyChanged(nameof(Inspector));
            OnPropertyChanged(nameof(InspectorSections));
            OnPropertyChanged(nameof(InspectorPanel));
            OnPropertyChanged(nameof(InspectorShown));
        }
    }

    // Shows a page that isn't a sidebar row's (a mode of the run in context), keeping New Run
    // selected only for a fresh New Run.
    private void Show(IPage page)
    {
        _navigating = true;
        try
        {
            SelectedItem = page == NewRun && ContextRun is null ? NewRunItem : null;
        }
        finally
        {
            _navigating = false;
        }
        CurrentPage = page;
    }

    // Setup loads the context run's configuration (with its seed) once per run.
    private string? _setupFor;

    private void ShowMode(RunMode mode)
    {
        switch (mode)
        {
            case RunMode.Setup:
                if (ContextRun is { Manifest: { } manifest } run && _setupFor != run.Summary.WorkspaceDir &&
                    manifest["config"] is JsonObject config)
                {
                    NewRun.LoadFromRun(config, run.Summary.Name);
                    _setupFor = run.Summary.WorkspaceDir;
                }
                Show(NewRun);
                break;
            case RunMode.Run:
                if (!IsRunning) RunPage.Run = ContextRun;
                Show(RunPage);
                break;
            case RunMode.Analyze:
                if (ContextRun is { } r) Show(r);
                break;
        }
    }

    partial void OnSidebarVisibleChanged(bool value) => _settings.Update(s => s with { SidebarVisible = value });
    partial void OnInspectorVisibleChanged(bool value)
    {
        OnPropertyChanged(nameof(InspectorShown));
        if (!_fitting) _settings.Update(s => s with { InspectorVisible = value });
    }

    // A narrow window closes the inspector without changing the saved choice, and reopens it
    // when the window is wide again (unless it was toggled meanwhile).
    private bool _fitting, _closedForWidth;

    public void FitWidth(bool narrow)
    {
        _fitting = true;
        try
        {
            if (narrow && InspectorVisible)
            {
                InspectorVisible = false;
                _closedForWidth = true;
            }
            else if (!narrow && _closedForWidth)
            {
                InspectorVisible = true;
                _closedForWidth = false;
            }
        }
        finally
        {
            _fitting = false;
        }
    }

    // ── History ─────────────────────────────────────────────────────────────

    [RelayCommand]
    public void RefreshRuns()
    {
        var folders = _settings.Current.ResultFolders.ToList();
        if (NewRun.Editor.Config is { } config) folders.Add(config.TargetPath);
        var hidden = _settings.Current.HiddenRuns.ToHashSet(StringComparer.Ordinal);
        bool Shown(RunSummary r) => !hidden.Contains(Path.GetFullPath(r.WorkspaceDir));

        // Runs of their own, then the runs of each study (marked with the study's name).
        var rows = RunLibrary.Discover(folders.Distinct(StringComparer.Ordinal))
            .Where(r => !IsStudyRun(r.WorkspaceDir) && Shown(r))
            .Select(r => new HistoryRun(r, null))
            .ToList();
        var studyFiles = _settings.Current.StudyFiles.Where(File.Exists).ToList();
        foreach (var file in studyFiles)
        {
            if (StudyRunsDirectory(file) is not { } dir) continue;
            var name = StudyName(file);
            rows.AddRange(RunLibrary.Discover([dir]).Where(Shown).Select(r => new HistoryRun(r, name)));
        }
        rows = rows.OrderByDescending(r => r.Run.Created).ToList();

        History.SetContents(rows,
            studyFiles.Select(f => new HistoryStudy(f, StudyName(f), _studies.TryGetValue(f, out var open) ? open.Subtitle : StoredProgress(f))),
            _settings.Current.TessellationFiles.Where(File.Exists)
                .Select(f => new HistoryTessellation(f, Path.GetFileName(f), TessellationViewModel.Describe(f))));
        HistoryItem.Badge = rows.Count > 0 ? rows.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) : null;
        Compare.SetRuns(rows.Select(r => r.Run).ToList());
        OnPropertyChanged(nameof(RunCount));
        OnPropertyChanged(nameof(HasRuns));
        ShowHiddenRunsCommand.NotifyCanExecuteChanged();
    }

    // Opens a run in Analyze (from History, a study or a finished run).
    public void OpenRun(RunSummary run)
    {
        if (ContextRun?.Summary.WorkspaceDir != run.WorkspaceDir)
        {
            try
            {
                ContextRun = new RunDetailViewModel(run);
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException)
            {
                RunError = L.F("Could not open {0}: {1}", run.Name, ex.Message);
                return;
            }
            _setupFor = null;
        }
        Show(ContextRun);
    }

    // Opens a run of a study by its folder.
    public void OpenRun(string workspaceDir)
    {
        if (RunLibrary.Discover([workspaceDir]).FirstOrDefault() is { } run) OpenRun(run);
    }

    // Compare with two runs chosen (History's selection).
    public void CompareRuns(RunSummary left, RunSummary right)
    {
        Compare.Show(left, right);
        SelectedItem = CompareItem;
    }

    // ── Tessellation files ──────────────────────────────────────────────────

    private readonly Dictionary<string, TessellationViewModel> _tessellations = new(StringComparer.Ordinal);

    // Tessellation pages stay alive while the app runs (keeping their plane and colouring).
    public TessellationViewModel Tessellation(string file)
    {
        file = Path.GetFullPath(file);
        if (!_tessellations.TryGetValue(file, out var page))
            _tessellations[file] = page = new TessellationViewModel(file);
        return page;
    }

    public void OpenTessellation(string file)
    {
        file = Path.GetFullPath(file);
        _settings.AddTessellation(file);
        RefreshRuns();
        try
        {
            Show(Tessellation(file));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException)
        {
            RunError = L.F("Could not open {0}: {1}", Path.GetFileName(file), ex.Message);
        }
    }

    [RelayCommand]
    private async Task OpenTessellationAsync()
    {
        if (Dialogs is null) return;
        var path = await Dialogs.OpenFileAsync(L.T("Open Tessellation"), ["*.tess"]);
        if (path is null) return;
        OpenTessellation(path);
    }

    [RelayCommand]
    private void CloseTessellation()
    {
        if (CurrentPage is TessellationViewModel page) RemoveTessellation(page.FilePath);
    }

    private void RemoveTessellation(string file)
    {
        _settings.RemoveTessellation(file);
        _tessellations.Remove(Path.GetFullPath(file));
        Removed(CurrentPage is TessellationViewModel t && t.FilePath == Path.GetFullPath(file));
    }

    // ── Studies ─────────────────────────────────────────────────────────────

    // <study>/runs/<id> next to <study>/study.json.
    private static bool IsStudyRun(string workspaceDir)
    {
        var runs = Path.GetDirectoryName(Path.GetFullPath(workspaceDir));
        return Path.GetFileName(runs) == "runs" &&
               File.Exists(Path.Combine(Path.GetDirectoryName(runs)!, "study.json"));
    }

    private static string StudyName(string file) => Path.GetFileName(Path.GetDirectoryName(file)) ?? file;

    private static string? StudyRunsDirectory(string file)
    {
        try
        {
            var dir = Tessa.Studies.StudyRunner.RunsDirectory(Tessa.Studies.StudyDefinition.Load(file));
            return Directory.Exists(dir) ? dir : null;
        }
        catch (Exception ex) when (ex is Tessa.Studies.StudyException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // "Study · 12 of 40 runs done" from the study's folder (null if it can't be read).
    private static string? StoredProgress(string file)
    {
        try
        {
            var definition = Tessa.Studies.StudyDefinition.Load(file);
            var points = definition.Points().Count;
            var runs = Directory.Exists(Tessa.Studies.StudyRunner.RunsDirectory(definition))
                ? Directory.GetDirectories(Tessa.Studies.StudyRunner.RunsDirectory(definition))
                    .Count(d => File.Exists(Path.Combine(d, "run.json")))
                : 0;
            return L.P(points * definition.Realizations, "Study · {0} of {1} runs done", Math.Min(runs, points * definition.Realizations), points * definition.Realizations);
        }
        catch (Exception ex) when (ex is Tessa.Studies.StudyException or IOException or UnauthorizedAccessException)
        {
            return L.T("Study");
        }
    }

    // Study pages stay alive while the app runs, so a running study keeps its state.
    public StudyViewModel Study(string file)
    {
        file = Path.GetFullPath(file);
        if (_studies.TryGetValue(file, out var study)) return study;
        study = new StudyViewModel(file);
        study.OpenRunRequested += (_, dir) => OpenRun(dir);
        study.RegressionRequested += (_, csv) =>
        {
            Regression.DataPath = csv;
            if (study.Definition is { Grid.Count: > 0 } d)
                Regression.Formula = "vl ~ " + string.Join(" * ", d.Grid.Select(a => Tessa.Studies.StudySummary.ColumnName(a.Key)));
            SelectedItem = RegressionItem;
        };
        study.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(IPage.Subtitle)) History.UpdateStudy(study.FilePath, study.Subtitle);
        };
        _studies[file] = study;
        return study;
    }

    public void OpenStudy(string file)
    {
        file = Path.GetFullPath(file);
        _settings.AddStudy(file);
        RefreshRuns();
        Show(Study(file));
    }

    [RelayCommand]
    private async Task OpenStudyAsync()
    {
        if (Dialogs is null) return;
        var path = await Dialogs.OpenFileAsync(L.T("Open Study"), ["study.json", "*.json"]);
        if (path is null) return;
        try
        {
            OpenStudy(path);
            RunError = null;
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidDataException)
        {
            _settings.RemoveStudy(path);
            RunError = L.F("Could not open {0}: {1}", path, ex.Message);
        }
    }

    // A new study in a folder of its own: study.json with the New Run configuration (if
    // saved) as its base and ten realizations, as in the paper.
    [RelayCommand]
    private async Task NewStudyAsync()
    {
        if (Dialogs is null) return;
        var folder = await Dialogs.PickFolderAsync(L.T("Choose a Folder for the Study"));
        if (folder is null) return;
        var file = Path.Combine(folder, "study.json");
        if (!File.Exists(file))
        {
            var json = new JsonObject
            {
                ["base_config"] = NewRun.Editor.FilePath is { } config
                    ? Path.GetRelativePath(folder, config).Replace('\\', '/')
                    : "",
                ["realizations"] = 10,
                ["grid"] = new JsonObject(),
            };
            File.WriteAllText(file, json.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n");
        }
        OpenStudy(file);
        if (CurrentPage is StudyViewModel study) study.SelectedTab = StudyTab.Definition;
    }

    [RelayCommand]
    private void CloseStudy()
    {
        if (CurrentPage is StudyViewModel study) RemoveStudy(study.FilePath);
    }

    // The study's files stay; a running study has to be stopped first.
    private void RemoveStudy(string file)
    {
        bool showing = CurrentPage is StudyViewModel shown && shown.FilePath == Path.GetFullPath(file);
        if (_studies.TryGetValue(Path.GetFullPath(file), out var study))
        {
            if (study.IsRunning)
            {
                RunError = L.T("Stop the study before removing it from History.");
                return;
            }
            _studies.Remove(study.FilePath);
            study.Dispose();
        }
        _settings.RemoveStudy(file);
        Removed(showing);
    }

    [RelayCommand]
    private void ShowNewRun() => SelectedItem = NewRunItem;

    [RelayCommand]
    private void ShowHistory() => SelectedItem = HistoryItem;

    [RelayCommand]
    private void ToggleSidebar() => SidebarVisible = !SidebarVisible;

    // ── Text size (View ▸ Bigger, Smaller, Actual Size; Settings ▸ General) ────

    public int TextSizePercent
    {
        get => Tessa.Design.Theme.TextSize.Clamp(_settings.Current.TextSize);
        set
        {
            value = Tessa.Design.Theme.TextSize.Clamp(value);
            if (value == TextSizePercent) return;
            _settings.Update(s => s with { TextSize = value });
            if (Avalonia.Application.Current is { } app) Tessa.Design.Theme.TextSize.Apply(app, value);
            OnPropertyChanged();
            BiggerTextCommand.NotifyCanExecuteChanged();
            SmallerTextCommand.NotifyCanExecuteChanged();
            ActualSizeTextCommand.NotifyCanExecuteChanged();
        }
    }

    private bool CanBiggerText() => TextSizePercent < Tessa.Design.Theme.TextSize.Steps[^1];
    private bool CanSmallerText() => TextSizePercent > Tessa.Design.Theme.TextSize.Steps[0];
    private bool CanActualSizeText() => TextSizePercent != 100;

    [RelayCommand(CanExecute = nameof(CanBiggerText))]
    private void BiggerText() => TextSizePercent = Tessa.Design.Theme.TextSize.Bigger(TextSizePercent);

    [RelayCommand(CanExecute = nameof(CanSmallerText))]
    private void SmallerText() => TextSizePercent = Tessa.Design.Theme.TextSize.Smaller(TextSizePercent);

    [RelayCommand(CanExecute = nameof(CanActualSizeText))]
    private void ActualSizeText() => TextSizePercent = 100;

    [RelayCommand]
    private void ToggleInspector()
    {
        _closedForWidth = false;
        InspectorVisible = !InspectorVisible;
    }

    [RelayCommand]
    private void ShowSettings() => SettingsRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void ShowAbout() => AboutRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void ShowHelp()
    {
        if (RepoLocator.FindRepoRoot() is { } root)
            Shell.Open(Path.Combine(root, "README.md"));
        else if (File.Exists(Path.Combine(RepoLocator.BundledDocs, "README.md")))
            Shell.Open(Path.Combine(RepoLocator.BundledDocs, "README.md"));
    }

    // ── Config documents ────────────────────────────────────────────────────

    [RelayCommand]
    private async Task OpenConfigAsync()
    {
        if (Dialogs is null) return;
        var path = await Dialogs.OpenFileAsync(L.T("Open Configuration"), ["*.json"]);
        if (path is null) return;
        try
        {
            NewRun.Open(path);
            RunError = null;
        }
        catch (Exception ex) when (ex is IOException or ConfigException or System.Text.Json.JsonException)
        {
            RunError = L.F("Could not open {0}: {1}", Path.GetFileName(path), ex.Message);
        }
        SelectedItem = NewRunItem;
        RefreshRuns();
    }

    [RelayCommand]
    private async Task SaveConfigAsync()
    {
        if (NewRun.Editor.FilePath is { } path) NewRun.Save(path);
        else await SaveConfigAsAsync();
    }

    [RelayCommand]
    private async Task SaveConfigAsAsync()
    {
        if (Dialogs is null) return;
        var path = await Dialogs.SaveFileAsync(L.T("Save Configuration"), NewRun.Editor.FilePath is { } p ? Path.GetFileName(p) : "config.json", ["*.json"]);
        if (path is not null) NewRun.Save(path);
    }

    [RelayCommand]
    private async Task BrowseFieldAsync(ConfigField field)
    {
        if (Dialogs is null) return;
        var path = field.Kind == FieldKind.Folder
            ? await Dialogs.PickFolderAsync(field.Label)
            : await Dialogs.OpenFileAsync(field.Label);
        if (path is null) return;

        // Keep paths relative when the file lives next to the config.
        var relative = Path.GetRelativePath(NewRun.Editor.BaseDirectory, path);
        field.Text = NewRun.Editor.HasFile && !relative.StartsWith("..", StringComparison.Ordinal) && !Path.IsPathRooted(relative)
            ? "./" + relative.Replace('\\', '/')
            : path;
    }

    [RelayCommand]
    private async Task OpenResultsFolderAsync()
    {
        if (Dialogs is null) return;
        var folder = await Dialogs.PickFolderAsync(L.T("Add Results Folder"));
        if (folder is null) return;
        _settings.AddResultFolder(folder);
        RefreshRuns();
    }

    // ── Removing from History ───────────────────────────────────────────────

    // History ▸ right-click ▸ Remove from History: a run is hidden (its files stay; Simulation
    // ▸ Show Hidden Runs brings it back), a study or tessellation is taken off the list.
    public void RemoveFromHistory(object entry)
    {
        switch (entry)
        {
            case HistoryRun run: HideRun(run.Run); break;
            case HistoryStudy study: RemoveStudy(study.File); break;
            case HistoryTessellation tess: RemoveTessellation(tess.File); break;
        }
    }

    private bool IsShown(RunSummary run) =>
        CurrentPage is RunDetailViewModel page && page.Summary.WorkspaceDir == run.WorkspaceDir ||
        CurrentPage is RunProgressViewModel && ContextRun?.Summary.WorkspaceDir == run.WorkspaceDir;

    private void HideRun(RunSummary run)
    {
        bool showing = IsShown(run);
        _settings.HideRun(run.WorkspaceDir);
        if (ContextRun?.Summary.WorkspaceDir == run.WorkspaceDir) ContextRun = null;
        Removed(showing);
    }

    // Moves the run's folder to the Trash after asking; it can be put back from there.
    public async Task MoveRunToTrashAsync(RunSummary run)
    {
        if (Dialogs is null) return;
        var confirmed = await Dialogs.ConfirmAsync(
            L.F("Move “{0}” to the Trash?", run.Name),
            L.F("The run's folder and all its files ({0}) go to the Trash. You can put them back from there.",
                RunDetailViewModel.FormatSize(FolderSize(run.WorkspaceDir))),
            L.T("Move to Trash"));
        if (!confirmed) return;
        // Leave the run's page first, so nothing of it is open.
        bool showing = IsShown(run);
        if (showing) SelectedItem = HistoryItem;
        if (ContextRun?.Summary.WorkspaceDir == run.WorkspaceDir) ContextRun = null;
        try
        {
            Trash.Move(run.WorkspaceDir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            RunError = L.F("Could not move {0} to the Trash: {1}", run.Name, ex.Message);
            return;
        }
        _settings.ForgetHiddenRun(run.WorkspaceDir);
        Removed(false);
    }

    // After removing an entry: refresh, and leave its page for History if it was showing.
    private void Removed(bool wasShowing)
    {
        RefreshRuns();
        if (wasShowing) SelectedItem = HistoryItem;
    }

    private static long FolderSize(string dir)
    {
        try
        {
            return new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return 0;
        }
    }

    // The menu bar's versions act on the run shown (one of its own, not a study's).
    private RunSummary? CurrentOwnRun =>
        CurrentPage is RunDetailViewModel page && !IsStudyRun(page.Summary.WorkspaceDir) ? page.Summary : null;

    private bool HasCurrentOwnRun() => CurrentOwnRun is not null;

    [RelayCommand(CanExecute = nameof(HasCurrentOwnRun))]
    private void HideCurrentRun()
    {
        if (CurrentOwnRun is { } run) HideRun(run);
    }

    [RelayCommand(CanExecute = nameof(HasCurrentOwnRun))]
    private async Task TrashCurrentRunAsync()
    {
        if (CurrentOwnRun is { } run) await MoveRunToTrashAsync(run);
    }

    private bool HasHiddenRuns() => _settings.Current.HiddenRuns.Count > 0;

    [RelayCommand(CanExecute = nameof(HasHiddenRuns))]
    private void ShowHiddenRuns()
    {
        _settings.ShowHiddenRuns();
        RefreshRuns();
    }

    // ── Running ─────────────────────────────────────────────────────────────

    private bool CanRun() => !IsRunning && NewRun.Editor.IsValid;

    // Runs New Run's configuration: the toolbar moves to Run, and to Analyze when it's done.
    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (NewRun.Editor.Config is not { } config) return;
        IsRunning = true;
        RunError = null;
        ProgressFraction = 0;
        ProgressText = L.T("Starting…");
        RunPage.Begin(NewRun.Editor.DisplayName);
        Show(RunPage);
        _runCancellation = new CancellationTokenSource();

        // Progress<T> marshals reports back to the UI thread.
        var progress = new Progress<PipelineProgress>(p =>
        {
            ProgressFraction = p.OverallFraction;
            ProgressText = p.Total <= 0
                ? L.F("{0} ({1} of {2})", L.T(p.Message), p.StageNumber, PipelineProgress.StageCount)
                : p.Unit == ProgressUnit.Moves
                    ? L.P(p.Total, "{0} — {1} of {2} moves", L.T(p.Message), p.Completed, p.Total)
                    : L.P(p.Total, "{0} — {1} of {2} grains", L.T(p.Message), p.Completed, p.Total);
            RunPage.Report(ProgressFraction, ProgressText, L.T(p.Message));
        });

        try
        {
            var result = await _simulation.RunAsync(config, null, NewRun.RunNeper, progress, _runCancellation.Token);
            ProgressText = L.F("Finished {0} in {1:0.0} s", result.RunId, result.Duration.TotalSeconds);
            ProgressFraction = 1;
            RunPage.End(ProgressText);
            _settings.AddResultFolder(config.TargetPath);
            RefreshRuns();
            if (History.AllRuns.FirstOrDefault(r => r.Run.WorkspaceDir == result.Workspace.WorkspaceDir) is { } row)
                OpenRun(row.Run);
            else
                OpenRun(result.Workspace.WorkspaceDir);
            // Its Setup is the editor as it is (not reloaded from the run, which would replace
            // an empty seed with the one drawn).
            if (ContextRun is { } ran) _setupFor = ran.Summary.WorkspaceDir;
        }
        catch (OperationCanceledException)
        {
            ProgressText = L.T("Run stopped.");
            RunPage.End(ProgressText);
        }
        catch (Exception ex)
        {
            ProgressText = null;
            RunError = ex.Message;
            RunPage.End(ex.Message);
        }
        finally
        {
            IsRunning = false;
            _runCancellation.Dispose();
            _runCancellation = null;
        }
    }

    [RelayCommand(CanExecute = nameof(IsRunning))]
    private void Stop()
    {
        _runCancellation?.Cancel();
        ProgressText = L.T("Stopping…");
    }

    [RelayCommand]
    private void DismissError() => RunError = null;

    public void Dispose()
    {
        _runCancellation?.Cancel();
        _runCancellation?.Dispose();
        foreach (var study in _studies.Values) study.Dispose();
    }

    // ── Run actions ─────────────────────────────────────────────────────────

    [RelayCommand]
    private void RevealCurrent()
    {
        switch (CurrentPage)
        {
            case RunDetailViewModel run: Shell.Reveal(run.Summary.WorkspaceDir); break;
            case RunProgressViewModel when ContextRun is { } run: Shell.Reveal(run.Summary.WorkspaceDir); break;
            case NewRunViewModel { Editor.FilePath: { } path }: Shell.Reveal(path); break;
            case StudyViewModel study: Shell.Reveal(study.FilePath); break;
            case TessellationViewModel tess: Shell.Reveal(tess.FilePath); break;
        }
    }

    // Opens the configuration of the run in context in Setup (with its seed), to repeat or vary it.
    [RelayCommand]
    private void RerunCurrent()
    {
        if (ContextRun is not { HasManifest: true } || CurrentPage is not (RunDetailViewModel or RunProgressViewModel)) return;
        _setupFor = null;
        ShowMode(RunMode.Setup);
    }

    [RelayCommand]
    private async Task ExportTablesAsync()
    {
        if (CurrentPage is not RunDetailViewModel run || Dialogs is null) return;
        var folder = await Dialogs.PickFolderAsync(L.T("Export Tables To"));
        if (folder is null) return;
        try
        {
            TableExport.Write([run.Run], folder);
            Shell.Reveal(Path.Combine(folder, "cells.csv"));
        }
        catch (IOException ex)
        {
            RunError = ex.Message;
        }
    }

    [RelayCommand]
    private void UseConfigForSampling()
    {
        if (NewRun.Editor.Config is { } config) Orientations.UseConfig(config);
        SelectedItem = OrientationsItem;
    }

    [RelayCommand]
    private void UseConfigForGrainStructure()
    {
        if (NewRun.Editor.Config is { } config) GrainStructure.UseConfig(config);
        SelectedItem = GrainStructureItem;
    }

    // Points the New Run configuration at the inputs the Grain Structure tool just wrote.
    [RelayCommand]
    private void UseGeneratedInputs()
    {
        if (GrainStructure.Written is not { } paths) return;
        foreach (var (key, path) in new[]
                 {
                     ("tessellation_path", paths.Tessellation),
                     ("inner_cells_path", paths.InnerCells),
                     ("neighbor_matrix_path", paths.NeighborMatrix),
                     ("orientation_sample_path", paths.Orientations),
                 })
        {
            if (NewRun.Editor.Field(key) is { } field) field.Text = path;
        }
        SelectedItem = NewRunItem;
    }
}
