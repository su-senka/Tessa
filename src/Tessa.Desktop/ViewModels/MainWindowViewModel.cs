using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Analysis;
using Tessa.Config;
using Tessa.Desktop.Services;
using Tessa.Runner;

namespace Tessa.Desktop.ViewModels;

// File pickers, implemented by the window (StorageProvider).
public interface IDialogs
{
    Task<string?> OpenFileAsync(string title, IReadOnlyList<string>? patterns = null);
    Task<string?> SaveFileAsync(string title, string suggestedName, IReadOnlyList<string>? patterns = null);
    Task<string?> PickFolderAsync(string title);
}

public sealed record SidebarHeader(string Title);

public sealed record SidebarItem(string Title, string? Subtitle, string IconKey, Func<IPage> Page, RunSummary? Run = null)
{
    public bool HasSubtitle => Subtitle is not null;
    public bool IsModified => Run?.IsReferenceModel == false;
}

public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    private readonly SettingsStore _settings;
    private readonly SimulationService _simulation;
    private CancellationTokenSource? _runCancellation;
    private object? _lastSelection;

    public MainWindowViewModel(SettingsStore settings)
    {
        _settings = settings;
        _simulation = new SimulationService(settings);
        NewRun = new NewRunViewModel(settings);
        NewRun.Editor.Validated += (_, _) => RunCommand.NotifyCanExecuteChanged();
        _sidebarVisible = settings.Current.SidebarVisible;
        _inspectorVisible = settings.Current.InspectorVisible;

        NewRunItem = new SidebarItem("New Run", null, "IconNew", () => NewRun);
        GrainStructureItem = new SidebarItem("Grain Structure", null, "IconGrains", () => GrainStructure);
        OrientationsItem = new SidebarItem("Orientation Sampling", null, "IconOrientation", () => Orientations);
        RegressionItem = new SidebarItem("Regression", null, "IconRegression", () => Regression);

        RefreshRuns();
        SelectedItem = NewRunItem;
    }

    public IDialogs? Dialogs { get; set; }

    public NewRunViewModel NewRun { get; }
    public GrainStructureViewModel GrainStructure { get; } = new();
    public OrientationsViewModel Orientations { get; } = new();
    public RegressionViewModel Regression { get; } = new();

    public SidebarItem NewRunItem { get; }
    public SidebarItem GrainStructureItem { get; }
    public SidebarItem OrientationsItem { get; }
    public SidebarItem RegressionItem { get; }

    public ObservableCollection<object> SidebarItems { get; } = [];

    [ObservableProperty] private object? _selectedItem;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector), nameof(IsRunPage), nameof(ShowRunButton))] private IPage? _currentPage;
    [ObservableProperty] private bool _sidebarVisible;
    [ObservableProperty] private bool _inspectorVisible;

    // Run state (shown in the toolbar on every page).
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(RunCommand), nameof(StopCommand))] [NotifyPropertyChangedFor(nameof(ShowRunButton))] private bool _isRunning;
    [ObservableProperty] private double _progressFraction;
    [ObservableProperty] private string? _progressText;
    [ObservableProperty] private string? _runError;

    public object? Inspector => CurrentPage?.Inspector;
    public bool IsRunPage => CurrentPage is RunDetailViewModel;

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
                RunError = $"Could not open {item.Title}: {ex.Message}";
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
        if (e.PropertyName == nameof(IPage.Inspector)) OnPropertyChanged(nameof(Inspector));
    }

    partial void OnSidebarVisibleChanged(bool value) => _settings.Update(s => s with { SidebarVisible = value });
    partial void OnInspectorVisibleChanged(bool value) => _settings.Update(s => s with { InspectorVisible = value });

    // ── Navigation ──────────────────────────────────────────────────────────

    [RelayCommand]
    public void RefreshRuns()
    {
        var folders = _settings.Current.ResultFolders.ToList();
        if (NewRun.Editor.Config is { } config) folders.Add(config.TargetPath);
        var runs = RunLibrary.Discover(folders.Distinct(StringComparer.Ordinal)).Take(50).ToList();

        var selected = SelectedItem;
        SidebarItems.Clear();
        SidebarItems.Add(new SidebarHeader("Simulation"));
        SidebarItems.Add(NewRunItem);
        SidebarItems.Add(new SidebarHeader("Runs"));
        foreach (var run in runs)
            SidebarItems.Add(new SidebarItem(run.Name, run.Subtitle, "IconRun", () => new RunDetailViewModel(run), run));
        SidebarItems.Add(new SidebarHeader("Tools"));
        SidebarItems.Add(GrainStructureItem);
        SidebarItems.Add(OrientationsItem);
        SidebarItems.Add(RegressionItem);
        OnPropertyChanged(nameof(HasRuns));

        // Keep the selection on the same run after a refresh.
        if (selected is SidebarItem { Run: { } r })
            SelectedItem = SidebarItems.OfType<SidebarItem>().FirstOrDefault(i => i.Run?.WorkspaceDir == r.WorkspaceDir) ?? NewRunItem;
    }

    [RelayCommand]
    private void ShowNewRun() => SelectedItem = NewRunItem;

    [RelayCommand]
    private void ToggleSidebar() => SidebarVisible = !SidebarVisible;

    [RelayCommand]
    private void ToggleInspector() => InspectorVisible = !InspectorVisible;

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
        var path = await Dialogs.OpenFileAsync("Open Configuration", ["*.json"]);
        if (path is null) return;
        try
        {
            NewRun.Open(path);
            RunError = null;
        }
        catch (Exception ex) when (ex is IOException or ConfigException or System.Text.Json.JsonException)
        {
            RunError = $"Could not open {Path.GetFileName(path)}: {ex.Message}";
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
        var path = await Dialogs.SaveFileAsync("Save Configuration", NewRun.Editor.FilePath is { } p ? Path.GetFileName(p) : "config.json", ["*.json"]);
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
        var folder = await Dialogs.PickFolderAsync("Add Results Folder");
        if (folder is null) return;
        _settings.AddResultFolder(folder);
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
        ProgressText = "Starting…";
        _runCancellation = new CancellationTokenSource();

        // Progress<T> marshals reports back to the UI thread.
        var progress = new Progress<PipelineProgress>(p =>
        {
            ProgressFraction = p.OverallFraction;
            ProgressText = p.Total > 0
                ? $"{p.Message} — {p.Completed} of {p.Total} grains"
                : $"{p.Message} ({p.StageNumber} of {PipelineProgress.StageCount})";
        });

        try
        {
            var result = await _simulation.RunAsync(config, null, NewRun.RunNeper, progress, _runCancellation.Token);
            ProgressText = string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"Finished {result.RunId} in {result.Duration.TotalSeconds:0.0} s");
            ProgressFraction = 1;
            _settings.AddResultFolder(config.TargetPath);
            RefreshRuns();
            SelectedItem = SidebarItems.OfType<SidebarItem>()
                .FirstOrDefault(i => i.Run?.WorkspaceDir == result.Workspace.WorkspaceDir) ?? SelectedItem;
        }
        catch (OperationCanceledException)
        {
            ProgressText = "Run stopped.";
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
        ProgressText = "Stopping…";
    }

    [RelayCommand]
    private void DismissError() => RunError = null;

    public void Dispose()
    {
        _runCancellation?.Cancel();
        _runCancellation?.Dispose();
    }

    // ── Run actions ─────────────────────────────────────────────────────────

    [RelayCommand]
    private void RevealCurrent()
    {
        switch (CurrentPage)
        {
            case RunDetailViewModel run: Shell.Reveal(run.Summary.WorkspaceDir); break;
            case NewRunViewModel { Editor.FilePath: { } path }: Shell.Reveal(path); break;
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
        var folder = await Dialogs.PickFolderAsync("Export Tables To");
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
