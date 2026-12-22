using Tessa.Design.Rendering;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Analysis;
using Tessa.Crystallography;
using Tessa.Desktop.Rendering;
using Tessa.Geometry;
using Tessa.Meshing;
using Vector3 = System.Numerics.Vector3;
using Tessa.Design.Localization;

namespace Tessa.Desktop.ViewModels;

public enum SectionAxis { X, Y, Z, Oblique }

// ElementQuality colours mesh elements by their smallest dihedral angle (3D with the mesh).
// Parent colours the cells of a multiscale tessellation file by their cell at the first scale.
public enum SectionColoring { Orientation, Phase, Grain, Propensity, FractionError, ElementQuality, Parent }

// The sample direction the orientation colours refer to.
public enum IpfReference { SectionNormal, X, Y, Z }

public enum SectionLegend { None, Ipf, Phase, Sequential, Diverging, Quality }

// Which of the two pictures is large: the 3D block (the default) or the planar section; the
// other is a thumbnail in the corner (a 2D tessellation has only the section).
public enum SectionMode { Section, ThreeD }

// A tick under a legend's colour bar: its position along the bar (0–1) and its label.
public sealed record LegendTick(double Offset, string Label);

// A colour with its label in a legend (phases, "not twinned").
public sealed record LegendSwatch(Color Color, string Label)
{
    public IBrush Brush { get; } = new SolidColorBrush(Color);
}

// One polygon of the section in plane coordinates (U right, V up).
public sealed record SectionShape(Point[] Points, Color Fill, int Cid, int SubCell, int Layer, bool IsLamella, bool Dimmed);

// A sub-cell of the run's nested geometry (geometry/subcells.csv); for a tessellation file,
// a cell (Cid its id, Parent its cell at the first scale of a multiscale tessellation).
internal sealed record SubCellInfo(int Cid, int Layer, bool IsLamella, double[] Orientation, int Parent = 0);

// The Section tab: an exact planar section of the run's nested tessellation
// (artifacts/geometry), coloured by orientation, phase, grain, propensity or twin-fraction
// error, with a movable plane and grain selection linked to the Grains table.
//
// In 3D the same plane cuts the block (the part with n · p ≤ offset stays, capped by the
// section), the highlight filters hide the other grains instead of fading them, grains and
// their layers can be exploded apart (grains away from the cube's centre, layers along the
// grain's twin normal), and the run's mesh (artifacts/mesh/2scale.inp, from tessa mesh: the
// elements Marc gets) can be shown instead of the geometry: every tetrahedron whose centroid
// is on the near side, with its edges, optionally coloured by its smallest dihedral angle, or
// only the elements below an angle (anywhere in the cube, each marked with a ring when there
// are at most MaxMarkers).
//
// The same view shows any Neper .tess file on its own (the file constructor): 2D or 3D, any
// domain (the plane moves through the domain's extent, the outline is the domain's section),
// coloured by orientation (any Neper descriptor; the IPF colours are the cubic ones), cell or,
// for a multiscale tessellation, the cell at the first scale.
public sealed partial class SectionViewModel : ObservableObject
{
    private readonly string _workspace;
    private readonly string? _tessFile;
    private Vec3 _domainMin = Vec3.Zero, _domainMax = new(1, 1, 1);
    private Dictionary<int, int> _cellIndex = [];
    private double[]? _cellSizes;
    private readonly Dictionary<int, CellRecord> _cells;
    private readonly double _minPropensity, _maxPropensity;
    private Tessellation? _tess;
    private SubCellInfo[] _subCells = [];
    private Dictionary<int, (double Target, double Cube)> _fractions = [];
    private double _maxFractionError = 1;
    private bool _loaded;

    // 3D: per sub-cell, its grain's offset from the cube's centre and its own offset from the
    // grain's centre along the twin normal (the explode directions).
    private Vec3[] _grainOffsets = [];
    private Vec3[] _layerOffsets = [];
    private MeshFaces? _mesh;

    public SectionViewModel(string workspace, RunData run)
    {
        _workspace = workspace;
        _cells = run.Cells.ToDictionary(c => c.Cid);
        _minPropensity = run.Cells.Count == 0 ? 0 : run.Cells.Min(c => c.TwinningPropensity);
        _maxPropensity = run.Cells.Count == 0 ? 1 : run.Cells.Max(c => c.TwinningPropensity);
    }

    // A Neper .tess file on its own: no run, so no phases, propensities or mesh.
    public SectionViewModel(string tessFile)
    {
        _tessFile = Path.GetFullPath(tessFile);
        _workspace = Path.GetDirectoryName(_tessFile)!;
        _cells = [];
        _minPropensity = 0;
        _maxPropensity = 1;
    }

    public bool IsRun => _tessFile is null;
    public string? TessFile => _tessFile;

