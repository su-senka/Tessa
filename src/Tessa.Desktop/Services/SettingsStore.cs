using System.Text.Json;

namespace Tessa.Desktop.Services;

public sealed record AppSettings
{
    // Folders searched (recursively) for run workspaces; run targets are added automatically.
    public List<string> ResultFolders { get; init; } = [];
    public string? LastConfigPath { get; init; }

    // study.json files shown in the sidebar, most recent first.
    public List<string> StudyFiles { get; init; } = [];

    // Run folders removed from the sidebar (their files are kept); View ▸ Show Hidden Runs
    // brings them back.
    public List<string> HiddenRuns { get; init; } = [];

    // Neper .tess files shown in the sidebar, most recent first.
    public List<string> TessellationFiles { get; init; } = [];

    // Overrides Neper discovery (TESSA_NEPER, then PATH).
    public string? NeperPath { get; init; }

    // The interface language (a change takes effect after a restart).
    public Tessa.Design.Localization.AppLanguage Language { get; init; } = Tessa.Design.Localization.AppLanguage.System;

    // Settings ▸ General ▸ Appearance.
    public Tessa.Design.Theme.AppAppearance Appearance { get; init; } = Tessa.Design.Theme.AppAppearance.Dark;

    // Settings ▸ General ▸ Text size, in percent (Tessa.Design.Theme.TextSize.Steps).
    public int TextSize { get; init; } = 100;

    public bool SidebarVisible { get; init; } = true;
    public bool InspectorVisible { get; init; } = true;

    // The colour map for scalars (sections, 3D, charts): viridis or cividis.
    public Rendering.ScalarColormap ScalarColormap { get; init; } = Rendering.ScalarColormap.Viridis;
}

// Settings live in ~/Library/Application Support/Tessa/settings.json (the platform's
// local application data folder elsewhere).
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    private readonly string _path;

    public SettingsStore(string? path = null)
    {
        _path = path ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Tessa", "settings.json");
        Current = Load();
    }

    public AppSettings Current { get; private set; }

    // The folder holding the settings file; the app keeps its own data next to it.
    public string DataDirectory => Path.GetDirectoryName(Path.GetFullPath(_path))!;

    public event EventHandler? Changed;

    public void Update(Func<AppSettings, AppSettings> change)
    {
        Current = change(Current);
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(Current, Options));
        }
        catch (IOException)
        {
            // Settings are a convenience; failing to save them must not break the app.
        }
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void AddResultFolder(string folder)
    {
        var full = Path.GetFullPath(folder);
        if (Current.ResultFolders.Contains(full, StringComparer.Ordinal)) return;
        Update(s => s with { ResultFolders = [.. s.ResultFolders, full] });
    }

    public void AddStudy(string studyFile)
    {
        var full = Path.GetFullPath(studyFile);
        Update(s => s with { StudyFiles = [full, .. s.StudyFiles.Where(f => !string.Equals(f, full, StringComparison.Ordinal))] });
    }

    public void RemoveStudy(string studyFile) =>
        Update(s => s with { StudyFiles = [.. s.StudyFiles.Where(f => !string.Equals(f, Path.GetFullPath(studyFile), StringComparison.Ordinal))] });

    public void AddTessellation(string tessFile)
    {
        var full = Path.GetFullPath(tessFile);
        Update(s => s with { TessellationFiles = [full, .. s.TessellationFiles.Where(f => !string.Equals(f, full, StringComparison.Ordinal))] });
    }

    public void RemoveTessellation(string tessFile) =>
        Update(s => s with { TessellationFiles = [.. s.TessellationFiles.Where(f => !string.Equals(f, Path.GetFullPath(tessFile), StringComparison.Ordinal))] });

    public void HideRun(string workspaceDir)
    {
        var full = Path.GetFullPath(workspaceDir);
        if (Current.HiddenRuns.Contains(full, StringComparer.Ordinal)) return;
        Update(s => s with { HiddenRuns = [.. s.HiddenRuns, full] });
    }

    public void ForgetHiddenRun(string workspaceDir) =>
        Update(s => s with { HiddenRuns = [.. s.HiddenRuns.Where(f => !string.Equals(f, Path.GetFullPath(workspaceDir), StringComparison.Ordinal))] });

    public void ShowHiddenRuns() => Update(s => s with { HiddenRuns = [] });

    private AppSettings Load()
    {
        try
        {
            return File.Exists(_path)
                ? JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_path), Options) ?? new AppSettings()
                : new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return new AppSettings();
        }
    }
}
