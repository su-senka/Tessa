using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Analysis;
using Tessa.Crystallography;
using Tessa.Geometry;

namespace Tessa.Desktop.ViewModels;

public enum SectionAxis { X, Y, Z, Oblique }

public enum SectionColoring { Orientation, Phase, Grain, Propensity, FractionError }

// The sample direction the orientation colours refer to.
public enum IpfReference { SectionNormal, X, Y, Z }

public enum SectionLegend { None, Ipf, Phase, Sequential, Diverging }

// One polygon of the section in plane coordinates (U right, V up).
public sealed record SectionShape(Point[] Points, Color Fill, int Cid, int SubCell, int Layer, bool IsLamella, bool Dimmed);

// A sub-cell of the run's nested geometry (geometry/subcells.csv).
internal sealed record SubCellInfo(int Cid, int Layer, bool IsLamella, double[] Orientation);

// The Section tab: an exact planar section of the run's nested tessellation
// (artifacts/geometry), coloured by orientation, phase, grain, propensity or twin-fraction
// error, with a movable plane and grain selection linked to the Grains table.
public sealed partial class SectionViewModel : ObservableObject
{
    private readonly string _workspace;
    private readonly Dictionary<int, CellRecord> _cells;
    private readonly double _minPropensity, _maxPropensity;
    private Tessellation? _tess;
    private SubCellInfo[] _subCells = [];
    private Dictionary<int, (double Target, double Cube)> _fractions = [];
    private double _maxFractionError = 1;
    private bool _loaded;

    public SectionViewModel(string workspace, RunData run)
    {
        _workspace = workspace;
        _cells = run.Cells.ToDictionary(c => c.Cid);
        _minPropensity = run.Cells.Count == 0 ? 0 : run.Cells.Min(c => c.TwinningPropensity);
        _maxPropensity = run.Cells.Count == 0 ? 1 : run.Cells.Max(c => c.TwinningPropensity);
    }

    private string GeometryDir => Path.Combine(_workspace, "artifacts", "geometry");

    [ObservableProperty] private bool _hasGeometry;
    [ObservableProperty] private bool _isBuilding;
    [ObservableProperty] private string? _message;

    [ObservableProperty] private SectionAxis _axis = SectionAxis.Z;
    [ObservableProperty] private double _position = 0.5;
    [ObservableProperty] private double _azimuth = 30;
    [ObservableProperty] private double _elevation = 35;
    [ObservableProperty] private SectionColoring _coloring = SectionColoring.Orientation;
    [ObservableProperty] private IpfReference _ipfReference = IpfReference.SectionNormal;
    [ObservableProperty] private bool _twinnedOnly;
    [ObservableProperty] private double _propensityThreshold;

    [ObservableProperty] private IReadOnlyList<SectionShape> _shapes = [];
    [ObservableProperty] private Point[] _outline = [];
    [ObservableProperty] private int? _selectedCid;
    [ObservableProperty] private SectionShape? _hovered;

    public bool IsOblique => Axis == SectionAxis.Oblique;
    public double PropensityMinimum => _minPropensity;
    public double PropensityMaximum => _maxPropensity;
    public bool ShowsIpfReference => Coloring == SectionColoring.Orientation;

    public SectionLegend Legend => Coloring switch
    {
        SectionColoring.Orientation => SectionLegend.Ipf,
        SectionColoring.Phase => SectionLegend.Phase,
        SectionColoring.Propensity => SectionLegend.Sequential,
        SectionColoring.FractionError => SectionLegend.Diverging,
        _ => SectionLegend.None,
    };

    public string LegendMinText => Coloring == SectionColoring.FractionError
        ? Invariant($"−{100 * _maxFractionError:0.#}%")
        : Invariant($"{_minPropensity:0.000}");

    public string LegendMaxText => Coloring == SectionColoring.FractionError
        ? Invariant($"+{100 * _maxFractionError:0.#}%")
        : Invariant($"{_maxPropensity:0.000}");

    public string LegendTitle => Coloring switch
    {
        SectionColoring.Propensity => "Twinning propensity",
        SectionColoring.FractionError => "Twin fraction in the cube vs target",
        SectionColoring.Phase => "Phase",
        SectionColoring.Orientation => IpfReference switch
        {
            IpfReference.SectionNormal => "Orientation (IPF, section normal)",
            _ => $"Orientation (IPF {IpfReference})",
        },
        _ => "",
    };