    // A name for a saved image: the run (or file), the view and the plane.
    public string ImageName => string.Join('-',
        Path.GetFileNameWithoutExtension(_tessFile ?? _workspace.TrimEnd(Path.DirectorySeparatorChar)),
        Is3D ? "3d" : "section",
        Axis == SectionAxis.Oblique ? "oblique" : Axis.ToString().ToLowerInvariant(),
        Position.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
    public Tessellation? Tessellation => _tess;
    public bool Is2D => _tess?.Dimension == 2;
    public bool Is3DGeometry => !Is2D;
    public bool IsMultiscale => !IsRun && _tess?.ScaleIds is not null;
    public string GrainLabel => IsRun ? L.T("Grain") : L.T("Cell");
    public string SelectedTitle => IsRun ? L.T("Selected grain") : L.T("Selected cell");
    public string SelectedOnlyLabel => IsRun ? L.T("Only the selected grain") : L.T("Only the selected cell");
    public string ExplodeLabel => IsRun ? L.T("Explode grains and lamellae") : L.T("Explode cells");
    public string PositionLabel => IsRun ? L.T("Position through the cube") : L.T("Position through the domain");

    // Orientation colours need orientations (runs always have them).
    [ObservableProperty] private bool _hasOrientations = true;

    // The IPF colours use cubic symmetry; a file of another symmetry says so.
    public string? SymmetryNote => !IsRun && HasOrientations && _tess?.CrystalSymmetry is { } sym && sym != "cubic"
        ? L.F("The colours use cubic symmetry; the file's crystal symmetry is {0}.", sym)
        : null;
    public bool HasSymmetryNote => SymmetryNote is not null && ShowsIpfReference;

    // Raised by the "Show in Grains" link (the run page shows the grain in its table).
    public event Action? ShowInGrainsRequested;

    [RelayCommand]
    private void ShowInGrains() => ShowInGrainsRequested?.Invoke();

    private string GeometryDir => Path.Combine(_workspace, "artifacts", "geometry");

    [ObservableProperty] private bool _hasGeometry;
    [ObservableProperty] private bool _isBuilding;

    // False for a view driven by another one's controls (Compare Runs).
    [ObservableProperty] private bool _showsControls = true;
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

    [ObservableProperty] private SectionMode _mode = SectionMode.ThreeD;
    [ObservableProperty] private bool _cutAtPlane = true;
    [ObservableProperty] private double _explode;
    [ObservableProperty] private bool _showMesh;
    [ObservableProperty] private bool _selectedOnly;
    [ObservableProperty] private bool _hasMesh;
    [ObservableProperty] private bool _isLoadingMesh;
    [ObservableProperty] private IReadOnlyList<SceneTriangle> _sceneTriangles = [];
    [ObservableProperty] private bool[]? _sceneHighlight;
    [ObservableProperty] private Vector3 _fitMin = Vector3.Zero;
    [ObservableProperty] private Vector3 _fitMax = Vector3.One;
    [ObservableProperty] private bool _sceneShowsCube = true;
    [ObservableProperty] private Vector3 _sceneBoxMin = Vector3.Zero;
    [ObservableProperty] private Vector3 _sceneBoxMax = Vector3.One;
    [ObservableProperty] private int _hoveredItem = -1;
    [ObservableProperty] private int _hoveredTag = -1;
    [ObservableProperty] private bool _worstOnly;
    [ObservableProperty] private double _worstThreshold = 10;
    [ObservableProperty] private IReadOnlyList<SceneMarker> _sceneMarkers = [];
    [ObservableProperty] private string _meshStats = "";

    // Mesh options (quality colouring, worst elements) apply to the mesh in the 3D view.
    public bool ShowsMeshOptions => Is3DGeometry && ShowMesh && _mesh is not null;
    public string WorstText => L.F("Only elements below {0:0}° (whole cube)", WorstThreshold);

    // The 3D block is the large picture (Mode), when there is one.
    public bool Is3D => Mode == SectionMode.ThreeD && Is3DGeometry;
    public bool ShowsSection => HasGeometry && !Is3D;
    public bool Shows3D => HasGeometry && Is3D;

    // The 3D view is there (large or as the thumbnail) for 3D geometry.
    public bool HasBlock => HasGeometry && Is3DGeometry;

    // The thumbnail in the corner: the section under the block, or the block (with the plane
    // in it, a locator) under the section.
    public bool ShowsInset => HasBlock;

    public string SwapText => Is3D ? L.T("Show the section large") : L.T("Show the 3D block large");

    // Clicking the thumbnail swaps the two pictures.
    [RelayCommand]
    private void SwapViews() => Mode = Mode == SectionMode.ThreeD ? SectionMode.Section : SectionMode.ThreeD;

    // The plane for the 3D view to draw: its normal, offset and range.
    [ObservableProperty] private ScenePlane? _viewPlane;

    // The 3D view moved the plane (dragged, nudged with the keys or set by a screen reader):
    // one update for the whole change. A tilt makes the plane oblique.
    [RelayCommand]
    private void MovePlane(PlaneEdit edit)
    {
        _batching = true;
        try
        {
            if (edit.Azimuth is { } azimuth && edit.Elevation is { } elevation)
            {
                Axis = SectionAxis.Oblique;
                Azimuth = Math.Clamp(azimuth, 0, 360);
                Elevation = Math.Clamp(elevation, -90, 90);
            }
            double position = edit.Position;
            if (edit.Through is { } through)
            {
                var (normal, min, max) = PlaneRange();
                if (max > min) position = (Vec3.Dot(normal, new Vec3(through.X, through.Y, through.Z)) - min) / (max - min);
            }
            Position = Math.Clamp(position, 0, 1);
        }
        finally
        {
            _batching = false;
        }
        Update();
    }

    private bool _batching;
    public string MeshCaption => IsLoadingMesh ? L.T("Loading the mesh…")
        : HasMesh ? L.T("The elements of 2scale.inp with a centroid on the near side, with their edges.")
        : L.T("No mesh yet: run tessa mesh on this run.");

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
        SectionColoring.ElementQuality => SectionLegend.Quality,
        _ => SectionLegend.None,
    };

    // The legend, generated from the colour maps the picture is coloured with: the bar's
    // stops, the ticks under it and the swatches beside it.
    public IReadOnlyList<ColorStop> LegendStops => Legend switch
    {
        SectionLegend.Sequential => Colormaps.ScalarStops,
        SectionLegend.Diverging => Colormaps.Diverging,
        SectionLegend.Quality => Colormaps.Quality,
        _ => [],
    };

