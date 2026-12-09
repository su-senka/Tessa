using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Tessa.Crystallography;
using Tessa.Infra;
using Tessa.Neper;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.Runner;

// fraction_check.csv: how close each grain's twin volume fraction is to the target, measured
// at every step from the solver to the Neper input.
//
//   target_fraction   the solver's target: the grain's volume fraction when it twins (inner
//                     and propensity above its threshold), else 0.
//   solver_fraction   Σ lamella volume / cell volume as the solver measured it (the sampled,
//                     linearly interpolated volume function).
//   exact_fraction    the same lamellae measured exactly by voro++ in the whole cell (for
//                     lamellae that end inside the grain, by clipping the cell's polyhedron).
//   cube_fraction     the lamellae measured exactly in the part of the cell inside the unit
//                     cube, which is what an exact two-scale mesh of the cube holds.
//   neper_id          the grain's number in the Neper export (its cell in small.tess, the
//                     file cell<neper_id>, line neper_id of lam_wid), empty when it lies
//                     outside the cube. (2scale.tess numbers its lamellar sub-cells, and
//                     so its poly<N> element sets, separately.)
//   segments, widths_written, orientations_written
//                     gap and lamella segments in the cube, entries written to lam_wid and
//                     lines written to cell<neper_id>.
//   skipped_lamella_width, skipped_gap_width
//                     total width of the segments left out of lam_wid.
//
// The summary (run.json "fraction_check") also gives the twin fraction of the whole cube:
// the target Σ target_i V_i / Σ V_i and the exact Σ lamella volume / Σ V_i over the grains
// inside it (V_i the grain's volume in the cube). Neper's 2scale.tess should reproduce the
// cube fraction; comparing it needs Neper and is not done here.
internal static class FractionCheck
{
    public const string FileName = "fraction_check.csv";

    internal sealed record Row(
        int Cid, int? NeperId, bool Inner, bool Twins, int Lamellae,
        double TargetFraction, double SolverFraction, double ExactFraction,
        double CubeVolume, double CubeFraction,
        int Segments, int WidthsWritten, int OrientationsWritten,
        double SkippedLamellaWidth, double SkippedGapWidth);

    public static List<Row> Compute(
        SimulationInputs inputs, TwinningParameters twinning, IReadOnlyList<Cell> cells,
        TwoScaleLayout layout, bool consistentSegments,
        IReadOnlyDictionary<int, (double Whole, double Cube)>? pieceVolumes = null)
    {
        // Lamellae span [centre − width, centre + width] along the normal, measured from the
        // generator like the Feret interval. Overlaps (which the solver doesn't produce) are
        // merged so no volume counts twice.
        var slabs = cells.Select(c => (IReadOnlyList<Slab>)Merge(c.Lamellae)).ToList();
        var whole = FeretGeometry.ComputeSlabVolumes(inputs.Generators, inputs.Radii, twinning.Normals, slabs, clipToUnitCube: false);
        var cube = FeretGeometry.ComputeSlabVolumes(inputs.Generators, inputs.Radii, twinning.Normals, slabs, clipToUnitCube: true);

        var exportIndex = new Dictionary<Cell, int>(ReferenceEqualityComparer.Instance);
        for (int i = 0; i < layout.Cells.Count; i++)
            exportIndex[layout.Cells[i]] = i;

        var rows = new List<Row>(cells.Count);
        for (int i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            bool twins = cell.IsInner && cell.TwinningPropensity > cell.TwinningThreshold;
            double solverVolume = cell.Lamellae.Sum(l => l.Volume) + (cell.SecondFamily?.Lamellae.Sum(l => l.Volume) ?? 0);
            (double Whole, double Cube)? pieces = pieceVolumes is not null && pieceVolumes.TryGetValue(i, out var v) ? v : null;

            int segments = 0, widths = 0, orientations = 0;
            double skippedLamella = 0, skippedGap = 0;
            int? neperId = null;
            if (exportIndex.TryGetValue(cell, out int p))
            {
                neperId = p + 1;
                var grain = TwoScaleExport.Exported(layout.Segments[p], consistentSegments);
                segments = layout.Segments[p].Count;
                widths = grain.Widths.Count;
                orientations = grain.Orientations;
                skippedLamella = grain.Skipped.Where(s => s.IsLamella).Sum(s => s.Length);
                skippedGap = grain.Skipped.Where(s => !s.IsLamella).Sum(s => s.Length);
            }

            rows.Add(new Row(
                cell.Cid, neperId, cell.IsInner, twins, cell.Lamellae.Count,
                TargetFraction: twins ? cell.VolumeFraction : 0.0,
                SolverFraction: Ratio(solverVolume, cell.Volume),
                ExactFraction: Ratio(pieces?.Whole ?? whole.Slabs[i].Sum(), whole.CellVolumes[i]),
                CubeVolume: cube.CellVolumes[i],
                CubeFraction: Ratio(pieces?.Cube ?? cube.Slabs[i].Sum(), cube.CellVolumes[i]),
                segments, widths, orientations, skippedLamella, skippedGap));
        }
        return rows;
    }