    public string PlaneText
    {
        get
        {
            var plane = Plane();
            var n = plane.Normal;
            return Axis == SectionAxis.Oblique
                ? Invariant($"n = ({n.X:0.000}, {n.Y:0.000}, {n.Z:0.000}), n · p = {plane.Offset:0.000}")
                : Invariant($"{Axis.ToString().ToLowerInvariant()} = {plane.Offset:0.000}");
        }
    }

    public string HoverText => Hovered is { } s
        ? Invariant($"Grain {s.Cid} · layer {s.Layer} · {(s.IsLamella ? "lamella" : "matrix")}") +
          (_cells.TryGetValue(s.Cid, out var c) ? Invariant($" · propensity {c.TwinningPropensity:0.000}") : "")
        : Invariant($"{Shapes.Count} sub-cells in the section");

    // Details of the selected grain.
    public IReadOnlyList<InfoRow> SelectedRows
    {
        get
        {
            if (SelectedCid is not { } cid || !_cells.TryGetValue(cid, out var c)) return [];
            var rows = new List<InfoRow>
            {
                new("Grain", cid.ToString(CultureInfo.InvariantCulture)),
                new("Inner", c.IsInner ? "Yes" : "No"),
                new("Propensity", Invariant($"{c.TwinningPropensity:0.0000}")),
                new("Threshold", Invariant($"{c.TwinningThreshold:0.0000}")),
                new("Lamellae", c.Lamellae.Count.ToString(CultureInfo.InvariantCulture)),
            };
            // Twin fractions only mean something for a twinned grain.
            if (c.Lamellae.Count > 0)
            {
                bool measured = _fractions.TryGetValue(cid, out var f);
                rows.Add(new InfoRow("Target fraction", Invariant($"{(measured ? f.Target : c.VolumeFraction):0.0000}")));
                if (measured) rows.Add(new InfoRow("Fraction in cube", Invariant($"{f.Cube:0.0000}")));
            }
            return rows;
        }
    }

    public bool HasSelection => SelectedRows.Count > 0;

    // Raised when the user selects a grain here (the run page selects it in the table).
    public event Action<int?>? GrainSelected;

    partial void OnAxisChanged(SectionAxis value) { OnPropertyChanged(nameof(IsOblique)); Update(); }
    partial void OnPositionChanged(double value) => Update();
    partial void OnAzimuthChanged(double value) => Update();
    partial void OnElevationChanged(double value) => Update();
    partial void OnColoringChanged(SectionColoring value)
    {
        OnPropertyChanged(nameof(Legend));
        OnPropertyChanged(nameof(LegendTitle));
        OnPropertyChanged(nameof(LegendMinText));
        OnPropertyChanged(nameof(LegendMaxText));
        OnPropertyChanged(nameof(ShowsIpfReference));
        Update();
    }
    partial void OnIpfReferenceChanged(IpfReference value) { OnPropertyChanged(nameof(LegendTitle)); Update(); }
    partial void OnTwinnedOnlyChanged(bool value) => Update();
    partial void OnPropensityThresholdChanged(double value) => Update();
    partial void OnHoveredChanged(SectionShape? value) => OnPropertyChanged(nameof(HoverText));

    partial void OnSelectedCidChanged(int? value)
    {
        OnPropertyChanged(nameof(SelectedRows));
        OnPropertyChanged(nameof(HasSelection));
        GrainSelected?.Invoke(value);
    }

    // Selects a grain without notifying the run page (it is the one asking).
    internal void SelectFromTable(int? cid)
    {
        if (SelectedCid == cid) return;
        var handler = GrainSelected;
        GrainSelected = null;
        SelectedCid = cid;
        GrainSelected = handler;
    }

