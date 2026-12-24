using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Design.Localization;
using Tessa.Design.Theme;
using Tessa.Desktop.Services;
using Tessa.Neper;
using Tessa.Voronoi;

namespace Tessa.Desktop.ViewModels;

public enum SettingsPane { General, Tools }

public sealed record ToolCheck(string Name, bool Ok, string Detail)
{
    public string IconKey => Ok ? "IconCheck" : "IconWarning";
    public string Status => Ok ? L.T("Available") : L.T("Not available");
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
        main.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.TextSizePercent)) OnPropertyChanged(nameof(SelectedTextSize));
        };
        RefreshChecks();
    }

    // Language: each name in its own language; System says which one it resolves to.
    public sealed record LanguageOption(AppLanguage Value, string Name);

    public IReadOnlyList<LanguageOption> Languages { get; } =
    [
        new(AppLanguage.System, L.F("System ({0})", L.SystemLanguage() == "cs" ? "Čeština" : "English")),
        new(AppLanguage.English, "English"),
        new(AppLanguage.Czech, "Čeština"),
    ];

    public LanguageOption SelectedLanguage
    {
        get => Languages.First(l => l.Value == _store.Current.Language);
        set
        {
            if (value is null || value.Value == _store.Current.Language) return;
            _store.Update(s => s with { Language = value.Value });
            OnPropertyChanged();
            OnPropertyChanged(nameof(LanguageNeedsRestart));
        }
    }

    // The language is applied at startup.
    // Appearance: applied at once.
    public AppAppearance Appearance
    {
        get => _store.Current.Appearance;
        set
        {
            if (value == _store.Current.Appearance) return;
            _store.Update(s => s with { Appearance = value });
            if (Avalonia.Application.Current is { } app) DesignTheme.ApplyAppearance(app, value);
            OnPropertyChanged();
        }
    }

    // Text size: applied at once (also View ▸ Bigger ⌘+, Smaller ⌘−, Actual Size ⌘0).
    public sealed record TextSizeOption(int Percent, string Name);

    public IReadOnlyList<TextSizeOption> TextSizes { get; } = TextSize.Steps
        .Select(p => new TextSizeOption(p, p == 100 ? L.F("{0} % (default)", p) : L.F("{0} %", p))).ToList();

    public string TextSizeHint => Services.PlatformUi.Text(L.T("Also View ▸ Bigger (⌘+), Smaller (⌘−) and Actual Size (⌘0)."));

    public TextSizeOption SelectedTextSize
    {
        get => TextSizes.First(t => t.Percent == _main.TextSizePercent);
        set
        {
            if (value is null) return;
            _main.TextSizePercent = value.Percent;
        }
    }

    public bool LanguageNeedsRestart => L.Resolve(_store.Current.Language) != L.Language;

    public ObservableCollection<string> ResultFolders { get; } = [];
    public ObservableCollection<ToolCheck> Checks { get; } = [];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(WindowTitle))] private SettingsPane _pane;
    [ObservableProperty] private string? _selectedFolder;
    [ObservableProperty] private string _neperPath;

    public string WindowTitle => Pane == SettingsPane.General ? L.T("General") : L.T("Tools");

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
        var folder = await _main.Dialogs.PickFolderAsync(L.T("Add Results Folder"));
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
        if (await _main.Dialogs.OpenFileAsync(L.T("Choose the Neper executable")) is { } path) NeperPath = path;
    }

    [RelayCommand]
    private void RefreshChecks()
    {
        Checks.Clear();
        try
        {
            Checks.Add(new ToolCheck(L.T("voro++ library"), true, L.F("libtessa_voro, ABI version {0}", FeretGeometry.EnsureNativeLibrary())));
        }
        catch (GeometryException ex)
        {
            Checks.Add(new ToolCheck(L.T("voro++ library"), false, ex.Message));
        }

        var neper = _store.Current.NeperPath is { Length: > 0 } p
            ? (File.Exists(p) ? p : null)
            : NeperExecutable.Discover();
        Checks.Add(neper is null
            ? new ToolCheck("Neper", false, L.T("Not found. Install Neper or choose its executable below; without it, runs write Neper's input files only."))
            : NeperVersion.Detect(neper) switch
            {
                // Neper 7 reads seed weights as w = r² (TwoScaleExport.SeedWeight).
                { IsAtLeast7: true } v => new ToolCheck("Neper", true, L.F("{0} · version {1}, Neper 7 inputs (weights w = r²)", neper, v.Text)),
                { } v => new ToolCheck("Neper", true, L.F("{0} · version {1}, inputs for Neper 6 and older", neper, v.Text)),
                null => new ToolCheck("Neper", true, L.F("{0} · version unknown; inputs are written for Neper 6 and older", neper)),
            });
    }
}