    public bool ShowsLegendBar => LegendStops.Count > 0;

    public bool ShowsLegend => HasGeometry && Legend != SectionLegend.None;

    public IReadOnlyList<LegendTick> LegendTicks => Legend switch
    {
        SectionLegend.Sequential =>
        [
            new(0, Invariant($"{_minPropensity:0.000}")),
            new(0.5, Invariant($"{(_minPropensity + _maxPropensity) / 2:0.000}")),
            new(1, Invariant($"{_maxPropensity:0.000}")),
        ],
        SectionLegend.Diverging =>
            [new(0, Invariant($"−{100 * _maxFractionError:0.#}%")), new(0.5, "0"), new(1, Invariant($"+{100 * _maxFractionError:0.#}%"))],
        SectionLegend.Quality => Colormaps.QualityStops
            .Select(s => new LegendTick(s.Degrees / Colormaps.QualityMaxDegrees,
                s.Degrees >= Colormaps.QualityMaxDegrees ? Invariant($"≥ {s.Degrees:0}°") : Invariant($"{s.Degrees:0}°")))
            .ToArray(),
        _ => [],
    };

    public IReadOnlyList<LegendSwatch> LegendSwatches => Legend switch
    {
        SectionLegend.Phase => [new(Colormaps.Matrix, L.T("Matrix")), new(Colormaps.Lamella, L.T("Lamella"))],
        SectionLegend.Diverging => [new(Colormaps.NoValue, L.T("Not twinned"))],
        _ => [],
    };

    // The colour map's name beside the title, for the scalar map (a setting).
    public string LegendScaleName => Legend switch
    {
        SectionLegend.Sequential => Colormaps.Name(Colormaps.Scalar),
        SectionLegend.Diverging => "RdBu",
        _ => "",
    };

    public bool ShowsScalarChoice => Legend == SectionLegend.Sequential;

    public ScalarColormap ScalarColormap => Colormaps.Scalar;

    // The scalar colour map changed (the setting): recolour.
    public void RefreshColormap()
    {
        foreach (var name in new[] { nameof(LegendStops), nameof(LegendScaleName), nameof(ScalarColormap) })
            OnPropertyChanged(name);
        if (Coloring == SectionColoring.Propensity) Update();
    }

    public string LegendTitle => Coloring switch
    {
        SectionColoring.Propensity => L.T("Twinning propensity"),
        SectionColoring.FractionError => L.T("Twin fraction in the cube vs target"),
        SectionColoring.ElementQuality => L.T("Smallest dihedral angle of the element"),
        SectionColoring.Phase => L.T("Phase"),
        SectionColoring.Orientation => IpfReference switch
        {
            IpfReference.SectionNormal => L.T("Orientation (IPF, section normal)"),
            _ => L.F("Orientation (IPF {0})", IpfReference),
        },
        _ => "",
    };

    // A few numbers for the corner of the view: the grains (cells) and, for a run, the share
    // twinned; how many are in the section and, for a run, the lamellae's share of its area.
    public IReadOnlyList<InfoRow> Stats
    {
        get
        {
            if (_tess is null) return [];
            var rows = new List<InfoRow>();
            if (IsRun)
            {
                rows.Add(new InfoRow(L.T("Grains"), _cells.Count.ToString(CultureInfo.InvariantCulture)));
                if (_cells.Count > 0)
                    rows.Add(new InfoRow(L.T("Twinned"), Invariant($"{100.0 * _cells.Values.Count(c => c.Lamellae.Count > 0) / _cells.Count:0.0} %")));
            }
            else
                rows.Add(new InfoRow(L.T("Cells"), _tess.CellCount.ToString(CultureInfo.InvariantCulture)));
            if (Is2D) return rows;
            rows.Add(new InfoRow(L.T("In the section"), Shapes.Select(sh => sh.Cid).Distinct().Count().ToString(CultureInfo.InvariantCulture)));
            if (IsRun)
            {
                double total = Shapes.Sum(sh => Area(sh.Points)), lamellae = Shapes.Where(sh => sh.IsLamella).Sum(sh => Area(sh.Points));
                if (total > 0) rows.Add(new InfoRow(L.T("Lamella area"), Invariant($"{100 * lamellae / total:0.0} %")));
            }
            return rows;
        }
    }

    private static double Area(Point[] polygon)
    {
        double sum = 0;
        for (int i = 0; i < polygon.Length; i++)
        {
            var (a, b) = (polygon[i], polygon[(i + 1) % polygon.Length]);
            sum += a.X * b.Y - b.X * a.Y;
        }
        return Math.Abs(sum) / 2;
    }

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

    public string HoverText
    {
        get
        {
            if (HasBlock && HoveredTag >= 0 && _mesh is { } mesh && HoveredTag < mesh.ElementIds.Length)
            {
                int cell = mesh.SubCells[HoveredTag];
                string element = L.F("Element {0} · smallest dihedral {1:0.0}°", mesh.ElementIds[HoveredTag], mesh.MinDihedralDegrees[HoveredTag]);
                return cell >= 0 && cell < _subCells.Length
                    ? element + " · " + Describe(_subCells[cell].Cid, _subCells[cell].Layer, _subCells[cell].IsLamella)
                    : element;
            }
            if (HasBlock && HoveredItem >= 0 && HoveredItem < _subCells.Length)
                return Describe(_subCells[HoveredItem].Cid, _subCells[HoveredItem].Layer, _subCells[HoveredItem].IsLamella);
            if (Hovered is { } s)
                return Describe(s.Cid, s.Layer, s.IsLamella);
            if (Is3D)
                return L.T("Drag to rotate, Shift-drag to pan, scroll to zoom, double-click to reset; drag the plane’s handle to move it, its edge to tilt it");
            return IsRun ? L.P(Shapes.Count, "{0} sub-cell in the section|{0} sub-cells in the section")
                : Is2D ? L.P(Shapes.Count, "{0} cell in the tessellation|{0} cells in the tessellation")
                : L.P(Shapes.Count, "{0} cell in the section|{0} cells in the section");
        }
    }

