using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Config;
using Tessa.Desktop.Services;

namespace Tessa.Desktop.ViewModels;

public enum SolverChoice { FromConfig, Deterministic, Annealing }

public enum PolicyChoice { FromConfig, RunsSubdir, TargetSubdir }

public sealed record FieldRow(string Label, string Value);

public sealed partial class RunViewModel : ObservableObject
{
    private readonly string _projectRoot;
    private readonly Action? _onRunFinished;
    private readonly StringBuilder _log = new();

    public Func<Task<string?>>? ConfigPicker { get; set; }

    public ObservableCollection<FieldRow> ConfigFields { get; } = [];
    public ObservableCollection<FieldRow> ResultFields { get; } = [];

    [ObservableProperty] private string _configPath = "";
    [ObservableProperty] private string _seedText = "";
    [ObservableProperty] private string _runIdText = "";
    [ObservableProperty] private SolverChoice _solver = SolverChoice.FromConfig;
    [ObservableProperty] private PolicyChoice _policy = PolicyChoice.FromConfig;
    [ObservableProperty] private string _statusText = "Idle";
    [ObservableProperty] private string _statusDetail = "No run started yet.";
    [ObservableProperty] private string? _errorText;
    [ObservableProperty] private string _logText = "";
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isSucceeded;
    [ObservableProperty] private bool _isFailed;
    [ObservableProperty] private string? _artifactsDir;

    public RunViewModel(string projectRoot, Action? onRunFinished = null)
    {
        _projectRoot = projectRoot;
        _onRunFinished = onRunFinished;

        var bundled = Path.Combine(projectRoot, "examples", "tiny", "config.json");
        if (File.Exists(bundled))
        {
            _configPath = bundled;
            ReloadConfig();
        }
    }

    public bool HasLog => LogText.Length > 0;
    public bool HasError => !string.IsNullOrEmpty(ErrorText);
    public bool HasResult => ResultFields.Count > 0;
    public bool HasConfigFields => ConfigFields.Count > 0;
    public bool CanReveal => ArtifactsDir is not null;
    public string ConfigDisplayName =>
        ConfigPath.Length == 0 ? "No config selected" : Path.GetFileName(ConfigPath);

    partial void OnConfigPathChanged(string value)
    {
        OnPropertyChanged(nameof(ConfigDisplayName));
        ReloadConfig();
    }

    partial void OnSeedTextChanged(string value) => ReloadConfig();
    partial void OnRunIdTextChanged(string value) => ReloadConfig();
    partial void OnSolverChanged(SolverChoice value) => ReloadConfig();
    partial void OnPolicyChanged(PolicyChoice value) => ReloadConfig();
    partial void OnLogTextChanged(string value) => OnPropertyChanged(nameof(HasLog));
    partial void OnErrorTextChanged(string? value) => OnPropertyChanged(nameof(HasError));
    partial void OnArtifactsDirChanged(string? value) => OnPropertyChanged(nameof(CanReveal));

    [RelayCommand]
    private async Task BrowseConfigAsync()
    {
        if (ConfigPicker is null) return;
        if (await ConfigPicker() is { } picked) ConfigPath = picked;
    }

    [RelayCommand]
    private void Validate()
    {
        ReloadConfig();
        if (!HasError)
        {
            StatusText = "Valid";
            StatusDetail = $"{ConfigDisplayName} passed validation.";
        }
    }

