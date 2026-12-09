using System.Text;
using Tessa.Infra;
using Tessa.Solver;

namespace Tessa.Neper;

// One piece of a grain's Feret interval after clipping to the unit cube: matrix ("gap")
// or twin lamella.
public sealed record Segment(double Length, bool IsLamella);

// A segment with its ends along the grain's twinning normal (see SegmentBoundsInSubinterval).
// Lamella: the index of the segment's lamella in its cell's list (-1 for a gap).
public sealed record SegmentBounds(double Lower, double Upper, bool IsLamella)
{
    public int Lamella { get; init; } = -1;
}

// The grains that intersect the unit cube, with their lamellar segments along the twinning
// normal — the input of the two-scale Neper tessellation. CellIndices are the grains'
// positions in the full cell list; Bounds are the segments with their ends along the normal.
public sealed record TwoScaleLayout(
    IReadOnlyList<Cell> Cells, IReadOnlyList<IReadOnlyList<Segment>> Segments,
    IReadOnlyList<int> CellIndices, IReadOnlyList<IReadOnlyList<SegmentBounds>> Bounds);

// Port of tools.prepare_for_neper() from the original code: builds the Neper input files
// for a two-scale tessellation (grains, each split into lamellar layers along its twinning
// normal) and runs Neper twice — first the grain tessellation small.tess, then the lamellar
// 2scale.tess. Files are written in the original format, byte for byte.
//
// syntax (NeperSyntax) picks the Neper the files are written for: Legacy (Neper ≤ 6, the
// original files) or Neper7, which takes the Laguerre weights w = r² in the weight file and
// "-reg" for "-regularization". The grains' tessellation is the same either way.
public static class TwoScaleExport
{
    public const string SmallTess = "small.tess";
    public const string TwoScaleTess = "2scale.tess";

    // Segments shorter than this are dropped from lam_wid (original behaviour).
    private const double MinimumSegmentWidth = 0.001;

    // unitCubeA/B: each grain's Feret interval after clipping to the unit cube, along the
    // same twinning normal as cell.A/B. Grains outside the cube have both ends 0.
    public static TwoScaleLayout Layout(
        IReadOnlyList<Cell> cells, IReadOnlyList<double> unitCubeA, IReadOnlyList<double> unitCubeB)
    {
        var kept = new List<Cell>();
        var segments = new List<IReadOnlyList<Segment>>();
        var indices = new List<int>();
        var bounds = new List<IReadOnlyList<SegmentBounds>>();
        for (int i = 0; i < cells.Count; i++)
        {
            // process_feret_data: the original keeps a grain only if both ends are non-zero.
            if (unitCubeA[i] == 0 || unitCubeB[i] == 0) continue;
            var cellBounds = SegmentBoundsInSubinterval(cells[i].Lamellae, cells[i].A, cells[i].B, unitCubeA[i], unitCubeB[i]);
            kept.Add(cells[i]);
            indices.Add(i);
            bounds.Add(cellBounds);
            segments.Add(cellBounds.Select(s => new Segment(s.Upper - s.Lower, s.IsLamella)).ToList());
        }
        return new TwoScaleLayout(kept, segments, indices, bounds);
    }

    // Mirrors segment_lengths_in_subinterval(): splits [a, b] into alternating gap and
    // lamella segments at the lamella boundaries (centre ± half-width), clips each to (c, d)
    // and keeps those of positive length.
    public static List<Segment> SegmentLengthsInSubinterval(
        IReadOnlyList<Lamella> lamellae, double a, double b, double c, double d) =>
        SegmentBoundsInSubinterval(lamellae, a, b, c, d)
            .Select(s => new Segment(s.Upper - s.Lower, s.IsLamella))
            .ToList();

    // The same segments with their ends along the twinning normal, t = (p − g) · n:
    // Lower = max(boundary, c) and Upper = min(next boundary, d), so Upper − Lower is the
    // length written to lam_wid, computed the same way.
    public static List<SegmentBounds> SegmentBoundsInSubinterval(
        IReadOnlyList<Lamella> lamellae, double a, double b, double c, double d)
    {
        var boundaries = new List<double> { a };
        var isLamella = new List<bool> { false };
        foreach (var lamella in lamellae)
        {
            boundaries.Add(lamella.Center - lamella.Width);
            isLamella.Add(true);
            boundaries.Add(lamella.Center + lamella.Width);
            isLamella.Add(false);
        }
        boundaries.Add(b);

        var segments = new List<SegmentBounds>();
        for (int i = 0; i < boundaries.Count - 1; i++)
        {
            double lower = Math.Max(boundaries[i], c), upper = Math.Min(boundaries[i + 1], d);
            if (upper - lower > 0)
                segments.Add(new SegmentBounds(lower, upper, isLamella[i]) { Lamella = isLamella[i] ? (i - 1) / 2 : -1 });
        }
        return segments;
    }

