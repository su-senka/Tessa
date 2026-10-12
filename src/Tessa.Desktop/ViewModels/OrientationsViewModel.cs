using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Config;
using Tessa.Infra;
using Tessa.Texture;

namespace Tessa.Desktop.ViewModels;

public sealed partial class TextureComponentRow : ObservableObject
{
    [ObservableProperty] private string _kappa = "0";
    [ObservableProperty] private string _u = "0 0 1";
    [ObservableProperty] private string _v = "1 1 1";
}

// Orientation sampling (port of osamp.py): textured or uniform orientations, optionally
// averaged over grain neighbours.
public sealed partial class OrientationsViewModel : ObservableObject, IPage
{
    public string Title => "Orientation Sampling";
    public string? Subtitle => "One orientation per grain, written as Bunge Euler angles";

    public ObservableCollection<TextureComponentRow> Components { get; } = [new()];

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _neighborsPath = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _outputPath = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _inputPath = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private bool _movingAverage;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _seed = "42";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private string? _status;
    [ObservableProperty] private IReadOnlyList<double[]>? _sample;

    public object? Inspector => new InfoSection[]
    {
        new("About", [
            new InfoRow("Method", "Rejection sampling with exp(Σ κ·tilt(g, v, u))"),
            new InfoRow("Reproducibility", "NumPy-compatible random stream; seed 42 reproduces the original osamp.py"),
        ]),
        new("Command", [new InfoRow("tessa", CommandLine)]),
    };

    public string CommandLine
    {
        get
        {
            var args = new List<string> { "tessa sample-orientations", $"--neighbors {Quote(NeighborsPath)}", $"--out {Quote(OutputPath)}" };
            args.Add($"--kappa {string.Join(",", Components.Select(c => c.Kappa))}");
            args.Add($"--u \"{string.Join(";", Components.Select(c => c.U))}\"");
            args.Add($"--v \"{string.Join(";", Components.Select(c => c.V))}\"");
            if (MovingAverage) args.Add("--moving-average");
            if (InputPath.Length > 0) args.Add($"--input {Quote(InputPath)}");
            if (Seed != "42") args.Add($"--seed {Seed}");
            return string.Join(" ", args);
        }
    }

    // Fills the form from a config's texture settings.
    public void UseConfig(AppConfig config)
    {
        NeighborsPath = config.NeighborMatrixPath;
        MovingAverage = config.UseMovingAverage;
        Components.Clear();
        Components.Add(new TextureComponentRow
        {
            Kappa = config.Kappa.ToString("R", CultureInfo.InvariantCulture),
            U = string.Join(" ", config.Us.Select(x => x.ToString("R", CultureInfo.InvariantCulture))),
            V = string.Join(" ", config.Vs.Select(x => x.ToString("R", CultureInfo.InvariantCulture))),
        });
        OnPropertyChanged(nameof(Inspector));
    }

    [RelayCommand]
    private void AddComponent()
    {
        Components.Add(new TextureComponentRow());
        OnPropertyChanged(nameof(Inspector));
    }

    [RelayCommand]
    private void RemoveComponent(TextureComponentRow row)
    {
        if (Components.Count > 1) Components.Remove(row);
        OnPropertyChanged(nameof(Inspector));
    }

    [RelayCommand]
    private async Task GenerateAsync()
    {
        Error = null;
        Status = null;
        try
        {
            if (NeighborsPath.Length == 0) throw new ArgumentException("Choose the neighbour matrix (it sets the number of grains).");
            if (OutputPath.Length == 0) throw new ArgumentException("Choose where to save the orientations.");
            if (!uint.TryParse(Seed, NumberStyles.Integer, CultureInfo.InvariantCulture, out var seed))
                throw new ArgumentException("The seed must be a non-negative integer.");

            var components = Cli.ParseComponents(Components);
            var request = new SamplingRequest
            {
                Components = components,
                Neighbors = OrientationSampling.ReadNeighborMatrix(NeighborsPath),
                MovingAverage = MovingAverage || InputPath.Length > 0,
                InputSample = InputPath.Length > 0 ? OrientationSampling.ReadSample(InputPath) : null,
                Seed = seed,
            };

            IsBusy = true;
            var sample = await Task.Run(() => OrientationSampling.Run(request));
            Filesystem.WriteText(OutputPath, OrientationSampling.Format(sample));
            Sample = sample;
            Status = $"Wrote {sample.Count} orientations to {Path.GetFileName(OutputPath)}.";
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or IOException or InvalidOperationException)
        {
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string Quote(string path) => path.Length == 0 ? "<path>" : path.Contains(' ') ? $"\"{path}\"" : path;

    private static class Cli
    {
        public static List<TextureComponent> ParseComponents(IEnumerable<TextureComponentRow> rows) =>
            rows.Select((r, i) => new TextureComponent(
                Parse(r.Kappa, $"κ of component {i + 1}"),
                Vector(r.U, $"u of component {i + 1}"),
                Vector(r.V, $"v of component {i + 1}"))).ToList();

        private static double Parse(string text, string what) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v
                : throw new FormatException($"{what} must be a number.");

        private static double[] Vector(string text, string what)
        {
            var parts = text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
            return parts.Length == 3 ? parts.Select(p => Parse(p, what)).ToArray()
                : throw new FormatException($"{what} needs three numbers, e.g. “0 0 1”.");
        }
    }
}
