using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Desktop.Services;
using Tessa.Neper;
using Tessa.Voronoi;

namespace Tessa.Desktop.ViewModels;

public enum SettingsPane { General, Tools }

public sealed record ToolCheck(string Name, bool Ok, string Detail)
{
    public string IconKey => Ok ? "IconCheck" : "IconWarning";
    public string Status => Ok ? "Available" : "Not available";
}

public sealed partial class SettingsViewModel : ObservableObject
{
    private static SettingsPane s_lastPane = SettingsPane.General;
    private readonly SettingsStore _store;
    private readonly MainWindowViewModel _main;

    public SettingsViewModel(SettingsStore store, MainWindowViewModel main)
    {
        _store = store;
        _main = main;
        _pane = s_lastPane;
        _neperPath = store.Current.NeperPath ?? "";
        foreach (var f in store.Current.ResultFolders) ResultFolders.Add(f);
        RefreshChecks();
    }

    public ObservableCollection<string> ResultFolders { get; } = [];
    public ObservableCollection<ToolCheck> Checks { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(WindowTitle))] private SettingsPane _pane;
    [ObservableProperty] private string? _selectedFolder;
    [ObservableProperty] private string _neperPath;

    public string WindowTitle => Pane == SettingsPane.General ? "General" : "Tools";

    partial void OnPaneChanged(SettingsPane value) => s_lastPane = value;

    partial void OnNeperPathChanged(string value)
    {
        _store.Update(s => s with { NeperPath = value.Trim().Length == 0 ? null : value.Trim() });
        RefreshChecks();
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (_main.Dialogs is null) return;
        var folder = await _main.Dialogs.PickFolderAsync("Add Results Folder");
        if (folder is null) return;
        _store.AddResultFolder(folder);
        if (!ResultFolders.Contains(Path.GetFullPath(folder))) ResultFolders.Add(Path.GetFullPath(folder));
        _main.RefreshRuns();
    }

    [RelayCommand]
    private void RemoveFolder()
    {
        if (SelectedFolder is not { } folder) return;
        ResultFolders.Remove(folder);
        _store.Update(s => s with { ResultFolders = s.ResultFolders.Where(f => f != folder).ToList() });
        _main.RefreshRuns();
    }

    [RelayCommand]
    private async Task BrowseNeperAsync()
    {
        if (_main.Dialogs is null) return;
        if (await _main.Dialogs.OpenFileAsync("Choose the Neper executable") is { } path) NeperPath = path;
    }

    [RelayCommand]
    private void RefreshChecks()
    {
        Checks.Clear();
        try
        {
            Checks.Add(new ToolCheck("voro++ library", true, $"libtessa_voro, ABI version {FeretGeometry.EnsureNativeLibrary()}"));
        }
        catch (GeometryException ex)
        {
            Checks.Add(new ToolCheck("voro++ library", false, ex.Message));
        }

        var neper = _store.Current.NeperPath is { Length: > 0 } p
            ? (File.Exists(p) ? p : null)
            : NeperExecutable.Discover();
        Checks.Add(neper is not null
            ? new ToolCheck("Neper", true, neper)
            : new ToolCheck("Neper", false, "Not found. Install Neper or choose its executable below; without it, runs write Neper's input files only."));
    }
}