    // Writes the Neper input files into `directory` (write_auxiliary_files and
    // write_additional_files_for_neper): seed, weight, ori, ori2, lam_pos, small_normals,
    // cell<i> and lam_wid.
    //
    // consistentSegments (ModelOptions.ConsistentNeperExport): drop a skipped narrow segment
    // from cell<i> as well, so both files list the same segments. Otherwise, with the Legacy
    // syntax, the files match the original code byte for byte; with Neper7 only the weight
    // file differs (SeedWeight).
    public static void WriteInputs(
        TwoScaleLayout layout, string directory, bool consistentSegments = false, NeperSyntax syntax = NeperSyntax.Legacy)
    {
        Directory.CreateDirectory(directory);
        var cells = layout.Cells;
        string R(double v) => PythonFloat.Repr(v);

        Write(directory, "seed", cells.Select(c => $"{R(c.Generator[0])} {R(c.Generator[1])} {R(c.Generator[2])}\n"));
        Write(directory, "weight", cells.Select(c => $"{R(SeedWeight(c.Radius, syntax))}\n"));
        Write(directory, "ori2", cells.Select((_, i) => $"{i + 1} file(cell{i + 1},des=euler-bunge:passive)\n"));
        Write(directory, "lam_pos", cells.Select((_, i) => $"{i + 1} start\n"));
        Write(directory, "ori", cells.Select(c => $"{R(c.Orientation[0])} {R(c.Orientation[1])} {R(c.Orientation[2])}\n"));
        Write(directory, "small_normals", cells.Select((c, i) =>
            $"{i + 1} {R(c.TwinningNormal[0])} {R(c.TwinningNormal[1])} {R(c.TwinningNormal[2])}\n"));

        // cell<i>: one orientation per segment — the grain's own for gaps, the twin's for
        // lamellae. One small file per grain, so they are written in parallel.
        Parallel.For(0, cells.Count, i =>
        {
            var cell = cells[i];
            var segments = consistentSegments ? KeptSegments(layout.Segments[i]) : layout.Segments[i];
            Write(directory, $"cell{i + 1}", segments.Select(s =>
            {
                var o = s.IsLamella ? cell.LamellaOrientation : cell.Orientation;
                return $"{R(o[0])} {R(o[1])} {R(o[2])}\n";
            }));
        });

        // lam_wid: "<i> w1:w2:…:wn". A single segment is written "w:0"; otherwise segments
        // narrower than 0.001 are skipped. (As in the original, skipping the last segment
        // leaves a trailing ':' and cell<i> keeps a line for every segment.)
        Write(directory, "lam_wid", cells.Select((_, i) =>
        {
            var sb = new StringBuilder().Append(i + 1).Append(' ');
            if (consistentSegments)
            {
                var kept = KeptSegments(layout.Segments[i]);
                sb.AppendJoin(':', kept.Select(s => R(s.Length)));
                if (kept.Count == 1) sb.Append(":0");
                return sb.Append('\n').ToString();
            }

            var segments = layout.Segments[i];
            if (segments.Count == 1)
            {
                sb.Append(R(segments[0].Length)).Append(":0");
            }
            else
            {
                for (int j = 0; j < segments.Count; j++)
                {
                    if (segments[j].Length < MinimumSegmentWidth) continue;
                    sb.Append(R(segments[j].Length));
                    if (j != segments.Count - 1) sb.Append(':');
                }
            }
            return sb.Append('\n').ToString();
        }));
    }

    // The value written to the weight file for a grain of Laguerre radius r: r itself for
    // Neper ≤ 6 (which squares it), the Laguerre weight w = r² for Neper 7.
    public static double SeedWeight(double radius, NeperSyntax syntax) =>
        syntax == NeperSyntax.Neper7 ? radius * radius : radius;

    // The syntax to write for a Neper runner: from its version, Legacy when it is unknown
    // or Neper is not run.
    public static NeperSyntax SyntaxFor(INeperRunner? neper) => neper?.Version?.Syntax ?? NeperSyntax.Legacy;

