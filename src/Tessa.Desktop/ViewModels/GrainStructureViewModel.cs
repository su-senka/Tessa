using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Config;
using Tessa.Microstructure;
using Tessa.Texture;
using Tessa.Desktop.Localization;

namespace Tessa.Desktop.ViewModels;

// Generates simulation inputs from the thesis model: a Poisson–Gaussian Laguerre
// tessellation, its inner cells, the neighbour matrix and the grain orientations.
public sealed partial class GrainStructureViewModel : ObservableObject, IPage
{
    public string Title => L.T("Grain Structure");
    public string? Subtitle => L.T("Poisson–Gaussian Laguerre tessellation and orientations");

    // Thesis, Section 2.2.1.
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _intensity = "100";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _mu = "5.1";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _sigma = "1.3";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _tolerance = "0.01";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _seed = "1";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private bool _movingAverage;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _outputFolder = "";
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string? _error;
    [ObservableProperty] private string? _progressText;
    [ObservableProperty] private bool _confirmReplace;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasResult), nameof(Tiles))] private GrainStructure? _result;

    public ObservableCollection<TextureComponentRow> Components { get; } = [new()];

    // The files of the last generation, for "Use in New Run".
    public InputPaths? Written { get; private set; }

    public bool HasResult => Result is not null;

    public IReadOnlyList<StatTile> Tiles => Result is not { } g ? [] :
    [
        new(L.T("Grains"), g.Count.ToString(CultureInfo.InvariantCulture), L.P(g.InnerCells.Count, "{0} inner")),
        new(L.T("Mean grain diameter"), g.EquivalentDiameters().Average().ToString("0.000", CultureInfo.InvariantCulture),
            L.T("Volume-equivalent, in units of the cube")),
        new(L.T("Radii fit"), g.Fit.MaxRelativeError.ToString("0.0e+0", CultureInfo.InvariantCulture),
            L.F("Max relative volume error after {0} iterations", g.Fit.Iterations)),
    ];

    public object? Inspector => new InfoSection[]
    {
        new(L.T("Model"), [
            new InfoRow(L.T("Tessellation"), L.T("Laguerre tessellation of [−0.5, 1.5]³ (thesis §1.2.2)")),
            new InfoRow(L.T("Generators"), L.T("Poisson process with intensity λ0")),
            new InfoRow(L.T("Cell volumes"), L.T("Vᵢ ∝ Xᵢ³, Xᵢ ~ N(µ0, σ0) truncated at 0")),
            new InfoRow(L.T("Radii"), L.T("Damped Newton fit to the prescribed volumes")),
            new InfoRow(L.T("Inner cells"), L.T("Cells that don't touch the boundary of the box")),
        ]),
        new(L.T("Command"), [new InfoRow("tessa", CommandLine)]),
    };

    public string CommandLine
    {
        get
        {
            var args = new List<string> { "tessa generate-inputs", $"--out {Quote(OutputFolder)}", $"--seed {Seed}" };
            if (Intensity != "100") args.Add($"--intensity {Intensity}");
            if (Mu != "5.1") args.Add($"--mu {Mu}");
            if (Sigma != "1.3") args.Add($"--sigma {Sigma}");
            if (Tolerance != "0.01") args.Add($"--tolerance {Tolerance}");
            if (Components.Any(c => c.Kappa != "0"))
            {
                args.Add($"--kappa {string.Join(",", Components.Select(c => c.Kappa))}");
                args.Add($"--u \"{string.Join(";", Components.Select(c => c.U))}\"");
                args.Add($"--v \"{string.Join(";", Components.Select(c => c.V))}\"");
            }
            if (MovingAverage) args.Add("--moving-average");
            return string.Join(" ", args);
        }
    }

    // Takes the texture from a config.
    public void UseConfig(AppConfig config)
    {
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
    private Task GenerateAsync() => GenerateAsync(replace: false);

    [RelayCommand]
    private Task ReplaceAsync() => GenerateAsync(replace: true);

    [RelayCommand]
    private void CancelReplace() => ConfirmReplace = false;

    private async Task GenerateAsync(bool replace)
    {
        Error = null;
        ConfirmReplace = false;
        try
        {
            if (OutputFolder.Length == 0) throw new ArgumentException(L.T("Choose a folder for the generated inputs."));
            var parameters = new PglParameters
            {
                Intensity = Number(Intensity, L.T("The intensity λ0")),
                Mu = Number(Mu, "µ0"),
                Sigma = Number(Sigma, "σ0"),
                VolumeTolerance = Number(Tolerance, L.T("The volume tolerance")),
            };
            if (parameters.Validate() is { Count: > 0 } errors)
                throw new ArgumentException(char.ToUpperInvariant(errors[0][0]) + errors[0][1..] + ".");
            if (!int.TryParse(Seed, NumberStyles.Integer, CultureInfo.InvariantCulture, out int seed) || seed < 0)
                throw new ArgumentException(L.T("The seed must be a non-negative integer."));
            var orientations = new OrientationSettings(TextureComponents.Parse(Components), MovingAverage, (uint)seed);
            var paths = InputPaths.In(OutputFolder);
            if (!replace && new[] { paths.Tessellation, paths.InnerCells, paths.NeighborMatrix, paths.Orientations }.Any(File.Exists))
            {
                ConfirmReplace = true;
                return;
            }

            IsBusy = true;
            ProgressText = L.T("Sampling generators");
            var progress = new Progress<PglProgress>(p => ProgressText = double.IsNaN(p.MaxRelativeError)
                ? ProgressMessage(p.Message)
                : L.F("Fitting radii: iteration {0}, volume error {1:0.0e+0}", p.Iteration, p.MaxRelativeError));
            var grains = await Task.Run(() =>
            {
                var g = PglTessellation.Generate(parameters, seed, progress);
                InputFiles.Write(g, parameters, seed, orientations, paths);
                return g;
            });
            Written = paths;
            Result = grains;
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or IOException
                                       or InvalidOperationException or MicrostructureException)
        {
            Error = ex.Message;
        }
        finally
        {
            IsBusy = false;
            ProgressText = null;
        }
    }

    private static double Number(string text, string what) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v
            : throw new FormatException(L.F("{0} must be a number.", what));

    // The generator's progress messages, in the app's language.
    private static string ProgressMessage(string message)
    {
        if (System.Text.RegularExpressions.Regex.Match(message, @"^Sampled (\d+) generators$") is { Success: true } sampled)
        {
            long count = long.Parse(sampled.Groups[1].Value, CultureInfo.InvariantCulture);
            return L.P(count, "Sampled {0} generators");
        }
        if (System.Text.RegularExpressions.Regex.Match(message, @"^Stretching by (.+) along the axis$") is { Success: true } stretch)
            return L.F("Stretching by {0} along the axis", stretch.Groups[1].Value);
        return L.T(message);
    }

    private static string Quote(string path) => path.Length == 0 ? "<folder>" : path.Contains(' ') ? $"\"{path}\"" : path;
}

// Texture rows → components (shared by the Orientations and Grain Structure pages).
internal static class TextureComponents
{
    public static List<TextureComponent> Parse(IEnumerable<TextureComponentRow> rows) =>
        rows.Select((r, i) => new TextureComponent(
            Number(r.Kappa, L.F("κ of component {0}", i + 1)),
            Vector(r.U, L.F("u of component {0}", i + 1)),
            Vector(r.V, L.F("v of component {0}", i + 1)))).ToList();

    private static double Number(string text, string what) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v
            : throw new FormatException(L.F("{0} must be a number.", what));

    private static double[] Vector(string text, string what)
    {
        var parts = text.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries);
        return parts.Length == 3 ? parts.Select(p => Number(p, what)).ToArray()
            : throw new FormatException(L.F("{0} needs three numbers, e.g. “0 0 1”.", what));
    }
}