    private string Describe(int cid, int layer, bool lamella) => !IsRun
        ? L.F("Cell {0}", cid) + (_cellIndex.TryGetValue(cid, out int i) && _subCells[i].Parent > 0 ? L.F(" · in cell {0} of the first scale", _subCells[i].Parent) : "")
        : (lamella ? L.F("Grain {0} · layer {1} · lamella", cid, layer) : L.F("Grain {0} · layer {1} · matrix", cid, layer)) +
        (_cells.TryGetValue(cid, out var c) ? L.F(" · propensity {0:0.000}", c.TwinningPropensity) : "");

    // Details of the selected grain.
    public IReadOnlyList<InfoRow> SelectedRows
    {
        get
        {
            if (!IsRun) return SelectedCellRows();
            if (SelectedCid is not { } cid || !_cells.TryGetValue(cid, out var c)) return [];
            var rows = new List<InfoRow>
            {
                new(L.T("Grain"), cid.ToString(CultureInfo.InvariantCulture)),
                new(L.T("Inner"), c.IsInner ? L.T("Yes") : L.T("No")),
                new(L.T("Propensity"), Invariant($"{c.TwinningPropensity:0.0000}")),
                new(L.T("Threshold"), Invariant($"{c.TwinningThreshold:0.0000}")),
                new(L.T("Lamellae"), c.Lamellae.Count.ToString(CultureInfo.InvariantCulture)),
            };
            // Twin fractions only mean something for a twinned grain.
            if (c.Lamellae.Count > 0)
            {
                bool measured = _fractions.TryGetValue(cid, out var f);
                rows.Add(new InfoRow(L.T("Target fraction"), Invariant($"{(measured ? f.Target : c.VolumeFraction):0.0000}")));
                if (measured) rows.Add(new InfoRow(L.T("Fraction in cube"), Invariant($"{f.Cube:0.0000}")));
            }
            return rows;
        }
    }

    public bool HasSelection => SelectedRows.Count > 0;

    // A tessellation file's cell: id, size, seed, orientation and multiscale ids.
    private List<InfoRow> SelectedCellRows()
    {
        if (SelectedCid is not { } cid || _tess is not { } t || !_cellIndex.TryGetValue(cid, out int c)) return [];
        _cellSizes ??= Enumerable.Range(0, t.CellCount).Select(CellSize).ToArray();
        var rows = new List<InfoRow>
        {
            new(L.T("Cell"), cid.ToString(CultureInfo.InvariantCulture)),
            new(Is2D ? L.T("Area") : L.T("Volume"), Invariant($"{_cellSizes[c]:0.######}")),
        };
        if (t.Seeds is { } seeds)
        {
            var (p, w) = seeds[c];
            rows.Add(new InfoRow(L.T("Seed"), Is2D ? Invariant($"({p.X:0.####}, {p.Y:0.####})") : Invariant($"({p.X:0.####}, {p.Y:0.####}, {p.Z:0.####})")));
            // The Laguerre weight w whatever the file's format stores (TessSeed), with the
            // radius √w that files before Neper 7 hold.
            if (w != 0)
                rows.Add(new InfoRow(L.T("Laguerre weight"), Invariant($"{w:0.######}"),
                    w > 0 ? L.F("radius √w = {0}", Invariant($"{seeds[c].Radius:0.######}")) : null));
        }
        if (HasOrientations)
        {
            var e = _subCells[c].Orientation.Select(a => a * 180 / Math.PI).ToArray();
            rows.Add(new InfoRow(L.T("Euler (Bunge)"), Invariant($"{e[0]:0.0}°, {e[1]:0.0}°, {e[2]:0.0}°")));
        }
        if (t.ScaleIds is { } scale)
            rows.Add(new InfoRow(L.T("Scale ids"), string.Join(" · ", scale[c].Select(i => i.ToString(CultureInfo.InvariantCulture)))));
        return rows;
    }

    private double CellSize(int c)
    {
        var t = _tess!;
        return t.Dimension == 2
            ? Math.Abs(PlaneSection.Area(t.Faces[c].Select(v => t.Vertices[v]).ToList()))
            : PlaneSection.Volume(PlaneSection.ClipCell(t, c, null).Select(p => p.Polygon));
    }

    // Raised when the user selects a grain here (the run page selects it in the table).
    public event Action<int?>? GrainSelected;

    partial void OnAxisChanged(SectionAxis value) { OnPropertyChanged(nameof(IsOblique)); Update(); }
    partial void OnPositionChanged(double value) => Update();
    partial void OnAzimuthChanged(double value) => Update();
    partial void OnElevationChanged(double value) => Update();
    partial void OnColoringChanged(SectionColoring value)
    {
        foreach (var name in new[] { nameof(Legend), nameof(LegendTitle), nameof(LegendStops), nameof(ShowsLegendBar), nameof(LegendTicks),
                     nameof(LegendSwatches), nameof(LegendScaleName), nameof(ShowsScalarChoice), nameof(ShowsLegend) })
            OnPropertyChanged(name);
        OnPropertyChanged(nameof(ShowsIpfReference));
        OnPropertyChanged(nameof(HasSymmetryNote));
        Update();
    }
    partial void OnIpfReferenceChanged(IpfReference value) { OnPropertyChanged(nameof(LegendTitle)); Update(); }
    partial void OnTwinnedOnlyChanged(bool value) => Update();
    partial void OnPropensityThresholdChanged(double value) => Update();
    partial void OnHoveredChanged(SectionShape? value) => OnPropertyChanged(nameof(HoverText));
    partial void OnHoveredItemChanged(int value) => OnPropertyChanged(nameof(HoverText));
    partial void OnHoveredTagChanged(int value) => OnPropertyChanged(nameof(HoverText));
    partial void OnWorstOnlyChanged(bool value) => Update();
    partial void OnWorstThresholdChanged(double value)
    {
        OnPropertyChanged(nameof(WorstText));
        if (WorstOnly) Update();
    }

