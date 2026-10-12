using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Config;
using Tessa.Desktop.Services;
using Tessa.Runner;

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

    public string Title => "New Run";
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
            rows.Add(new InfoRow("Status", "Ready to run"));
            rows.Add(new InfoRow("Results", c.TargetPath));
            rows.Add(new InfoRow("Seed", c.Seed?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "Random (recorded in run.json)"));
            rows.Add(new InfoRow("Model", c.Model.IsReferenceModel ? "Reference model" : "Modified — see Model section"));
        }
        else
        {
            rows.Add(new InfoRow("Status", Editor.ErrorCount == 1 ? "1 problem" : $"{Editor.ErrorCount} problems"));
        }

        Inspector = new InfoSection[]
        {
            new("Configuration", rows),
            new("Produces",
            [
                new InfoRow("results.json", "Twinning, thresholds and lamellae per grain"),
                new InfoRow("small.tess, 2scale.tess", RunNeper ? "Neper tessellations of grains and lamellae" : "Neper inputs only (Neper not run)"),
                new InfoRow("run.json", "Manifest: version, seed, inputs, timings"),
            ]),
        };
    }

    partial void OnRunNeperChanged(bool value) => UpdateInspector();
}