    // Loads the geometry the first time the tab is shown.
    public void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        Load();
    }

    private void Load()
    {
        var tessPath = Path.Combine(GeometryDir, "nested.tess");
        if (!File.Exists(tessPath))
        {
            HasGeometry = false;
            Message = "This run has no exact geometry (runs made before Tessa computed it). Build it from the run's configuration and results.";
            return;
        }
        try
        {
            _tess = TessReader.Read(tessPath);
            _subCells = ReadSubCells(Path.Combine(GeometryDir, "subcells.csv"), _tess);
            ReadFractions(Path.Combine(_workspace, "artifacts", "fraction_check.csv"));
            HasGeometry = true;
            Message = null;
            Update();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or IndexOutOfRangeException)
        {
            HasGeometry = false;
            Message = $"The geometry can't be read: {ex.Message}";
        }
    }

    [RelayCommand]
    private async Task BuildGeometry()
    {
        IsBuilding = true;
        Message = "Building the exact geometry…";
        try
        {
            await Task.Run(() => Tessa.Runner.Pipeline.RebuildGeometry(_workspace));
            Load();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or Config.ConfigException or System.Text.Json.JsonException)
        {
            Message = $"The geometry can't be built: {ex.Message}";
        }
        finally
        {
            IsBuilding = false;
        }
    }

    private SectionPlane Plane()
    {
        var normal = Axis switch
        {
            SectionAxis.X => new Vec3(1, 0, 0),
            SectionAxis.Y => new Vec3(0, 1, 0),
            SectionAxis.Z => new Vec3(0, 0, 1),
            _ => SectionPlane.FromAngles(Azimuth, Elevation, 0).Normal,
        };
        var (min, max) = PlaneSection.CubeRange(normal);
        return new SectionPlane(normal, min + Math.Clamp(Position, 0, 1) * (max - min));
    }

    private void Update()
    {
        OnPropertyChanged(nameof(PlaneText));
        if (_tess is null) return;
        var plane = Plane();
        var reference = IpfReference switch
        {
            IpfReference.X => new[] { 1.0, 0, 0 },
            IpfReference.Y => [0, 1.0, 0],
            IpfReference.Z => [0, 0, 1.0],
            _ => [plane.Normal.X, plane.Normal.Y, plane.Normal.Z],
        };

        Point ToPoint(Vec3 p)
        {
            var (u, v) = plane.Project(p);
            return new Point(u, v);
        }

        var shapes = new List<SectionShape>();
        foreach (var polygon in PlaneSection.Cut(_tess, plane))
        {
            var info = polygon.Cell < _subCells.Length ? _subCells[polygon.Cell] : new SubCellInfo(polygon.Cell + 1, 1, false, [0, 0, 0]);
            _cells.TryGetValue(info.Cid, out var cell);
            bool dimmed = (TwinnedOnly && (cell is null || cell.Lamellae.Count == 0))
                          || (cell is not null && cell.TwinningPropensity < PropensityThreshold);
            shapes.Add(new SectionShape(polygon.Points.Select(ToPoint).ToArray(), Fill(info, cell, reference),
                info.Cid, polygon.Cell + 1, info.Layer, info.IsLamella, dimmed));
        }
        Shapes = shapes;
        Outline = PlaneSection.Cube(plane).Select(ToPoint).ToArray();
        OnPropertyChanged(nameof(HoverText));
    }

    private Color Fill(SubCellInfo info, CellRecord? cell, double[] reference)
    {
        switch (Coloring)
        {
            case SectionColoring.Orientation:
                var (r, g, b) = IpfColoring.Cubic(info.Orientation, reference);
                return Color.FromRgb((byte)(255 * r), (byte)(255 * g), (byte)(255 * b));
            case SectionColoring.Phase:
                return info.IsLamella ? Color.Parse("#E8833A") : Color.Parse("#C9CDD6");
            case SectionColoring.Grain:
                double hue = (info.Cid * 0.618033988749895) % 1;
                return Hsv(hue, 0.45, info.IsLamella ? 0.62 : 0.92);
            case SectionColoring.Propensity:
                if (cell is null) return Colors.Gray;
                double t = _maxPropensity > _minPropensity ? (cell.TwinningPropensity - _minPropensity) / (_maxPropensity - _minPropensity) : 0;
                return Ramp(Viridis, t);
            default:
                if (!_fractions.TryGetValue(info.Cid, out var f) || f.Target <= 0) return Color.Parse("#B8B8BE");
                double error = (f.Cube - f.Target) / f.Target;
                return Ramp(Diverging, 0.5 + 0.5 * Math.Clamp(error / _maxFractionError, -1, 1));
        }
    }

    internal static readonly Color[] Viridis =
        [Color.Parse("#440154"), Color.Parse("#3B528B"), Color.Parse("#21918C"), Color.Parse("#5EC962"), Color.Parse("#FDE725")];

    internal static readonly Color[] Diverging =
        [Color.Parse("#2166AC"), Color.Parse("#92C5DE"), Color.Parse("#F7F7F7"), Color.Parse("#F4A582"), Color.Parse("#B2182B")];

    private static Color Ramp(Color[] stops, double t)
    {
        t = Math.Clamp(t, 0, 1) * (stops.Length - 1);
        int i = Math.Min((int)t, stops.Length - 2);
        double f = t - i;
        byte Mix(byte a, byte b) => (byte)Math.Round(a + f * (b - a));
        return Color.FromRgb(Mix(stops[i].R, stops[i + 1].R), Mix(stops[i].G, stops[i + 1].G), Mix(stops[i].B, stops[i + 1].B));
    }

    private static Color Hsv(double h, double s, double v)
    {
        double c = v * s, x = c * (1 - Math.Abs(h * 6 % 2 - 1)), m = v - c;
        var (r, g, b) = (int)(h * 6) switch
        {
            0 => (c, x, 0.0), 1 => (x, c, 0.0), 2 => (0.0, c, x), 3 => (0.0, x, c), 4 => (x, 0.0, c), _ => (c, 0.0, x),
        };
        return Color.FromRgb((byte)(255 * (r + m)), (byte)(255 * (g + m)), (byte)(255 * (b + m)));
    }

    // geometry/subcells.csv, or (for other .tess files) one grain per cell with the file's
    // orientations.
    private static SubCellInfo[] ReadSubCells(string path, Tessellation tess)
    {
        if (!File.Exists(path))
            return Enumerable.Range(0, tess.CellCount)
                .Select(c => new SubCellInfo(c + 1, 1, false,
                    tess.Orientations is { } o && tess.OrientationDescriptor?.StartsWith("euler-bunge", StringComparison.Ordinal) == true
                        ? o[c].Select(d => d * Math.PI / 180).ToArray()
                        : [0, 0, 0]))
                .ToArray();
        var lines = File.ReadAllLines(path);
        var header = lines[0].Split(',');
        int Col(string name) => Array.IndexOf(header, name) is var i and >= 0 ? i : throw new InvalidDataException($"{path}: no column {name}.");
        int cid = Col("cid"), layer = Col("layer"), phase = Col("phase"), phi1 = Col("phi1"), phi = Col("Phi"), phi2 = Col("phi2");
        var inv = CultureInfo.InvariantCulture;
        return lines.Skip(1).Where(l => l.Length > 0).Select(l =>
        {
            var t = l.Split(',');
            return new SubCellInfo(int.Parse(t[cid], inv), int.Parse(t[layer], inv), t[phase] == "lamella",
                [double.Parse(t[phi1], inv), double.Parse(t[phi], inv), double.Parse(t[phi2], inv)]);
        }).ToArray();
    }

    private void ReadFractions(string path)
    {
        _fractions = [];
        if (!File.Exists(path)) return;
        var lines = File.ReadAllLines(path);
        var header = lines[0].Split(',');
        int cid = Array.IndexOf(header, "cid"), target = Array.IndexOf(header, "target_fraction"), cube = Array.IndexOf(header, "cube_fraction");
        if (cid < 0 || target < 0 || cube < 0) return;
        var inv = CultureInfo.InvariantCulture;
        foreach (var l in lines.Skip(1).Where(l => l.Length > 0))
        {
            var t = l.Split(',');
            if (double.TryParse(t[target], NumberStyles.Float, inv, out var tf) && double.TryParse(t[cube], NumberStyles.Float, inv, out var cf))
                _fractions[int.Parse(t[cid], inv)] = (tf, cf);
        }
        var errors = _fractions.Values.Where(f => f.Target > 0).Select(f => Math.Abs((f.Cube - f.Target) / f.Target)).ToList();
        _maxFractionError = errors.Count == 0 ? 1 : Math.Max(errors.Max(), 1e-6);
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
