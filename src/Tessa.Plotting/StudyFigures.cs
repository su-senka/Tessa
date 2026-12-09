using System.Text.Json;
using Tessa.Analysis;
using Tessa.Studies;

namespace Tessa.Plotting;

// The article's figures 5–8 from a study's finished runs:
//   5  histograms of the twinning propensity, one panel per grid point (runs pooled)
//   6  histograms of the lamella volume fraction V_t, likewise
//   7  share of inner grains with k lamellae against a numeric grid key, one panel per value
//      of the other keys, mean over the realizations with its 95% t interval
//   8  KDE of the normalised centre and semi-width of the lamellae in grains with exactly two,
//      one figure per grid point
// Shared by `tessa plot` and the desktop app's study results.
public static class StudyFigures
{
    public enum Kind { Propensity, VolumeFraction, LamellaCounts, LamellaPositions }

    // The paper's figure number.
    public static int Number(Kind kind) => kind switch
    {
        Kind.Propensity => 5,
        Kind.VolumeFraction => 6,
        Kind.LamellaCounts => 7,
        Kind.LamellaPositions => 8,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    // The grid keys with more than one value: the panels of figures 5, 6 and 8.
    public static IReadOnlyList<string> VaryingKeys(StudyDefinition d) =>
        d.Grid.Where(a => a.Values.Count > 1).Select(a => a.Key).ToList();

    // Grid keys usable as the x axis of figure 7: numeric with more than one value.
    public static IReadOnlyList<string> NumericKeys(StudyDefinition d) =>
        d.Grid.Where(a => a.Values.Count > 1 && a.Values.All(v => v.GetValueKind() == JsonValueKind.Number))
            .Select(a => a.Key).ToList();

    public static RunData Load(StudyPlan plan, PlannedRun run) => RunData.Load(
        Path.Combine(StudyRunner.RunDirectory(plan.Definition, run), "artifacts", "results.json"), run.Id);

    // Writes the figure as PNG files named from outPrefix and returns their paths. x: the
    // x-axis key of figure 7 (default: the first numeric varying key). maxPanels guards against
    // unreadable figures of large grids.
    public static IReadOnlyList<string> Draw(StudyPlan plan, Kind kind, string outPrefix, string? x = null, int maxPanels = 16)
    {
        var d = plan.Definition;
        var by = VaryingKeys(d);
        switch (kind)
        {
            case Kind.Propensity:
            case Kind.VolumeFraction:
            {
                var groups = Groups(plan, by, maxPanels);
                var runs = groups.Select(g => (g.Label, RunData.Pool(g.Label, g.Runs.Select(r => Load(plan, r))))).ToList();
                var metric = kind == Kind.Propensity ? DistributionMetric.Propensity : DistributionMetric.VolumeFraction;
                return [Figures.Distributions(runs, metric, outPrefix + (kind == Kind.Propensity ? "-propensity.png" : "-volume-fraction.png"))];
            }
            case Kind.LamellaCounts:
            {
                x ??= NumericKeys(d) is [var first, ..] ? first
                    : throw new StudyException("Figure 7 needs a numeric grid key with more than one value for its x axis.");
                var xAxis = d.Grid[StudySelection.AxisIndex(d, x)];
                if (xAxis.Values.Any(v => v.GetValueKind() != JsonValueKind.Number))
                    throw new StudyException($"{x}: its values must be numbers.");
                int xIndex = d.Grid.ToList().IndexOf(xAxis);
                int kMax = d.BaseConfig["max_lamellae_per_cell"]?.GetValue<int>() ?? 3;
                if (d.Grid.FirstOrDefault(a => a.Key == "max_lamellae_per_cell") is { } lmax)
                    kMax = lmax.Values.Max(v => v.GetValue<int>());
                var panels = Groups(plan, by.Where(k => k != xAxis.Key).ToList(), maxPanels).Select(g =>
                {
                    var points = g.Runs
                        .GroupBy(r => r.Values[xIndex].GetValue<double>())
                        .OrderBy(p => p.Key)
                        .Select(p => (p.Key, (IReadOnlyList<double[]>)p.Select(r => Load(plan, r).LamellaCountShares(kMax)).ToList()))
                        .ToList();
                    return (g.Label, (IReadOnlyList<(double, IReadOnlyList<double[]>)>)points);
                }).ToList();
                return [Figures.LamellaCounts(panels, xAxis.Key, outPrefix + "-lamella-counts.png")];
            }
            case Kind.LamellaPositions:
            {
                var written = new List<string>();
                foreach (var (g, i) in Groups(plan, by, maxPanels).Select((g, i) => (g, i)))
                {
                    var pooled = RunData.Pool(g.Label, g.Runs.Select(r => Load(plan, r)));
                    var paths = Figures.LamellaDensity(pooled, $"{outPrefix}-lamellae-{i + 1:D2}");
                    written.AddRange(paths.Where(p => p.EndsWith("-2-lamellae.png", StringComparison.Ordinal)));
                }
                return written;
            }
            default:
                throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    // The label of figure 8's i-th file (the grid point it pools).
    public static IReadOnlyList<string> GroupLabels(StudyPlan plan, int maxPanels = 16) =>
        Groups(plan, VaryingKeys(plan.Definition), maxPanels).Select(g => g.Label).ToList();

    private static IReadOnlyList<StudySelection.Group> Groups(StudyPlan plan, IReadOnlyList<string> by, int maxPanels)
    {
        var groups = StudySelection.Select(plan, [], by);
        if (groups.Count == 0) throw new StudyException("The study has no finished runs yet.");
        if (groups.Count > maxPanels)
            throw new StudyException($"The figure would have {groups.Count} panels, more than {maxPanels}; use `tessa plot` with --where to choose some.");
        return groups;
    }
}
