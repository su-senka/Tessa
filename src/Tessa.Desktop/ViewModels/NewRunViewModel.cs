using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Config;
using Tessa.Desktop.Services;
using Tessa.Runner;
using Tessa.Desktop.Localization;

namespace Tessa.Desktop.ViewModels;

// "New Run": edit a config and run it. The run itself is owned by the shell
// (MainWindowViewModel) so its progress stays visible while browsing other pages.
public sealed partial class NewRunViewModel : ObservableObject, IPage
{
    private readonly SettingsStore _settings;

    public NewRunViewModel(SettingsStore settings)
    {
        _settings = settings;
        Editor.Validated += (_, _) => UpdateInspector();

        var initial = settings.Current.LastConfigPath is { } last && File.Exists(last) ? last : RepoLocator.ExampleConfig(settings.DataDirectory);
        if (initial is not null)
        {
            try { Editor.Load(initial); }
            catch (Exception ex) when (ex is IOException or ConfigException or System.Text.Json.JsonException) { }
        }
        UpdateInspector();
    }

    public ConfigEditorViewModel Editor { get; } = new();

    public string Title => L.T("New Run");
    public string? Subtitle => Editor.DisplayName;

    [ObservableProperty] private object? _inspector;
    [ObservableProperty] private bool _runNeper = true;

    public ObservableCollection<string> ValidationMessages { get; } = [];

    public void Open(string path)
    {
        Editor.Load(path);
        _settings.Update(s => s with { LastConfigPath = Editor.FilePath });
        OnPropertyChanged(nameof(Subtitle));
    }

    // Loads the configuration recorded in a run's manifest (absolute paths, seed filled in).
    public void LoadFromRun(JsonObject manifestConfig, string runName)
    {
        var config = (JsonObject)manifestConfig.DeepClone();
        config.Remove("run_id");
        Editor.Load(config, Environment.CurrentDirectory, filePath: null);
        OnPropertyChanged(nameof(Subtitle));
        _ = runName;
    }

    public void Save(string path)
    {
        Editor.Save(path);
        _settings.Update(s => s with { LastConfigPath = Editor.FilePath });
        OnPropertyChanged(nameof(Subtitle));
    }

    private void UpdateInspector()
    {
        OnPropertyChanged(nameof(Subtitle));
        var rows = new List<InfoRow>();
        if (Editor.Config is { } c)
        {
            rows.Add(new InfoRow(L.T("Status"), L.T("Ready to run")));
            rows.Add(new InfoRow(L.T("Results"), c.TargetPath));
            rows.Add(new InfoRow(L.T("Seed"), c.Seed?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? L.T("Random (recorded in run.json)")));
            rows.Add(new InfoRow(L.T("Model"), c.Model.IsReferenceModel ? L.T("Reference model") : L.T("Modified — see Model section")));
        }
        else
        {
            rows.Add(new InfoRow(L.T("Status"), L.P(Editor.ErrorCount, "{0} problem|{0} problems")));
        }

        Inspector = new InfoSection[]
        {
            new(L.T("Configuration"), rows),
            new(L.T("Produces"),
            [
                new InfoRow("results.json", L.T("Twinning, thresholds and lamellae per grain")),
                new InfoRow("small.tess, 2scale.tess", RunNeper ? L.T("Neper tessellations of grains and lamellae") : L.T("Neper inputs only (Neper not run)")),
                new InfoRow("run.json", L.T("Manifest: version, seed, inputs, timings")),
            ]),
        };
    }

    partial void OnRunNeperChanged(bool value) => UpdateInspector();
}