    // Leaving the mesh ends its options.
    private void MeshOptionsChanged()
    {
        OnPropertyChanged(nameof(ShowsMeshOptions));
        if (ShowsMeshOptions) return;
        if (Coloring == SectionColoring.ElementQuality) Coloring = SectionColoring.Orientation;
        WorstOnly = false;
    }

    // Swapping the pictures changes only their sizes (both are kept up to date).
    partial void OnModeChanged(SectionMode value) => ViewsChanged();

    partial void OnHasGeometryChanged(bool value) => ViewsChanged();

    private void ViewsChanged()
    {
        foreach (var name in new[] { nameof(Is3D), nameof(ShowsSection), nameof(Shows3D), nameof(HasBlock), nameof(ShowsInset), nameof(SwapText), nameof(HoverText), nameof(ShowsLegend) })
            OnPropertyChanged(name);
    }

    partial void OnCutAtPlaneChanged(bool value) => Update();
    partial void OnExplodeChanged(double value) => Update();
    partial void OnSelectedOnlyChanged(bool value) => Update();
    partial void OnHasMeshChanged(bool value) => OnPropertyChanged(nameof(MeshCaption));
    partial void OnIsLoadingMeshChanged(bool value) => OnPropertyChanged(nameof(MeshCaption));

    partial void OnShowMeshChanged(bool value)
    {
        MeshOptionsChanged();
        if (value && _mesh is null && HasMesh) _ = LoadMeshAsync();
        else Update();
    }

    // Clicking in 3D: select the grain of the sub-cell under the pointer (none: clear).
    [RelayCommand]
    private void Pick(int item) => SelectedCid = item >= 0 && item < _subCells.Length ? _subCells[item].Cid : null;

    partial void OnSelectedCidChanged(int? value)
    {
        if (HasBlock)
        {
            if (SelectedOnly) Update();
            else SceneHighlight = Highlight();
        }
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
        if (_tessFile is { } file)
        {
            LoadFile(file);
            return;
        }
        var tessPath = Path.Combine(GeometryDir, "nested.tess");
        if (!File.Exists(tessPath))
        {
            HasGeometry = false;
            Message = L.T("This run has no exact geometry (runs made before Tessa computed it). Build it from the run's configuration and results.");
            return;
        }
        try
        {
            _tess = TessReader.Read(tessPath);
            _subCells = ReadSubCells(Path.Combine(GeometryDir, "subcells.csv"), _tess);
            ReadFractions(Path.Combine(_workspace, "artifacts", "fraction_check.csv"));
            ComputeExplodeOffsets();
            HasMesh = File.Exists(MeshPath);
            HasGeometry = true;
            Message = null;
            Update();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or IndexOutOfRangeException)
        {
            HasGeometry = false;
            Message = L.F("The geometry can't be read: {0}", ex.Message);
        }
    }

    private void LoadFile(string file)
    {
        try
        {
            var t = TessReader.Read(file);
            bool oriented = t.Orientations is not null && NeperOrientation.IsSupported(t.OrientationDescriptor);
            _subCells = Enumerable.Range(0, t.CellCount).Select(c => new SubCellInfo(t.CellId(c), 1, false,
                oriented ? NeperOrientation.EulerBunge(NeperOrientation.Matrix(t.OrientationDescriptor!, t.Orientations![c])) : [0, 0, 0],
                t.ScaleIds is { } s ? s[c][0] : 0)).ToArray();
            _cellIndex = Enumerable.Range(0, t.CellCount).ToDictionary(c => _subCells[c].Cid);
            (_domainMin, _domainMax) = t.Bounds;
            SceneBoxMin = ToVector(_domainMin);
            SceneBoxMax = ToVector(_domainMax);
            HasOrientations = oriented;
            if (!oriented && Coloring == SectionColoring.Orientation) Coloring = SectionColoring.Grain;
            _tess = t;
            if (t.Dimension == 3) ComputeExplodeOffsets();
            HasMesh = false;
            HasGeometry = true;
            Message = null;
            foreach (var name in new[] { nameof(Is2D), nameof(Is3DGeometry), nameof(IsMultiscale), nameof(SymmetryNote), nameof(HasSymmetryNote), nameof(Tessellation) })
                OnPropertyChanged(name);
            ViewsChanged();
            Update();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or IndexOutOfRangeException or ArgumentException)
        {
            _tess = null;
            HasGeometry = false;
            Message = L.F("{0} can't be read: {1}", Path.GetFileName(file), ex.Message);
        }
    }

    [RelayCommand]
    private async Task BuildGeometry()
    {
        IsBuilding = true;
        Message = L.T("Building the exact geometry…");
        try
        {
            await Task.Run(() => Tessa.Runner.Pipeline.RebuildGeometry(_workspace));
            Load();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or Config.ConfigException or System.Text.Json.JsonException)
        {
            Message = L.F("The geometry can't be built: {0}", ex.Message);
        }
        finally
        {
            IsBuilding = false;
        }
    }

