using System.ComponentModel;
using System.Globalization;
using System.Text.Json.Nodes;
using CommunityToolkit.Mvvm.ComponentModel;
using Tessa.Analysis;
using Tessa.Design.Localization;
using Tessa.Desktop.Services;

namespace Tessa.Desktop.ViewModels;

// One quantity of two runs side by side; Difference is right − left (numbers) or whether they differ.
public sealed record CompareRow(string Label, string Left, string Right, string Difference)
{
    public bool Differs => Difference.Length > 0 && Difference != "0" && Difference != "=";
}

// Two runs side by side: their results, the settings that differ, and their sections or 3D
// views at the same plane (the right view follows the left one's controls).
public sealed partial class CompareViewModel : ObservableObject, IPage
{
    // Section settings the right view takes from the left one.
    private static readonly string[] Synced =
    [
        nameof(SectionViewModel.Mode), nameof(SectionViewModel.Axis), nameof(SectionViewModel.Position),
        nameof(SectionViewModel.Azimuth), nameof(SectionViewModel.Elevation), nameof(SectionViewModel.Coloring),
        nameof(SectionViewModel.IpfReference), nameof(SectionViewModel.TwinnedOnly), nameof(SectionViewModel.CutAtPlane),
        nameof(SectionViewModel.Explode),
    ];

    private IReadOnlyList<RunSummary> _runs = [];

    public string Title => L.T("Compare Runs");
    public string? Subtitle => Left is { } a && Right is { } b ? $"{a.Name} · {b.Name}" : null;
    public object? Inspector => null;