    public static string Write(string path, IReadOnlyList<Row> rows)
    {
        static string F(double v) => v.ToString("R", CultureInfo.InvariantCulture);
        var sb = new StringBuilder(
            "cid,neper_id,inner,twins,lamellae,target_fraction,solver_fraction,exact_fraction," +
            "cube_volume,cube_fraction,segments,widths_written,orientations_written," +
            "skipped_lamella_width,skipped_gap_width\n");
        foreach (var r in rows)
            sb.Append(CultureInfo.InvariantCulture,
                $"{r.Cid},{r.NeperId?.ToString(CultureInfo.InvariantCulture)},{(r.Inner ? 1 : 0)},{(r.Twins ? 1 : 0)},{r.Lamellae}," +
                $"{F(r.TargetFraction)},{F(r.SolverFraction)},{F(r.ExactFraction)}," +
                $"{F(r.CubeVolume)},{F(r.CubeFraction)},{r.Segments},{r.WidthsWritten},{r.OrientationsWritten}," +
                $"{F(r.SkippedLamellaWidth)},{F(r.SkippedGapWidth)}\n");
        return Filesystem.WriteText(path, sb.ToString());
    }

    public static JsonObject Summary(IReadOnlyList<Row> rows)
    {
        var twinning = rows.Where(r => r.Twins).ToList();
        var exported = rows.Where(r => r.NeperId is not null).ToList();
        double cubeVolume = exported.Sum(r => r.CubeVolume);

        static double MaxAbs(IEnumerable<double> values) => values.DefaultIfEmpty(0).Max(Math.Abs);
        static double MeanAbs(IEnumerable<double> values) => values.DefaultIfEmpty(0).Average(Math.Abs);
        static JsonNode Round(double v) => Math.Round(v, 9);

        return new JsonObject
        {
            ["file"] = FileName,
            ["twinning_grains"] = twinning.Count,
            ["twinning_grains_without_lamellae"] = twinning.Count(r => r.Lamellae == 0),
            ["solver_error_max"] = Round(MaxAbs(twinning.Select(r => r.SolverFraction - r.TargetFraction))),
            ["exact_error_max"] = Round(MaxAbs(twinning.Select(r => r.ExactFraction - r.TargetFraction))),
            ["exact_error_mean"] = Round(MeanAbs(twinning.Select(r => r.ExactFraction - r.TargetFraction))),
            ["cube"] = new JsonObject
            {
                ["grains"] = exported.Count,
                ["volume"] = Round(cubeVolume),
                ["target_fraction"] = Round(Ratio(exported.Sum(r => r.TargetFraction * r.CubeVolume), cubeVolume)),
                ["exact_fraction"] = Round(Ratio(exported.Sum(r => r.CubeFraction * r.CubeVolume), cubeVolume)),
            },
            ["neper_input"] = new JsonObject
            {
                ["grains_with_skipped_segments"] = exported.Count(r => r.WidthsWritten < r.Segments),
                ["grains_with_misassigned_orientations"] = exported.Count(r => r.OrientationsWritten != r.WidthsWritten),
                ["skipped_lamella_width"] = Round(exported.Sum(r => r.SkippedLamellaWidth)),
                ["skipped_gap_width"] = Round(exported.Sum(r => r.SkippedGapWidth)),
            },
        };
    }

    private static double Ratio(double part, double whole) => whole > 0 ? part / whole : 0.0;

    private static List<Slab> Merge(IReadOnlyList<Lamella> lamellae)
    {
        var merged = new List<Slab>();
        foreach (var l in lamellae.OrderBy(l => l.Center - l.Width))
        {
            double lo = l.Center - l.Width, hi = l.Center + l.Width;
            if (merged.Count > 0 && lo <= merged[^1].Upper)
                merged[^1] = merged[^1] with { Upper = Math.Max(merged[^1].Upper, hi) };
            else
                merged.Add(new Slab(lo, hi));
        }
        return merged;
    }
}