    // Export EBSD Map…: the section on screen as a virtual EBSD map (Tessa.Runner.VirtualEbsd),
    // square grid, this step (in units of the cube's edge), no noise; the format from the file's
    // extension (.ctf, else .ang), the ground truth next to it (<name>-truth.csv).
    public const double EbsdStep = 0.0025;

    public string EbsdName => string.Join('-',
        Path.GetFileName(_workspace.TrimEnd(Path.DirectorySeparatorChar)), "ebsd",
        Axis == SectionAxis.Oblique ? "oblique" : Axis.ToString().ToLowerInvariant(),
        Position.ToString("0.00", CultureInfo.InvariantCulture)) + ".ang";

    // Writes the map and returns the files written.
    public async Task<IReadOnlyList<string>> ExportEbsdAsync(string path)
    {
        var format = path.EndsWith(".ctf", StringComparison.OrdinalIgnoreCase) ? Tessa.Runner.VirtualEbsd.FileFormat.Ctf : Tessa.Runner.VirtualEbsd.FileFormat.Ang;
        var prefix = path.EndsWith(".ang", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".ctf", StringComparison.OrdinalIgnoreCase)
            ? path[..^4] : path;
        var plane = Plane();
        var workspace = _workspace;
        return await Task.Run(() => Tessa.Runner.VirtualEbsd.Write(
            Tessa.Runner.VirtualEbsd.FromRun(workspace, plane, new Tessa.Runner.VirtualEbsd.Options { Step = EbsdStep }),
            prefix, [format]));
    }

    private SectionPlane Plane()
    {
        var (normal, min, max) = PlaneRange();
        return new SectionPlane(normal, min + Math.Clamp(Position, 0, 1) * (max - min));
    }

    // The plane's normal and the offsets over which it meets the cube (the domain).
    private (Vec3 Normal, double Min, double Max) PlaneRange()
    {
        var normal = Axis switch
        {
            SectionAxis.X => new Vec3(1, 0, 0),
            SectionAxis.Y => new Vec3(0, 1, 0),
            SectionAxis.Z => new Vec3(0, 0, 1),
            _ => SectionPlane.FromAngles(Azimuth, Elevation, 0).Normal,
        };
        var (min, max) = IsRun || _tess is not { } t
            ? PlaneSection.CubeRange(normal)
            : (t.Vertices.Min(v => Vec3.Dot(normal, v)), t.Vertices.Max(v => Vec3.Dot(normal, v)));
        return (normal, min, max);
    }

    private void Update()
    {
        if (_batching) return;
        OnPropertyChanged(nameof(PlaneText));
        if (_tess is null) return;
        var plane = Plane();
        var (_, planeMin, planeMax) = PlaneRange();
        ViewPlane = _tess.Dimension == 3
            ? new ScenePlane(ToVector(plane.Normal), (float)plane.Offset, (float)planeMin, (float)planeMax)
            : null;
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
        if (_tess.Dimension == 2)
        {
            // The cells themselves, seen along z.
            for (int c = 0; c < _tess.CellCount; c++)
                shapes.Add(new SectionShape(_tess.Faces[c].Select(v => ToPoint(_tess.Vertices[v])).ToArray(),
                    Fill(_subCells[c], null, [0, 0, 1.0]), _subCells[c].Cid, c + 1, 1, false, false));
            Shapes = shapes;
            Outline = ConvexHull(shapes.SelectMany(sh => sh.Points));
            OnPropertyChanged(nameof(HoverText));
            OnPropertyChanged(nameof(Stats));
            return;
        }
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
        // A tessellation file's domain need not be a cube (but is convex).
        Outline = IsRun ? PlaneSection.Cube(plane).Select(ToPoint).ToArray() : ConvexHull(shapes.SelectMany(sh => sh.Points));
        // The block is drawn large or as the thumbnail: always kept up to date.
        BuildScene(plane, reference);
        OnPropertyChanged(nameof(HoverText));
        OnPropertyChanged(nameof(Stats));
    }

    private bool IsFaded(CellRecord? cell) =>
        (TwinnedOnly && (cell is null || cell.Lamellae.Count == 0))
        || (cell is not null && cell.TwinningPropensity < PropensityThreshold);

    private string MeshPath => Path.Combine(_workspace, "artifacts", "mesh", "2scale.inp");

    // Smallest dihedral angle → colour (Colormaps.Quality).
    public static IReadOnlyList<(double Degrees, Color Color)> QualityStops => Colormaps.QualityStops;

    public static Color QualityColor(double degrees) =>
        Colormaps.Sample(Colormaps.Quality, degrees / Colormaps.QualityMaxDegrees);

    private bool[] Highlight() => _subCells.Select(s => s.Cid == SelectedCid).ToArray();

