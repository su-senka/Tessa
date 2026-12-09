using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Analysis;
using Tessa.Config;
using Tessa.Desktop.Services;
using Tessa.Runner;
using Tessa.Desktop.Localization;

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

public sealed record SidebarHeader(string Title);

public sealed record SidebarItem(string Title, string? Subtitle, string IconKey, Func<IPage> Page, RunSummary? Run = null,
    string? StudyFile = null, string? TessFile = null)
{
    public bool HasSubtitle => Subtitle is not null;
    public bool IsModified => Run?.IsReferenceModel == false;
    public string? Tooltip => Run?.WorkspaceDir ?? StudyFile ?? TessFile;
    public bool IsRun => Run is not null;

    // Runs, studies and tessellations can be taken off the sidebar; New Run and the tools can't.
    public bool CanRemove => Run is not null || StudyFile is not null || TessFile is not null;
}

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly SettingsStore _settings;
    private readonly SimulationService _simulation;
    private CancellationTokenSource? _runCancellation;
    private object? _lastSelection;
    private readonly Dictionary<string, StudyViewModel> _studies = new(StringComparer.Ordinal);

    public MainWindowViewModel(SettingsStore settings)
    {
        _settings = settings;
        _simulation = new SimulationService(settings);
        NewRun = new NewRunViewModel(settings);
        NewRun.Editor.Validated += (_, _) => RunCommand.NotifyCanExecuteChanged();
        _sidebarVisible = settings.Current.SidebarVisible;
        _inspectorVisible = settings.Current.InspectorVisible;

        NewRunItem = new SidebarItem(L.T("New Run"), null, "IconNew", () => NewRun);
        GrainStructureItem = new SidebarItem(L.T("Grain Structure"), null, "IconGrains", () => GrainStructure);
        OrientationsItem = new SidebarItem(L.T("Orientation Sampling"), null, "IconOrientation", () => Orientations);
        RegressionItem = new SidebarItem(L.T("Regression"), null, "IconRegression", () => Regression);
        CompareItem = new SidebarItem(L.T("Compare Runs"), null, "IconCompare", () => Compare);

        RefreshRuns();
        SelectedItem = NewRunItem;
    }

    public IDialogs? Dialogs { get; set; }

    public NewRunViewModel NewRun { get; }
    public GrainStructureViewModel GrainStructure { get; } = new();
    public OrientationsViewModel Orientations { get; } = new();
    public RegressionViewModel Regression { get; } = new();
    public CompareViewModel Compare { get; } = new();

    public SidebarItem NewRunItem { get; }
    public SidebarItem GrainStructureItem { get; }
    public SidebarItem OrientationsItem { get; }
    public SidebarItem RegressionItem { get; }
    public SidebarItem CompareItem { get; }

    public ObservableCollection<object> SidebarItems { get; } = [];

    [ObservableProperty] private object? _selectedItem;
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Inspector), nameof(InspectorShown), nameof(IsRunPage), nameof(IsStudyPage), nameof(ShowRunButton))]
    [NotifyCanExecuteChangedFor(nameof(HideCurrentRunCommand), nameof(TrashCurrentRunCommand))]
    private IPage? _currentPage;
    [ObservableProperty] private bool _sidebarVisible;
    [ObservableProperty] private bool _inspectorVisible;

    // Run state (shown in the toolbar on every page).
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(StopCommand))] [NotifyPropertyChangedFor(nameof(ShowRunButton))] private bool _isRunning;
    [ObservableProperty] private double _progressFraction;
    [ObservableProperty] private string? _progressText;
    [ObservableProperty] private string? _runError;

    public object? Inspector => CurrentPage?.Inspector;

    // Pages without an inspector (Compare) show no empty panel.
    public bool InspectorShown => InspectorVisible && Inspector is not null;
    public bool IsRunPage => CurrentPage is RunDetailViewModel;
    public bool IsStudyPage => CurrentPage is StudyViewModel;

    // The Run button belongs to New Run; Stop and the progress stay visible everywhere.
    public bool ShowRunButton => CurrentPage is NewRunViewModel && !IsRunning;
    public bool HasRuns => SidebarItems.OfType<SidebarItem>().Any(i => i.Run is not null);

    // Raised for the view to open windows.
    public event EventHandler? SettingsRequested;
    public event EventHandler? AboutRequested;

    partial void OnSelectedItemChanged(object? value)
    {
        if (value is SidebarHeader)
        {
            // Headers are not selectable: keep the previous selection.
            SelectedItem = _lastSelection;
            return;
        }
        _lastSelection = value;
        if (value is SidebarItem item)
        {
            try
            {
                CurrentPage = item.Page();
            }
            catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException)
            {
                RunError = L.F("Could not open {0}: {1}", item.Title, ex.Message);
            }
        }
    }

    partial void OnCurrentPageChanged(IPage? oldValue, IPage? newValue)
    {
        if (oldValue is System.ComponentModel.INotifyPropertyChanged o) o.PropertyChanged -= PageChanged;
        if (newValue is System.ComponentModel.INotifyPropertyChanged n) n.PropertyChanged += PageChanged;
    }

    private void PageChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(IPage.Inspector))
        {
            OnPropertyChanged(nameof(Inspector));
            OnPropertyChanged(nameof(InspectorShown));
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

    // ── Navigation ──────────────────────────────────────────────────────────

    [RelayCommand]
    public void RefreshRuns()
    {
        var folders = _settings.Current.ResultFolders.ToList();
        if (NewRun.Editor.Config is { } config) folders.Add(config.TargetPath);
        // Runs of a study are shown on its page, not here; hidden runs not at all.
        var hidden = _settings.Current.HiddenRuns.ToHashSet(StringComparer.Ordinal);
        var runs = RunLibrary.Discover(folders.Distinct(StringComparer.Ordinal))
            .Where(r => !IsStudyRun(r.WorkspaceDir) && !hidden.Contains(Path.GetFullPath(r.WorkspaceDir)))
            .Take(50).ToList();

        var selected = SelectedItem;
        SidebarItems.Clear();
        SidebarItems.Add(new SidebarHeader(L.T("Simulation")));
        SidebarItems.Add(NewRunItem);
        SidebarItems.Add(new SidebarHeader(L.T("Runs")));
        foreach (var run in runs)
            SidebarItems.Add(new SidebarItem(run.Name, run.Subtitle, "IconRun", () => new RunDetailViewModel(run), run));
        var studies = _settings.Current.StudyFiles.Where(File.Exists).ToList();
        if (studies.Count > 0)
        {
            SidebarItems.Add(new SidebarHeader(L.T("Studies")));
            foreach (var file in studies)
                SidebarItems.Add(StudyItem(file));
        }
        var tessellations = _settings.Current.TessellationFiles.Where(File.Exists).ToList();
        if (tessellations.Count > 0)
        {
            SidebarItems.Add(new SidebarHeader(L.T("Tessellations")));
            foreach (var file in tessellations)
                SidebarItems.Add(new SidebarItem(Path.GetFileName(file), TessellationViewModel.Describe(file), "IconGrains",
                    () => Tessellation(file), TessFile: file));
        }
        SidebarItems.Add(new SidebarHeader(L.T("Tools")));
        SidebarItems.Add(GrainStructureItem);
        SidebarItems.Add(OrientationsItem);
        SidebarItems.Add(CompareItem);
        SidebarItems.Add(RegressionItem);
        Compare.SetRuns(runs);
        OnPropertyChanged(nameof(HasRuns));
        ShowHiddenRunsCommand.NotifyCanExecuteChanged();

        // Keep the selection on the same run after a refresh.
        if (selected is SidebarItem { Run: { } r })
            SelectedItem = SidebarItems.OfType<SidebarItem>().FirstOrDefault(i => i.Run?.WorkspaceDir == r.WorkspaceDir) ?? NewRunItem;
        else if (selected is SidebarItem { StudyFile: { } f })
            SelectedItem = SidebarItems.OfType<SidebarItem>().FirstOrDefault(i => i.StudyFile == f) ?? NewRunItem;
        else if (selected is SidebarItem { TessFile: { } t })
            SelectedItem = SidebarItems.OfType<SidebarItem>().FirstOrDefault(i => i.TessFile == t) ?? NewRunItem;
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
        SelectedItem = SidebarItems.OfType<SidebarItem>().FirstOrDefault(i => i.TessFile == file);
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
        Removed(i => i.TessFile == file);
    }

    // ── Studies ─────────────────────────────────────────────────────────────

    // <study>/runs/<id> next to <study>/study.json.
    private static bool IsStudyRun(string workspaceDir)
    {
        var runs = Path.GetDirectoryName(Path.GetFullPath(workspaceDir));
        return Path.GetFileName(runs) == "runs" &&
               File.Exists(Path.Combine(Path.GetDirectoryName(runs)!, "study.json"));
    }

    private SidebarItem StudyItem(string file)
    {
        string? subtitle = _studies.TryGetValue(file, out var open) ? open.Subtitle : StoredProgress(file);
        return new SidebarItem(Path.GetFileName(Path.GetDirectoryName(file)) ?? file, subtitle, "IconStudy",
            () => Study(file), StudyFile: file);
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
        study.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(IPage.Subtitle)) UpdateStudyItem(study); };
        _studies[file] = study;
        return study;
    }

    private void UpdateStudyItem(StudyViewModel study)
    {
        int index = SidebarItems.IndexOf(SidebarItems.OfType<SidebarItem>().FirstOrDefault(i => i.StudyFile == study.FilePath)!);
        if (index < 0) return;
        bool selected = SelectedItem == SidebarItems[index];
        var item = StudyItem(study.FilePath);
        SidebarItems[index] = item;
        if (selected) SelectedItem = item; // the same page
    }

    public void OpenStudy(string file)
    {
        file = Path.GetFullPath(file);
        _settings.AddStudy(file);
        RefreshRuns();
        SelectedItem = SidebarItems.OfType<SidebarItem>().FirstOrDefault(i => i.StudyFile == file);
    }

    // Opens a run of a study (not listed in the sidebar).
    public void OpenRun(string workspaceDir)
    {
        var run = RunLibrary.Discover([workspaceDir]).FirstOrDefault();
        if (run is null) return;
        SelectedItem = null;
        CurrentPage = new RunDetailViewModel(run);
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
        if (_studies.TryGetValue(Path.GetFullPath(file), out var study))
        {
            if (study.IsRunning)
            {
                RunError = L.T("Stop the study before removing it from the sidebar.");
                return;
            }
            _studies.Remove(study.FilePath);
            study.Dispose();
        }
        _settings.RemoveStudy(file);
        Removed(i => i.StudyFile == file);
    }

    [RelayCommand]
    private void ShowNewRun() => SelectedItem = NewRunItem;

    [RelayCommand]
    private void ToggleSidebar() => SidebarVisible = !SidebarVisible;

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

    // ── Removing from the sidebar ───────────────────────────────────────────

    // Right-click ▸ Remove from Sidebar, or the row's ×: a run is hidden (its files stay; View
    // ▸ Show Hidden Runs brings it back), a study or tessellation is taken off the list.
    public void RemoveFromSidebar(SidebarItem item)
    {
        if (item.Run is { } run) HideRun(run);
        else if (item.StudyFile is { } study) RemoveStudy(study);
        else if (item.TessFile is { } tess) RemoveTessellation(tess);
    }

    private void HideRun(RunSummary run)
    {
        _settings.HideRun(run.WorkspaceDir);
        Removed(i => i.Run?.WorkspaceDir == run.WorkspaceDir);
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
        bool showing = CurrentPage is RunDetailViewModel page && page.Summary.WorkspaceDir == run.WorkspaceDir;
        if (showing) SelectedItem = NewRunItem;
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
        Removed(i => i.Run?.WorkspaceDir == run.WorkspaceDir);
    }

    // After removing an item: refresh, and leave its page if it was showing.
    private void Removed(Func<SidebarItem, bool> wasItem)
    {
        if (SelectedItem is SidebarItem item && wasItem(item)) SelectedItem = NewRunItem;
        RefreshRuns();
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

    // The menu bar's versions act on the run shown (one listed in the sidebar, not a study's).
    private RunSummary? CurrentSidebarRun =>
        CurrentPage is RunDetailViewModel page && !IsStudyRun(page.Summary.WorkspaceDir) ? page.Summary : null;

    private bool HasCurrentSidebarRun() => CurrentSidebarRun is not null;

    [RelayCommand(CanExecute = nameof(HasCurrentSidebarRun))]
    private void HideCurrentRun()
    {
        if (CurrentSidebarRun is { } run) HideRun(run);
    }

    [RelayCommand(CanExecute = nameof(HasCurrentSidebarRun))]
    private async Task TrashCurrentRunAsync()
    {
        if (CurrentSidebarRun is { } run) await MoveRunToTrashAsync(run);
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

    [RelayCommand(CanExecute = nameof(CanRun))]
    private async Task RunAsync()
    {
        if (NewRun.Editor.Config is not { } config) return;
        IsRunning = true;
        RunError = null;
        ProgressFraction = 0;
        ProgressText = L.T("Starting…");
        _runCancellation = new CancellationTokenSource();

        // Progress<T> marshals reports back to the UI thread.
        var progress = new Progress<PipelineProgress>(p =>
        {
            ProgressFraction = p.OverallFraction;
            ProgressText = p.Total > 0
                ? L.P(p.Total, "{0} — {1} of {2} grains", L.T(p.Message), p.Completed, p.Total)
                : L.F("{0} ({1} of {2})", L.T(p.Message), p.StageNumber, PipelineProgress.StageCount);
        });

        try
        {
            var result = await _simulation.RunAsync(config, null, NewRun.RunNeper, progress, _runCancellation.Token);
            ProgressText = L.F("Finished {0} in {1:0.0} s", result.RunId, result.Duration.TotalSeconds);
            ProgressFraction = 1;
            _settings.AddResultFolder(config.TargetPath);
            RefreshRuns();
            SelectedItem = SidebarItems.OfType<SidebarItem>()
                .FirstOrDefault(i => i.Run?.WorkspaceDir == result.Workspace.WorkspaceDir) ?? SelectedItem;
        }
        catch (OperationCanceledException)
        {
            ProgressText = L.T("Run stopped.");
        }
        catch (Exception ex)
        {
            ProgressText = null;
            RunError = ex.Message;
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
            case NewRunViewModel { Editor.FilePath: { } path }: Shell.Reveal(path); break;
            case StudyViewModel study: Shell.Reveal(study.FilePath); break;
            case TessellationViewModel tess: Shell.Reveal(tess.FilePath); break;
        }
    }

    // Opens the configuration of the current run in New Run (with its seed), to repeat or vary it.
    [RelayCommand]
    private void RerunCurrent()
    {
        if (CurrentPage is not RunDetailViewModel { Manifest: { } manifest } run) return;
        if (manifest["config"] is JsonObject config)
        {
            NewRun.LoadFromRun(config, run.Summary.Name);
            SelectedItem = NewRunItem;
        }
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