    // What WriteInputs gives Neper for one grain: the segments whose widths are written to
    // lam_wid, the number of orientation lines in cell<i>, and the segments left out.
    // The export means layer k to take its width from entry k of lam_wid and its orientation
    // from line k of cell<i>, so when the counts differ every layer after a skipped segment
    // gets the orientation meant for its neighbour; when they agree but segments were
    // skipped, the later layers move by the skipped width and Neper adds an extra layer to
    // fill the grain, which shifts the numbering of all later sub-cells in 2scale.tess.
    public static ExportedGrain Exported(IReadOnlyList<Segment> segments, bool consistentSegments)
    {
        if (consistentSegments)
        {
            var kept = KeptSegments(segments);
            var dropped = ReferenceEquals(kept, segments)
                ? []
                : segments.Where(s => s.Length < MinimumSegmentWidth).ToList();
            return new ExportedGrain(kept, kept.Count, dropped);
        }
        if (segments.Count == 1)
            return new ExportedGrain(segments, 1, []);
        return new ExportedGrain(
            segments.Where(s => s.Length >= MinimumSegmentWidth).ToList(),
            segments.Count,
            segments.Where(s => s.Length < MinimumSegmentWidth).ToList());
    }

    // The segments written with consistentSegments: all of a single-segment grain; otherwise
    // those at least MinimumSegmentWidth wide (all of them if none is).
    private static IReadOnlyList<Segment> KeptSegments(IReadOnlyList<Segment> segments)
    {
        if (segments.Count == 1) return segments;
        var kept = segments.Where(s => s.Length >= MinimumSegmentWidth).ToList();
        return kept.Count > 0 ? kept : segments;
    }

    // create_first_tessellation(): the grain tessellation, from the grains' generators,
    // Laguerre weights and orientations. Run in the directory holding the input files.
    // The same for every Neper version: the weight file carries the difference.
    public static IReadOnlyList<string> FirstTessellationArguments(int grains) =>
    [
        "-T", "-n", grains.ToString(System.Globalization.CultureInfo.InvariantCulture),
        "-morphooptiini", "coo:file(seed),weight:file(weight)",
        "-crysym", "cubic",
        "-morpho", "voronoi",
        "-ori", "file(ori,des=euler-bunge:passive)",
        "-oridescriptor", "euler-bunge:passive",
        "-o", "small",
    ];

    // create_second_tessellation(): splits every grain of small.tess into lamellae of the
    // widths in lam_wid, perpendicular to small_normals, with per-layer orientations.
    // regularization (ModelOptions.NeperRegularization) adds the original "-regularization 1"
    // ("-reg 1" for Neper 7), which merges small edges and so can merge or remove thin
    // lamellae. The lamellar widths in lam_wid are lengths, not weights, and small.tess is
    // read by the Neper that wrote it, so nothing else changes with the version.
    public static IReadOnlyList<string> SecondTessellationArguments(
        int grains, bool regularization = false, NeperSyntax syntax = NeperSyntax.Legacy) =>
    [
        "-T",
        .. regularization ? new[] { syntax == NeperSyntax.Neper7 ? "-reg" : "-regularization", "1" } : [],
        "-n", $"{grains}::from_morpho",
        "-morphooptiini", $"file({SmallTess})",
        "-morpho", "voronoi::lamellar(w=msfile(lam_wid),v=msfile(small_normals),pos=msfile(lam_pos))",
        "-ori", "random::file(ori2,des=euler-bunge:passive)",
        "-oridescriptor", "euler-bunge:passive",
        "-o", "2scale",
    ];

    // Runs both Neper passes in `directory` and checks the outputs. Returns the paths of
    // small.tess and 2scale.tess. The inputs must have been written with SyntaxFor(neper).
    public static (string SmallTess, string TwoScaleTess) RunNeper(
        INeperRunner neper, TwoScaleLayout layout, string directory, bool regularization = false)
    {
        int grains = layout.Cells.Count;
        var syntax = SyntaxFor(neper);
        neper.Run(FirstTessellationArguments(grains), directory);
        var small = Path.Combine(directory, SmallTess);
        TessellationIo.AssertValid(small, minCells: grains);

        neper.Run(SecondTessellationArguments(grains, regularization, syntax), directory);
        var twoScale = Path.Combine(directory, TwoScaleTess);
        TessellationIo.AssertValid(twoScale, minCells: grains);
        return (small, twoScale);
    }

    private static void Write(string directory, string name, IEnumerable<string> lines) =>
        Filesystem.WriteText(Path.Combine(directory, name), string.Concat(lines));
}

// One grain of the Neper export: the segments written to lam_wid (in order), the number of
// orientation lines written to cell<i>, and the segments that were left out.
public sealed record ExportedGrain(
    IReadOnlyList<Segment> Widths, int Orientations, IReadOnlyList<Segment> Skipped)
{
    // Every layer gets the orientation meant for it.
    public bool OrientationsMatch => Orientations == Widths.Count;
}