    // The 3D scene: visible sub-cells (or their tetrahedra), cut at the plane, exploded.
    private void BuildScene(SectionPlane plane, double[] reference)
    {
        var tess = _tess!;
        int count = tess.CellCount;
        var visible = new bool[count];
        var colors = new uint[count];
        var displacement = new Vector3[count];
        bool isolate = SelectedOnly && SelectedCid is not null;
        for (int c = 0; c < count; c++)
        {
            var info = c < _subCells.Length ? _subCells[c] : new SubCellInfo(c + 1, 1, false, [0, 0, 0]);
            _cells.TryGetValue(info.Cid, out var cell);
            visible[c] = isolate ? info.Cid == SelectedCid : !IsFaded(cell);
            colors[c] = Fill(info, cell, reference).ToUInt32();
            var d = Explode * (_grainOffsets[c] + _layerOffsets[c]);
            displacement[c] = new Vector3((float)d.X, (float)d.Y, (float)d.Z);
        }
        SectionPlane? cut = CutAtPlane ? plane : null;

        // Fit the view to the visible cells, uncut (moving the plane does not move the view).
        var min = new Vector3(float.MaxValue);
        var max = new Vector3(float.MinValue);
        for (int c = 0; c < count; c++)
        {
            if (!visible[c]) continue;
            foreach (int v in tess.CellVertices(c))
            {
                var p = ToVector(tess.Vertices[v]) + displacement[c];
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
        }
        if (min.X > max.X) (min, max) = (SceneBoxMin, SceneBoxMax);

        var markers = new List<SceneMarker>();
        var triangles = ShowMesh && _mesh is { } mesh
            ? MeshTriangles(mesh, visible, colors, displacement, WorstOnly ? null : cut, markers)
            : GeometryTriangles(tess, visible, colors, displacement, cut);

        SceneTriangles = triangles;
        SceneHighlight = Highlight();
        FitMin = min;
        FitMax = max;
        SceneShowsCube = !isolate;
        SceneMarkers = markers;
    }

    private List<SceneTriangle> GeometryTriangles(Tessellation tess, bool[] visible, uint[] colors, Vector3[] displacement, SectionPlane? cut)
    {
        int count = tess.CellCount;
        // A cell is there when visible and not entirely beyond the plane.
        var present = new bool[count];
        for (int c = 0; c < count; c++)
            present[c] = visible[c] && (cut is not { } q ||
                tess.CellVertices(c).Any(v => Vec3.Dot(q.Normal, tess.Vertices[v]) - q.Offset < -1e-12));

        var triangles = new List<SceneTriangle>();
        for (int c = 0; c < count; c++)
        {
            if (!present[c]) continue;
            foreach (var (face, polygon) in PlaneSection.ClipCell(tess, c, cut))
            {
                // A face between two cells that are both there is hidden (unless exploded).
                if (face >= 0 && Explode == 0 && tess.Neighbour(face, c) is var other && other >= 0 && present[other]) continue;
                var points = polygon.Select(p => ToVector(p) + displacement[c]).ToArray();
                for (int k = 1; k + 1 < points.Length; k++)
                {
                    byte edges = (byte)(2 | (k == 1 ? 1 : 0) | (k + 2 == points.Length ? 4 : 0));
                    triangles.Add(new SceneTriangle(points[0], points[k], points[k + 1], colors[c], c, edges));
                }
            }
        }
        return triangles;
    }

    // Above this many worst elements they are easy to see without markers (and markers merge).
    private const int MaxMarkers = 300;

    // The surface of the kept tetrahedra; with WorstOnly, only those below the threshold, each
    // also given a marker at its (displaced) centroid when there are few of them.
    private List<SceneTriangle> MeshTriangles(MeshFaces mesh, bool[] visible, uint[] colors, Vector3[] displacement,
        SectionPlane? cut, List<SceneMarker> markers)
    {
        int tets = mesh.SubCells.Length;
        var keep = new bool[tets];
        bool quality = Coloring == SectionColoring.ElementQuality;
        for (int e = 0; e < tets; e++)
        {
            int cell = mesh.SubCells[e];
            keep[e] = cell >= 0 && cell < visible.Length && visible[cell] &&
                      (cut is not { } q || Vec3.Dot(q.Normal, mesh.Centroids[e]) <= q.Offset) &&
                      (!WorstOnly || mesh.MinDihedralDegrees[e] < WorstThreshold);
            if (keep[e] && WorstOnly)
                markers.Add(new SceneMarker(ToVector(mesh.Centroids[e]) + displacement[cell],
                    QualityColor(mesh.MinDihedralDegrees[e]).ToUInt32()));
        }
        if (markers.Count > MaxMarkers) markers.Clear();
        bool exploded = displacement.Any(d => d != Vector3.Zero);

        var triangles = new List<SceneTriangle>();
        void Add(int a, int b, int c, int tet)
        {
            int cell = mesh.SubCells[tet];
            var d = displacement[cell];
            uint color = quality ? QualityColor(mesh.MinDihedralDegrees[tet]).ToUInt32() : colors[cell];
            triangles.Add(new SceneTriangle(mesh.Nodes[a] + d, mesh.Nodes[b] + d, mesh.Nodes[c] + d, color, cell, 7, tet));
        }
        for (int f = 0; f < mesh.T1.Length; f++)
        {
            int t1 = mesh.T1[f], t2 = mesh.T2[f];
            bool k1 = keep[t1], k2 = t2 >= 0 && keep[t2];
            bool split = exploded && t2 >= 0 && mesh.SubCells[t1] != mesh.SubCells[t2];
            if (k1 && (!k2 || split)) Add(mesh.A[f], mesh.B[f], mesh.C[f], t1);
            if (k2 && (!k1 || split)) Add(mesh.A[f], mesh.C[f], mesh.B[f], t2);
        }
        return triangles;
    }

    private static Vector3 ToVector(Vec3 p) => new((float)p.X, (float)p.Y, (float)p.Z);

    private async Task LoadMeshAsync()
    {
        IsLoadingMesh = true;
        try
        {
            var path = MeshPath;
            _mesh = await Task.Run(() => MeshFaces.Build(AbaqusInpReader.Read(path)));
            var q = _mesh.MinDihedralDegrees;
            MeshStats = L.P(q.Length, "{0:N0} elements · smallest dihedral {1:0.00}° · {2} below 5°, {3} below 10°", q.Length, q.Min(), q.Count(d => d < 5), q.Count(d => d < 10));
            MeshOptionsChanged();
            Update();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException)
        {
            Message = L.F("The mesh can't be read: {0}", ex.Message);
            ShowMesh = false;
        }
        finally
        {
            IsLoadingMesh = false;
        }
    }

    // Explode directions: a grain moves away from the cube's centre with its offset from it,
    // and each of its layers moves along the twin normal with its offset from the grain's
    // centre (the normal is the one of a face between two layers of the grain).
    private void ComputeExplodeOffsets()
    {
        var tess = _tess!;
        int count = tess.CellCount;
        var cid = Enumerable.Range(0, count).Select(c => c < _subCells.Length ? _subCells[c].Cid : c + 1).ToArray();
        var centres = new Vec3[count];
        var volumes = new double[count];
        for (int c = 0; c < count; c++)
        {
            centres[c] = tess.VertexCentre(c);
            volumes[c] = Math.Max(PlaneSection.Volume(PlaneSection.ClipCell(tess, c, null).Select(p => p.Polygon)), 1e-18);
        }
        var grainCentre = new Dictionary<int, Vec3>();
        foreach (var group in Enumerable.Range(0, count).GroupBy(c => cid[c]))
        {
            double v = group.Sum(c => volumes[c]);
            grainCentre[group.Key] = group.Aggregate(Vec3.Zero, (s, c) => s + volumes[c] * centres[c]) / v;
        }
        var normals = new Dictionary<int, Vec3>();
        var cells = tess.FaceCells;
        for (int f = 0; f < cells.Count; f++)
        {
            var (a, b) = (cells[f][0], cells[f][1]);
            if (b < 0 || cid[a] != cid[b] || normals.ContainsKey(cid[a])) continue;
            normals[cid[a]] = Vec3.Newell(tess.Faces[f].Select(i => tess.Vertices[i]).ToList()).Normalized();
        }
        _grainOffsets = new Vec3[count];
        _layerOffsets = new Vec3[count];
        for (int c = 0; c < count; c++)
        {
            var g = grainCentre[cid[c]];
            _grainOffsets[c] = g - 0.5 * (_domainMin + _domainMax);
            if (normals.TryGetValue(cid[c], out var n))
                _layerOffsets[c] = 1.5 * Vec3.Dot(centres[c] - g, n) * n;
        }
    }

    private Color Fill(SubCellInfo info, CellRecord? cell, double[] reference)
    {
        switch (Coloring)
        {
            case SectionColoring.Orientation:
                var (r, g, b) = IpfColoring.Cubic(info.Orientation, reference);
                return Color.FromRgb((byte)(255 * r), (byte)(255 * g), (byte)(255 * b));
            case SectionColoring.Phase:
                return info.IsLamella ? Colormaps.Lamella : Colormaps.Matrix;
            case SectionColoring.Grain:
                double hue = (info.Cid * 0.618033988749895) % 1;
                return Hsv(hue, 0.45, info.IsLamella ? 0.62 : 0.92);
            case SectionColoring.Propensity:
                if (cell is null) return Colors.Gray;
                double t = _maxPropensity > _minPropensity ? (cell.TwinningPropensity - _minPropensity) / (_maxPropensity - _minPropensity) : 0;
                return Colormaps.Sample(Colormaps.ScalarStops, t);
            case SectionColoring.Parent:
                return Hsv((info.Parent * 0.618033988749895) % 1, 0.45, 0.80 + 0.06 * (info.Cid % 3));
            case SectionColoring.ElementQuality:
                return Colormaps.NoValue; // only meaningful for mesh elements
            default:
                if (!_fractions.TryGetValue(info.Cid, out var f) || f.Target <= 0) return Colormaps.NoValue;
                double error = (f.Cube - f.Target) / f.Target;
                return Colormaps.Sample(Colormaps.Diverging, 0.5 + 0.5 * Math.Clamp(error / _maxFractionError, -1, 1));
        }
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

    // Convex hull (counter-clockwise) of the section's points: the domain's outline.
    internal static Point[] ConvexHull(IEnumerable<Point> points)
    {
        var p = points.Distinct().OrderBy(q => q.X).ThenBy(q => q.Y).ToList();
        if (p.Count < 3) return [.. p];
        static double Cross(Point o, Point a, Point b) => (a.X - o.X) * (b.Y - o.Y) - (a.Y - o.Y) * (b.X - o.X);
        var hull = new List<Point>();
        foreach (var pass in new[] { p, Enumerable.Reverse(p).ToList() })
        {
            int start = hull.Count;
            foreach (var q in pass)
            {
                while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], q) <= 1e-12) hull.RemoveAt(hull.Count - 1);
                hull.Add(q);
            }
            hull.RemoveAt(hull.Count - 1);
        }
        return [.. hull];
    }

    // geometry/subcells.csv, or (for other .tess files) one grain per cell with the file's
    // orientations.
    private static SubCellInfo[] ReadSubCells(string path, Tessellation tess)
    {
        if (!File.Exists(path))
            return Enumerable.Range(0, tess.CellCount)
                .Select(c => new SubCellInfo(c + 1, 1, false,
                    tess.Orientations is { } o && NeperOrientation.IsSupported(tess.OrientationDescriptor)
                        ? NeperOrientation.EulerBunge(NeperOrientation.Matrix(tess.OrientationDescriptor!, o[c]))
                        : [0, 0, 0]))
                .ToArray();
        var lines = File.ReadAllLines(path);
        var header = lines[0].Split(',');
        int Col(string name) => Array.IndexOf(header, name) is var i and >= 0 ? i : throw new InvalidDataException(L.F("{0}: no column {1}.", path, name));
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