    [RelayCommand]
    private void RevealArtifacts()
    {
        if (ArtifactsDir is { } dir) Reveal.InFileManager(dir);
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        if (IsRunning || ConfigPath.Length == 0) return;

        IsRunning = true;
        IsSucceeded = false;
        IsFailed = false;
        ErrorText = null;
        ArtifactsDir = null;
        ResultFields.Clear();
        OnPropertyChanged(nameof(HasResult));
        _log.Clear();
        LogText = "";
        StatusText = "Running";
        StatusDetail = "Executing simulation pipeline…";

        var progress = new Progress<string>(line =>
        {
            _log.AppendLine(line);
            LogText = _log.ToString();
        });

        try
        {
            var outcome = await RunService.RunAsync(
                ConfigPath, BuildOverrides(), _projectRoot, progress);

            foreach (var key in new[]
            {
                "status", "run_id", "seed", "solver_backend", "solver_status",
                "workspace_dir", "artifacts_dir", "log_file",
            })
            {
                if (outcome.Result.TryGetValue(key, out var value))
                    ResultFields.Add(new FieldRow(Humanize(key), value));
            }

            ArtifactsDir = outcome.Result.GetValueOrDefault("artifacts_dir");
            IsSucceeded = true;
            StatusText = "Completed";
            StatusDetail =
                $"Finished in {outcome.Duration.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture)}s " +
                $"· run {outcome.Result.GetValueOrDefault("run_id") ?? "?"}";
        }
        catch (ConfigException ex)
        {
            IsFailed = true;
            StatusText = "Invalid config";
            StatusDetail = "The run did not start.";
            ErrorText = ex.Message;
        }
        catch (Exception ex)
        {
            IsFailed = true;
            StatusText = "Failed";
            StatusDetail = "The run stopped with an error.";
            ErrorText = ex.Message;
        }
        finally
        {
            IsRunning = false;
            OnPropertyChanged(nameof(HasResult));
            _onRunFinished?.Invoke();
        }
    }

    private ConfigOverrides BuildOverrides() => new()
    {
        Seed = int.TryParse(SeedText, out var seed) ? seed : null,
        RunId = string.IsNullOrWhiteSpace(RunIdText) ? null : RunIdText.Trim(),
        RunWorkdirPolicy = Policy switch
        {
            PolicyChoice.RunsSubdir => RunWorkdirPolicy.RunsSubdir,
            PolicyChoice.TargetSubdir => RunWorkdirPolicy.TargetSubdir,
            _ => null,
        },
        SolverBackend = Solver switch
        {
            SolverChoice.Deterministic => SolverBackend.Deterministic,
            SolverChoice.Annealing => SolverBackend.Annealing,
            _ => null,
        },
    };

    private void ReloadConfig()
    {
        ConfigFields.Clear();

        if (ConfigPath.Length == 0)
        {
            ErrorText = null;
            OnPropertyChanged(nameof(HasConfigFields));
            return;
        }

        try
        {
            var config = RunService.Load(ConfigPath, BuildOverrides());
            ErrorText = null;

            ConfigFields.Add(new FieldRow("Macroscopic strain", Num(config.MacroscopicStrain)));
            ConfigFields.Add(new FieldRow("Kappa", Num(config.Kappa)));
            ConfigFields.Add(new FieldRow("Max lamellae / cell", config.MaxLamellaePerCell.ToString()));
            ConfigFields.Add(new FieldRow("Lamella width", $"{Num(config.MinLamellaWidth)} – {Num(config.MaxLamellaWidth)}"));
            ConfigFields.Add(new FieldRow("Min distance (endpoints)", Num(config.MinDistanceFromEndpoints)));
            ConfigFields.Add(new FieldRow("Min distance (lamellae)", Num(config.MinDistanceAmongLamellae)));
            ConfigFields.Add(new FieldRow("Growth rates", string.Join(", ", config.GrowthRates.Select(Num))));
            ConfigFields.Add(new FieldRow("u / v", $"[{string.Join(" ", config.Us.Select(Num))}]  [{string.Join(" ", config.Vs.Select(Num))}]"));
            ConfigFields.Add(new FieldRow("Strain model", config.Strain));
            ConfigFields.Add(new FieldRow("Moving average", config.UseMovingAverage ? "Yes" : "No"));
            ConfigFields.Add(new FieldRow("Solver backend", config.SolverBackend.ToString()));
            ConfigFields.Add(new FieldRow("Workspace policy", config.RunWorkdirPolicy.ToString()));
            ConfigFields.Add(new FieldRow("Seed", config.Seed?.ToString() ?? "random per run"));
            ConfigFields.Add(new FieldRow("Target path", config.TargetPath));

            if (config.DeprecationNotices.Count > 0)
                ErrorText = string.Join("\n", config.DeprecationNotices);
        }
        catch (ConfigException ex)
        {
            ErrorText = ex.Message;
            StatusText = "Invalid config";
            StatusDetail = "Fix the configuration before running.";
        }

        OnPropertyChanged(nameof(HasConfigFields));
    }

    private static string Num(double value) =>
        value.ToString("0.####", CultureInfo.InvariantCulture);

    private static string Humanize(string key) =>
        string.Join(' ', key.Split('_').Select((word, index) => index == 0
            ? char.ToUpperInvariant(word[0]) + word[1..]
            : word));
}