    [ObservableProperty] private IReadOnlyList<string> _runNames = [];
    [ObservableProperty] private int _leftIndex = -1;
    [ObservableProperty] private int _rightIndex = -1;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Subtitle))] private RunSummary? _left;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Subtitle))] private RunSummary? _right;
    [ObservableProperty] private SectionViewModel? _leftSection;
    [ObservableProperty] private SectionViewModel? _rightSection;
    [ObservableProperty] private IReadOnlyList<CompareRow> _results = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasSettingRows))] private IReadOnlyList<CompareRow> _settings = [];
    [ObservableProperty] private string? _error;

    public bool HasBoth => LeftSection is not null && RightSection is not null;
    public bool HasSettingRows => Settings.Count > 0;
    public bool HasFewRuns => _runs.Count < 2;

    // The runs to choose from (History's); keeps the chosen runs when they are still there.
    public void SetRuns(IReadOnlyList<RunSummary> runs, RunSummary? preferLeft = null)
    {
        var (left, right) = (preferLeft ?? Left, Right);
        _runs = runs;
        RunNames = runs.Select(r => $"{r.Name} — {r.Subtitle}").ToList();
        int Find(RunSummary? r) => r is null ? -1 : runs.ToList().FindIndex(x => x.WorkspaceDir == r.WorkspaceDir);
        int l = Find(left), r = Find(right);
        if (l < 0) l = runs.Count > 0 ? 0 : -1;
        if (r < 0 || r == l) r = runs.Count > 1 ? (l == 0 ? 1 : 0) : -1;
        LeftIndex = l;
        RightIndex = r;
        OnPropertyChanged(nameof(HasFewRuns));
    }

    // Two runs chosen elsewhere (History's selection), left and right.
    public void Show(RunSummary left, RunSummary right)
    {
        int Find(RunSummary r) => _runs.ToList().FindIndex(x => x.WorkspaceDir == r.WorkspaceDir);
        if (Find(left) < 0 || Find(right) < 0) SetRuns([left, right, .. _runs.Where(r => r.WorkspaceDir != left.WorkspaceDir && r.WorkspaceDir != right.WorkspaceDir)]);
        LeftIndex = Find(left);
        RightIndex = Find(right);
    }

    partial void OnLeftIndexChanged(int value) => Left = value >= 0 && value < _runs.Count ? _runs[value] : null;
    partial void OnRightIndexChanged(int value) => Right = value >= 0 && value < _runs.Count ? _runs[value] : null;
    partial void OnLeftChanged(RunSummary? value) => Load();
    partial void OnRightChanged(RunSummary? value) => Load();

    private RunData? _leftRun, _rightRun;

    private void Load()
    {
        Error = null;
        try
        {
            if (Left is { } l && (_leftRun is null || _leftRun.ResultsPath != l.ResultsPath))
            {
                _leftRun = RunData.Load(l.ResultsPath, l.Name);
                if (LeftSection is not null) LeftSection.PropertyChanged -= Follow;
                LeftSection = new SectionViewModel(l.WorkspaceDir, _leftRun);
                LeftSection.PropertyChanged += Follow;
                LeftSection.EnsureLoaded();
                CopySettings();
            }
            if (Right is { } r && (_rightRun is null || _rightRun.ResultsPath != r.ResultsPath))
            {
                _rightRun = RunData.Load(r.ResultsPath, r.Name);
                RightSection = new SectionViewModel(r.WorkspaceDir, _rightRun) { ShowsControls = false };
                RightSection.EnsureLoaded();
                CopySettings();
            }
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException)
        {
            Error = ex.Message;
        }
        OnPropertyChanged(nameof(HasBoth));
        if (_leftRun is { } a && _rightRun is { } b)
        {
            Results = ResultRows(a, b);
            Settings = SettingRows(a.Manifest?["config"] as JsonObject, b.Manifest?["config"] as JsonObject);
        }
    }

    private void Follow(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is { } name && Synced.Contains(name)) CopySettings();
    }

    private void CopySettings()
    {
        if (LeftSection is not { } a || RightSection is not { } b) return;
        b.Mode = a.Mode;
        b.Axis = a.Axis;
        b.Position = a.Position;
        b.Azimuth = a.Azimuth;
        b.Elevation = a.Elevation;
        b.Coloring = a.Coloring;
        b.IpfReference = a.IpfReference;
        b.TwinnedOnly = a.TwinnedOnly;
        b.CutAtPlane = a.CutAtPlane;
        b.Explode = a.Explode;
    }

    internal static IReadOnlyList<CompareRow> ResultRows(RunData a, RunData b)
    {
        var rows = new List<CompareRow>();
        void Number(string label, double? x, double? y, string format)
        {
            string F(double? v) => v is { } d && double.IsFinite(d) ? d.ToString(format, CultureInfo.InvariantCulture) : "–";
            string diff = x is { } p && y is { } q && double.IsFinite(p) && double.IsFinite(q)
                ? (q - p == 0 ? "0" : (q - p).ToString("+" + format + ";−" + format, CultureInfo.InvariantCulture)) : "";
            rows.Add(new CompareRow(label, F(x), F(y), diff));
        }
        static List<CellRecord> Inner(RunData r) => r.Cells.Where(c => c.IsInner).ToList();
        var (ia, ib) = (Inner(a), Inner(b));
        static double Share(List<CellRecord> inner) => inner.Count == 0 ? double.NaN : (double)inner.Count(c => c.Lamellae.Count > 0) / inner.Count;
        static double PerTwinned(List<CellRecord> inner)
        {
            var t = inner.Where(c => c.Lamellae.Count > 0).ToList();
            return t.Count == 0 ? double.NaN : t.Average(c => c.Lamellae.Count);
        }
        static double Width(List<CellRecord> inner)
        {
            var w = inner.SelectMany(c => c.Lamellae.Select(l => 2 * l.Width)).ToList();
            return w.Count == 0 ? double.NaN : w.Average();
        }
        static double? Manifest(RunData r, params string[] path)
        {
            JsonNode? n = r.Manifest;
            foreach (var p in path) n = n?[p];
            return n is JsonValue v && v.TryGetValue(out double d) ? d : null;
        }

        Number(L.T("Twinned volume fraction"), Statistics.LamellaVolumeFraction(ia), Statistics.LamellaVolumeFraction(ib), "0.0000");
        Number(L.T("Twinned share of inner grains"), Share(ia), Share(ib), "0.000");
        Number(L.T("Lamellae per twinned grain"), PerTwinned(ia), PerTwinned(ib), "0.00");
        Number(L.T("Mean lamella thickness"), Width(ia), Width(ib), "0.0000");
        Number(L.T("Lamellae"), a.Cells.Sum(c => c.Lamellae.Count), b.Cells.Sum(c => c.Lamellae.Count), "0");
        Number(L.T("Inner grains"), ia.Count, ib.Count, "0");
        Number(L.T("Largest fraction error"), Manifest(a, "fraction_check", "exact_error_max"), Manifest(b, "fraction_check", "exact_error_max"), "0.000");
        Number(L.T("Thinnest layer"), Manifest(a, "geometry", "smallest_features", "thinnest_layer"), Manifest(b, "geometry", "smallest_features", "thinnest_layer"), "0.0e0");
        Number(L.T("Boundary mismatch after search"), Manifest(a, "mismatch_search", "final_mean_square") ?? Manifest(a, "neighbour_coupling", "final_mean_square"),
            Manifest(b, "mismatch_search", "final_mean_square") ?? Manifest(b, "neighbour_coupling", "final_mean_square"), "0.0000");
        Number(L.T("Duration (s)"), Manifest(a, "duration_seconds"), Manifest(b, "duration_seconds"), "0.0");
        return rows.Where(r => r.Left != "–" || r.Right != "–").ToList();
    }

    // The config keys (model options flattened) whose values differ; paths by file name.
    internal static IReadOnlyList<CompareRow> SettingRows(JsonObject? a, JsonObject? b)
    {
        if (a is null || b is null) return [];
        var (fa, fb) = (Flatten(a), Flatten(b));
        var keys = fa.Keys.Union(fb.Keys).Where(k => k is not ("run_id" or "target_path" or "seed")).Order(StringComparer.Ordinal);
        var rows = new List<CompareRow>();
        foreach (var k in keys)
        {
            fa.TryGetValue(k, out var x);
            fb.TryGetValue(k, out var y);
            if (x == y) continue;
            rows.Add(new CompareRow(k, x ?? "–", y ?? "–", "≠"));
        }
        rows.Insert(0, new CompareRow(L.T("Seed"), a["seed"]?.ToJsonString() ?? "–", b["seed"]?.ToJsonString() ?? "–",
            a["seed"]?.ToJsonString() == b["seed"]?.ToJsonString() ? "=" : "≠"));
        return rows;
    }

    private static Dictionary<string, string> Flatten(JsonObject o, string prefix = "")
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (k, v) in o)
        {
            var key = prefix + k;
            if (v is JsonObject child)
                foreach (var (ck, cv) in Flatten(child, key + ".")) d[ck] = cv;
            else
                d[key] = v is JsonValue s && k.EndsWith("_path", StringComparison.Ordinal) && s.TryGetValue(out string? path)
                    ? string.Join('/', path.Replace('\\', '/').TrimEnd('/').Split('/').TakeLast(2))
                    : v?.ToJsonString() ?? "null";
        }
        return d;
    }
}
