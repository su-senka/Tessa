using System.Globalization;
using Tessa.Analysis;
using Tessa.Crystallography;
using Tessa.Plotting;
using Tessa.Runner;
using Tessa.Studies;
using Tessa.Texture;
using Tessa.Voronoi;

namespace Tessa.Cli.Commands;

// The thesis figures (formerly uni/article/hist.py, lam_kde.py and model.py).
internal static class PlotCommand
{
    private static readonly double[] AlongZ = [0.0, 0.0, 1.0];

    internal static int Handle(string[] args)
    {
        if (args.Length == 0 || args[0] is "--help" or "-h")
        {
            PrintHelp();
            return args.Length == 0 ? 2 : 0;
        }

        var flags = ArgParser.Parse(args[1..]);
        var outPrefix = ArgParser.GetString(flags, "--out");
        if (outPrefix is null)
        {
            Console.Error.WriteLine("ERROR: --out <path prefix> is required.");
            return 2;
        }

        try
        {
            var study = StudyArgs.Parse(args[1..], flags);
            double scale = ArgParser.GetString(flags, "--scale") is { } sc
                ? double.Parse(sc, NumberStyles.Float, CultureInfo.InvariantCulture) : 1;
            using var scaled = Figures.Scaled(scale);
            var written = args[0] switch
            {
                "distributions" => Distributions(args[1..], outPrefix, study),
                "lamellae" => Lamellae(flags, outPrefix, study),
                "lamella-counts" => LamellaCounts(flags, outPrefix, study),
                "disorientations" => Disorientations(args[1..], flags, outPrefix, study),
                "boundaries" => Boundaries(args[1..], flags, outPrefix, study),
                "tsed-lin" => TsedLin(args[1..], flags, outPrefix, study),
                "sections" => Sections(args[1..], flags, outPrefix, study),
                "marking-tests" => MarkingTestsFigure(args[1..], flags, outPrefix, study),
                "grains" => Grains(flags, outPrefix),
                var other => throw new ArgumentException($"Unknown figure '{other}'. Use distributions, lamellae, lamella-counts, disorientations, boundaries, tsed-lin, sections, marking-tests or grains."),
            };
            if (study is not null && written.Count > 0)
            {
                // Which runs (by hash) the figures were made from.
                var path = $"{outPrefix}-{args[0]}-provenance.json";
                var provenance = StudySelection.Provenance(study.Plan, study.Used, ["tessa", "plot", .. args], written);
                File.WriteAllText(path, provenance.ToJsonString(new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true,
                    Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                }) + "\n");
                written.Add(path);
            }
            foreach (var path in written)
                Console.WriteLine($"Wrote {path}");
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or FormatException or NotSupportedException
                                       or System.Text.Json.JsonException or GeometryException or StudyException)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }
    }

    // --study <dir> [--where key=value]... [--by key]... [--labels a,b,...]: finished runs of a
    // study, pooled per group (see StudySelection).
    private sealed class StudyArgs
    {
        public required StudyPlan Plan { get; init; }
        public required IReadOnlyList<(string Key, string Value)> Where { get; init; }
        public required IReadOnlyList<string> By { get; init; }
        public IReadOnlyList<string>? Labels { get; init; }
        public List<PlannedRun> Used { get; } = [];

        public static StudyArgs? Parse(string[] args, IReadOnlyDictionary<string, string?> flags)
        {
            if (ArgParser.GetString(flags, "--study") is not { } path) return null;
            return new StudyArgs
            {
                Plan = StudySelection.LoadPlan(path),
                Where = ArgParser.GetAll(args, "--where").Select(w =>
                {
                    int eq = w.IndexOf('=', StringComparison.Ordinal);
                    if (eq <= 0) throw new ArgumentException($"--where takes key=value, not '{w}'.");
                    return (w[..eq].Trim(), w[(eq + 1)..].Trim());
                }).ToList(),
                By = ArgParser.GetAll(args, "--by"),
                Labels = ArgParser.GetString(flags, "--labels")?.Split(',').Select(l => l.Trim()).ToList(),
            };
        }

        // The selected groups, each pooled into one RunData; extraBy groups further.
        public List<(string Label, StudySelection.Group Group)> Groups(IReadOnlyList<string>? by = null)
        {
            var groups = StudySelection.Select(Plan, Where, by ?? By);
            if (groups.Count == 0) throw new ArgumentException("No finished run of the study matches the selection.");
            if (Labels is not null && Labels.Count != groups.Count)
                throw new ArgumentException($"--labels gives {Labels.Count} labels for {groups.Count} groups ({string.Join("; ", groups.Select(g => g.Label))}).");
            foreach (var g in groups) Used.AddRange(g.Runs);
            return groups.Select((g, i) => (Labels?[i] ?? g.Label, g)).ToList();
        }

        public RunData Load(PlannedRun run) => RunData.Load(
            Path.Combine(StudyRunner.RunDirectory(Plan.Definition, run), "artifacts", "results.json"), run.Id);

        public RunData Pool(string label, StudySelection.Group group) => RunData.Pool(label, group.Runs.Select(Load));
    }

    // --run "κ = 0=path/to/run" (label=path; without a label the run name is used), or a study
    // selection: one panel per --by group, its realizations pooled.
    private static List<string> Distributions(string[] args, string outPrefix, StudyArgs? study)
    {
        var runs = study is not null
            ? study.Groups().Select(g => (g.Label, study.Pool(g.Label, g.Group))).ToList()
            : ArgParser.GetAll(args, "--run").Select(spec =>
        {
            int eq = spec.LastIndexOf('=');
            var (label, path) = eq > 0 && (File.Exists(spec[(eq + 1)..]) || Directory.Exists(spec[(eq + 1)..]))
                ? (spec[..eq], spec[(eq + 1)..])
                : (null, spec);
            var run = RunDiscovery.Find([path]).FirstOrDefault()
                ?? throw new ArgumentException($"No results.json under {path}.");
            return (label ?? run.Name, run);
        }).ToList();
        if (runs.Count == 0) throw new ArgumentException("Give at least one --run.");

        return
        [
            Figures.Distributions(runs, DistributionMetric.Propensity, outPrefix + "-propensity.png"),
            Figures.Distributions(runs, DistributionMetric.VolumeFraction, outPrefix + "-volume-fraction.png"),
        ];
    }

    private static List<string> Lamellae(IReadOnlyDictionary<string, string?> flags, string outPrefix, StudyArgs? study)
    {
        RunData run;
        if (study is not null)
        {
            if (study.By.Count > 0) throw new ArgumentException("lamellae pools one selection; use --where, not --by.");
            var (label, group) = study.Groups().Single();
            run = study.Pool(label, group);
        }
        else
        {
            var runPath = ArgParser.GetString(flags, "--run") ?? throw new ArgumentException("--run <run dir> or --study is required.");
            run = RunDiscovery.Find([runPath]).FirstOrDefault() ?? throw new ArgumentException($"No results.json under {runPath}.");
        }
        var written = Figures.LamellaDensity(run, outPrefix);
        if (written.Count == 0)
            Console.WriteLine("No grain has enough lamellae for a density plot (at least 3 grains with 1 or 2 lamellae).");
        return written;
    }

    // Fig. 7: share of inner grains with k lamellae against --x, one panel per --by group,
    // mean and 95% interval over the realizations.
    private static List<string> LamellaCounts(IReadOnlyDictionary<string, string?> flags, string outPrefix, StudyArgs? study)
    {
        if (study is null) throw new ArgumentException("lamella-counts needs --study.");
        var x = ArgParser.GetString(flags, "--x") ?? throw new ArgumentException("--x <grid key> is required.");
        var d = study.Plan.Definition;
        var xAxis = d.Grid[StudySelection.AxisIndex(d, x)];
        if (xAxis.Values.Any(v => v.GetValueKind() != System.Text.Json.JsonValueKind.Number))
            throw new ArgumentException($"--x {x}: its values must be numbers.");
        int xIndex = d.Grid.ToList().IndexOf(xAxis);
        int kMax = ArgParser.GetInt(flags, "--k-max")
                   ?? d.BaseConfig["max_lamellae_per_cell"]?.GetValue<int>() ?? 3;

        var panels = study.Groups().Select(g =>
        {
            var points = g.Group.Runs
                .GroupBy(r => r.Values[xIndex].GetValue<double>())
                .OrderBy(p => p.Key)
                .Select(p => (p.Key, (IReadOnlyList<double[]>)p.Select(r => study.Load(r).LamellaCountShares(kMax)).ToList()))
                .ToList();
            return (g.Label, (IReadOnlyList<(double, IReadOnlyList<double[]>)>)points);
        }).ToList();
        return [Figures.LamellaCounts(panels, xAxis.Key, outPrefix + "-lamella-counts.png")];
    }

    // Neighbour disorientations per panel (inner grains sharing a face, from the run's
    // neighbour matrix) against random pairs and Mackenzie, and per run the random-labelling
    // tests (OrientationStatistics) in <prefix>-orientation-tests.csv.
    private static List<string> Disorientations(string[] args, IReadOnlyDictionary<string, string?> flags, string outPrefix,
        StudyArgs? study)
    {
        int permutations = ArgParser.GetInt(flags, "--permutations") ?? 999;
        int seed = ArgParser.GetInt(flags, "--seed") ?? 1;
        var panels = study is not null
            ? study.Groups().Select(g => (g.Label, g.Group.Runs.Select(study.Load).ToList())).ToList()
            : ArgParser.GetAll(args, "--run").Select(spec =>
            {
                var run = RunDiscovery.Find([spec]).FirstOrDefault() ?? throw new ArgumentException($"No results.json under {spec}.");
                return (run.Name, new List<RunData> { run });
            }).ToList();
        if (panels.Count == 0) throw new ArgumentException("Give --run <run>... or --study.");

        var matrices = new Dictionary<string, int[,]>(StringComparer.Ordinal);
        var csv = new System.Text.StringBuilder("panel,run,inner_grains,neighbour_pairs,statistic,observed,null_mean,null_sd,p_value,permutations\n");
        var figure = new List<(string, double[], double[])>();
        foreach (var (label, runs) in panels)
        {
            var neighbors = new List<double>();
            var randomPairs = new List<double>();
            foreach (var run in runs)
            {
                var mPath = run.Manifest?["config"]?["neighbor_matrix_path"]?.GetValue<string>()
                            ?? throw new ArgumentException($"{run.Name}: run.json names no neighbor_matrix_path.");
                if (!matrices.TryGetValue(mPath, out var m))
                    matrices[mPath] = m = OrientationSampling.ReadNeighborMatrix(mPath);
                var inner = run.Cells.Where(c => c.IsInner && c.Orientation.Count == 3).ToList();
                var g = inner.Select(c => CubicDisorientation.Matrix(c.Orientation)).ToList();
                var pairs = new List<(int, int)>();
                for (int i = 0; i < inner.Count; i++)
                    for (int j = i + 1; j < inner.Count; j++)
                        if (m[inner[i].Cid - 1, inner[j].Cid - 1] != 0) pairs.Add((i, j));
                neighbors.AddRange(OrientationStatistics.PairAngles(g, pairs).Select(a => a * 180 / Math.PI));
                randomPairs.AddRange(OrientationStatistics.RandomPairAngles(g, 20 * Math.Max(pairs.Count, 1), seed).Select(a => a * 180 / Math.PI));
                foreach (var t in OrientationStatistics.RandomLabelling(g, pairs, permutations, seed))
                    csv.Append(CultureInfo.InvariantCulture,
                        $"\"{label}\",{run.Name},{inner.Count},{pairs.Count},\"{t.Statistic}\",{t.Observed:R},{t.NullMean:R},{t.NullSd:R},{t.PValue:R},{t.Permutations}\n");
            }
            figure.Add((label, neighbors.ToArray(), randomPairs.ToArray()));
        }
        var mackenzie = CubicDisorientation.MackenzieSample(200_000, seed).Select(a => a * 180 / Math.PI).ToArray();
        var csvPath = outPrefix + "-orientation-tests.csv";
        File.WriteAllText(csvPath, csv.ToString());
        return [Figures.Disorientations(figure, mackenzie, outPrefix + "-disorientations.png"), csvPath];
    }

    // Lamellae across grain boundaries from each run's rebuilt exact geometry
    // (Tessa.Geometry.BoundaryLamellae): figure per panel, and per run <prefix>-boundaries.csv.
    private static List<string> Boundaries(string[] args, IReadOnlyDictionary<string, string?> flags, string outPrefix, StudyArgs? study)
    {
        var panels = study is not null
            ? study.Groups().Select(g => (g.Label, g.Group.Runs.Select(r => (r.Id, StudyRunner.RunDirectory(study.Plan.Definition, r))).ToList())).ToList()
            : ArgParser.GetAll(args, "--run").Select(path => (Path.GetFileName(Path.TrimEndingDirectorySeparator(path)),
                new List<(string, string)> { (Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), path) })).ToList();
        if (panels.Count == 0) throw new ArgumentException("Give --run <run dir>... or --study.");

        var csv = new System.Text.StringBuilder(
            "panel,run,boundaries,twinned_pairs,pairs_with_overlap,pooled_overlap,mean_trace_angle_deg,boundary_area,lamella_on_both_sides_area,mismatch_mean_square,mismatch_uniform,mismatch_fluctuation\n");
        bool perContact = ArgParser.HasFlag(flags, "--contacts");
        var contactCsv = new System.Text.StringBuilder("panel,run,cell_a,cell_b,area,lamella_a,lamella_b,both,trace_angle_deg,disorientation_deg\n");
        var figure = new List<(string, double[], double[], double[], double)>();
        foreach (var (label, runs) in panels)
        {
            var all = new List<Tessa.Geometry.BoundaryLamellae.Contact>();
            foreach (var (id, dir) in runs)
            {
                if (perContact)
                    foreach (var (c, angle) in Pipeline.ContactsWithDisorientation(dir))
                        contactCsv.Append(CultureInfo.InvariantCulture,
                            $"\"{label}\",{id},{c.CellA},{c.CellB},{c.Area:R},{c.LamellaA:R},{c.LamellaB:R},{c.Both:R},{c.TraceAngle:R},{angle:R}\n");
                var (contacts, mismatches) = Pipeline.BoundaryAnalysis(dir);
                var (ms, uniform, fluctuation) = Tessa.Geometry.BoundaryMismatch.Pooled(mismatches);
                all.AddRange(contacts);
                var twinned = contacts.Where(c => double.IsFinite(c.TraceAngle)).ToList();
                double meanAngle = twinned.Sum(c => c.Area) is var w && w > 0 ? twinned.Sum(c => c.TraceAngle * c.Area) / w : double.NaN;
                csv.Append(CultureInfo.InvariantCulture,
                    $"\"{label}\",{id},{contacts.Count},{twinned.Count},{contacts.Count(c => double.IsFinite(c.Overlap))},{Tessa.Geometry.BoundaryLamellae.PooledOverlap(contacts):R},{meanAngle:R},{contacts.Sum(c => c.Area):R},{contacts.Sum(c => c.Both):R},{ms:R},{uniform:R},{fluctuation:R}\n");
            }
            var t = all.Where(c => double.IsFinite(c.TraceAngle)).ToList();
            figure.Add((label, t.Select(c => c.TraceAngle).ToArray(), t.Select(c => c.Area).ToArray(),
                all.Where(c => double.IsFinite(c.Overlap)).Select(c => Math.Log2(Math.Max(c.Overlap, 1.0 / 16))).ToArray(),
                Tessa.Geometry.BoundaryLamellae.PooledOverlap(all)));
        }
        var csvPath = outPrefix + "-boundaries.csv";
        File.WriteAllText(csvPath, csv.ToString());
        if (!perContact) return [Figures.BoundaryLamellae(figure, outPrefix + "-boundaries.png"), csvPath];
        var contactPath = outPrefix + "-boundary-contacts.csv";
        File.WriteAllText(contactPath, contactCsv.ToString());
        return [Figures.BoundaryLamellae(figure, outPrefix + "-boundaries.png"), csvPath, contactPath];
    }

    // What random planar sections (EBSD-like maps) of each run show (Tessa.Runner.SectionStatistics):
    // <prefix>-sections-grains.csv (one row per grain section), -sections-lamellae.csv (one row
    // per lamella section) and -sections-summary.csv (one row per run: the trace statistics that
    // tell the lamella model options apart). The same planes for every run (--planes n, --seed s).
    // Section adjacency: -sections-boundaries.csv (one row per pair of touching section polygons),
    // -sections-traces.csv (per plane: twin traces meeting across grain boundaries, aligned within
    // --align-cutoff degrees, on segments at least --min-segment long) and -sections-chains.csv
    // (chains of twin traces connected across grain boundaries).
    private static List<string> Sections(string[] args, IReadOnlyDictionary<string, string?> flags, string outPrefix, StudyArgs? study)
    {
        var panels = study is not null
            ? study.Groups().Select(g => (g.Label, g.Group.Runs.Select(r => (r.Id, StudyRunner.RunDirectory(study.Plan.Definition, r))).ToList())).ToList()
            : ArgParser.GetAll(args, "--run").Select(path => (Path.GetFileName(Path.TrimEndingDirectorySeparator(path)),
                new List<(string, string)> { (Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), path) })).ToList();
        if (panels.Count == 0) throw new ArgumentException("Give --run <run dir>... or --study.");
        int planes = ArgParser.GetInt(flags, "--planes") ?? 20;
        int seed = ArgParser.GetInt(flags, "--seed") ?? 1;
        if (planes < 1) throw new ArgumentException("--planes: expected a whole number >= 1.");
        var options = new SectionStatistics.AdjacencyOptions();
        if (ArgParser.GetString(flags, "--align-cutoff") is { } cutoff)
            options = options with { AlignmentCutoffDegrees = double.Parse(cutoff, NumberStyles.Float, CultureInfo.InvariantCulture) };
        if (ArgParser.GetString(flags, "--min-segment") is { } minSegment)
            options = options with { MinSegmentLength = double.Parse(minSegment, NumberStyles.Float, CultureInfo.InvariantCulture) };
        var boundaryCsv = new System.Text.StringBuilder("panel,run,plane,cell_a,cell_b,subcell_a,subcell_b,kind,length,disorientation_deg,trace_angle_deg,on_edge\n");
        var traceCsv = new System.Text.StringBuilder(
            "panel,run,plane,align_cutoff_deg,min_segment,lamella_sections,meeting,meeting_aligned,contacts,aligned_contacts,chains,mean_chain_length,max_chain_length\n");
        var chainCsv = new System.Text.StringBuilder("panel,run,plane,aligned,length,grains,area,on_edge\n");
        var grainCsv = new System.Text.StringBuilder("panel,run,plane,cell,area,equivalent_diameter,twinned_fraction,lamellae,on_edge,ends_inside,ends_at_twin,traces_ending_inside,gap_cv,families\n");
        var lamellaCsv = new System.Text.StringBuilder("panel,run,plane,cell,area,apparent_thickness,true_thickness,inclination_deg,on_edge,family,ends_inside\n");
        var summaryCsv = new System.Text.StringBuilder("panel,run,grain_sections,twinned_sections,twinned_share,traces_per_twinned_section," +
            "traces_ending_inside,sections_with_internal_end,median_gap_cv,sections_with_gap_cv,count_size_slope,two_family_share\n");
        foreach (var (label, runs) in panels)
            foreach (var (id, dir) in runs)
            {
                var r = SectionStatistics.Compute(dir, planes, seed, options);
                foreach (var b in r.Boundaries)
                    boundaryCsv.Append(CultureInfo.InvariantCulture,
                        $"\"{label}\",{id},{b.Plane},{b.CellA},{b.CellB},{b.SubCellA + 1},{b.SubCellB + 1},{b.Kind},{b.Length:R},{b.Disorientation:R},{b.TraceAngle:R},{b.OnEdge}\n");
                foreach (var t in r.Traces)
                    traceCsv.Append(CultureInfo.InvariantCulture,
                        $"\"{label}\",{id},{t.Plane},{options.AlignmentCutoffDegrees:R},{options.MinSegmentLength:R},{t.LamellaSections},{t.Meeting},{t.MeetingAligned},{t.Contacts},{t.AlignedContacts},{t.Chains},{t.MeanChainLength:R},{t.MaxChainLength}\n");
                foreach (var c in r.Chains)
                    chainCsv.Append(CultureInfo.InvariantCulture,
                        $"\"{label}\",{id},{c.Plane},{c.Aligned},{c.Length},{c.Grains},{c.Area:R},{c.OnEdge}\n");
                foreach (var g in r.Grains)
                    grainCsv.Append(CultureInfo.InvariantCulture,
                        $"\"{label}\",{id},{g.Plane},{g.Cell},{g.Area:R},{g.EquivalentDiameter:R},{g.TwinnedFraction:R},{g.Lamellae},{g.OnEdge},")
                        .Append(CultureInfo.InvariantCulture, $"{g.EndsInside},{g.EndsAtTwin},{g.TracesEndingInside},{g.GapCv:R},{g.Families}\n");
                foreach (var l in r.Lamellae)
                    lamellaCsv.Append(CultureInfo.InvariantCulture,
                        $"\"{label}\",{id},{l.Plane},{l.Cell},{l.Area:R},{l.ApparentThickness:R},{l.TrueThickness:R},{l.Inclination:R},{l.OnEdge},{l.Family},{l.EndsInside}\n");
                var s = SectionStatistics.Summarize(r);
                summaryCsv.Append(CultureInfo.InvariantCulture,
                    $"\"{label}\",{id},{s.GrainSections},{s.TwinnedSections},{s.TwinnedShare:R},{s.TracesPerTwinnedSection:R},")
                    .Append(CultureInfo.InvariantCulture,
                        $"{s.TracesEndingInside:R},{s.SectionsWithInternalEnd:R},{s.MedianGapCv:R},{s.SectionsWithGapCv},{s.CountSizeSlope:R},{s.TwoFamilyShare:R}\n");
            }
        var grainPath = outPrefix + "-sections-grains.csv";
        var lamellaPath = outPrefix + "-sections-lamellae.csv";
        var summaryPath = outPrefix + "-sections-summary.csv";
        File.WriteAllText(grainPath, grainCsv.ToString());
        File.WriteAllText(lamellaPath, lamellaCsv.ToString());
        File.WriteAllText(summaryPath, summaryCsv.ToString());
        var boundaryPath = outPrefix + "-sections-boundaries.csv";
        var tracePath = outPrefix + "-sections-traces.csv";
        var chainPath = outPrefix + "-sections-chains.csv";
        File.WriteAllText(boundaryPath, boundaryCsv.ToString());
        File.WriteAllText(tracePath, traceCsv.ToString());
        File.WriteAllText(chainPath, chainCsv.ToString());
        return [grainPath, lamellaPath, summaryPath, boundaryPath, tracePath, chainPath];
    }

    // TSED-lin (Tessa.Runner.LinearTsed) of each run next to its boundary mismatch:
    // <prefix>-tsed-lin.csv, one row per run. --laminate-voxels: exact laminates in the voxels
    // that lamella interfaces cut. --grains: also <prefix>-tsed-lin-grains.csv, one row per grain
    // (its energy and attributes, LinearTsed.Grain).
    private static List<string> TsedLin(string[] args, IReadOnlyDictionary<string, string?> flags, string outPrefix, StudyArgs? study)
    {
        var panels = study is not null
            ? study.Groups().Select(g => (g.Label, g.Group.Runs.Select(r => (r.Id, StudyRunner.RunDirectory(study.Plan.Definition, r))).ToList())).ToList()
            : ArgParser.GetAll(args, "--run").Select(path => (Path.GetFileName(Path.TrimEndingDirectorySeparator(path)),
                new List<(string, string)> { (Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), path) })).ToList();
        if (panels.Count == 0) throw new ArgumentException("Give --run <run dir>... or --study.");
        var options = new LinearTsed.Options();
        if (ArgParser.GetString(flags, "--grid") is { } grid)
            options = options with { Grid = int.Parse(grid, CultureInfo.InvariantCulture) };
        foreach (var (flag, apply) in new (string, Func<LinearTsed.Options, double, LinearTsed.Options>)[]
                 {
                     ("--c11", (o, v) => o with { C11 = v }), ("--c12", (o, v) => o with { C12 = v }), ("--c44", (o, v) => o with { C44 = v }),
                 })
            if (ArgParser.GetString(flags, flag) is { } value)
                options = apply(options, double.Parse(value, CultureInfo.InvariantCulture));
        options = options with { LaminateVoxels = ArgParser.HasFlag(flags, "--laminate-voxels"), RotatedScheme = ArgParser.HasFlag(flags, "--rotated") };
        bool perGrain = ArgParser.HasFlag(flags, "--grains");
        int blocks = ArgParser.GetInt(flags, "--blocks") ?? 0;
        if (blocks > 0) options = options with { KeepFields = true };
        var blockCsv = new System.Text.StringBuilder("panel,run,i,j,k,boundary,energy,lamella_share\n");
        var grainCsv = new System.Text.StringBuilder(
            "panel,run,cell,inner,in_cube,in_core,volume,voxel_volume,target_fraction,lamella_share,lamellae,propensity,energy,matrix_energy,lamella_energy,max_energy,neighbours,boundary_area,termination_share,meeting_share,mismatch_mean_square,mean_disorientation,max_disorientation\n");

        var csv = new System.Text.StringBuilder(
            "panel,run,grid,iterations,converged,lamella_fraction,tsed_lin,tsed_lin_lamella,tsed_lin_matrix,core_tsed_lin,core_tsed_lin_lamella,core_tsed_lin_matrix,mismatch_mean_square,mismatch_uniform,mismatch_fluctuation,proxy_uniform,proxy_fluctuation,proxy_uniform_size,proxy_fluctuation_thickness\n");
        foreach (var (label, runs) in panels)
            foreach (var (id, dir) in runs)
            {
                LinearTsed.Result r;
                if (perGrain)
                {
                    (r, var grains) = LinearTsed.ComputeGrains(dir, options);
                    foreach (var g in grains)
                        grainCsv.Append(CultureInfo.InvariantCulture,
                            $"\"{label}\",{id},{g.Cell},{g.Inner},{g.InCube},{g.InCore},{g.Volume:R},{g.VoxelVolume:R},{g.TargetFraction:R},{g.LamellaShare:R},{g.Lamellae},{g.Propensity:R},{g.Energy:R},{g.MatrixEnergy:R},{g.LamellaEnergy:R},{g.MaxEnergy:R},{g.Neighbours},{g.BoundaryArea:R},{g.TerminationShare:R},{g.MeetingShare:R},{g.MismatchMeanSquare:R},{g.MeanDisorientation:R},{g.MaxDisorientation:R}\n");
                }
                else r = LinearTsed.Compute(dir, options);
                if (blocks > 0)
                    foreach (var b in LinearTsed.Blocks(r, blocks))
                        blockCsv.Append(CultureInfo.InvariantCulture, $"\"{label}\",{id},{b.I},{b.J},{b.K},{b.Boundary},{b.Energy:R},{b.LamellaShare:R}\n");
                var (_, mismatches) = Pipeline.BoundaryAnalysis(dir);
                var (ms, uniform, fluctuation) = Tessa.Geometry.BoundaryMismatch.Pooled(mismatches);
                var p = Pipeline.MismatchParts(dir);
                csv.Append(CultureInfo.InvariantCulture,
                    $"\"{label}\",{id},{r.Grid},{r.Iterations},{r.Converged},{r.LamellaFraction:R},{r.Total:R},{r.Lamella:R},{r.Matrix:R},{r.CoreTotal:R},{r.CoreLamella:R},{r.CoreMatrix:R},{ms:R},{uniform:R},{fluctuation:R},{p.Uniform:R},{p.Fluctuation:R},{p.UniformTimesSize:R},{p.FluctuationTimesThickness:R}\n");
            }
        var csvPath = outPrefix + "-tsed-lin.csv";
        File.WriteAllText(csvPath, csv.ToString());
        var written = new List<string> { csvPath };
        if (perGrain)
        {
            written.Add(outPrefix + "-tsed-lin-grains.csv");
            File.WriteAllText(written[^1], grainCsv.ToString());
        }
        if (blocks > 0)
        {
            written.Add(outPrefix + "-tsed-lin-blocks.csv");
            File.WriteAllText(written[^1], blockCsv.ToString());
        }
        return written;
    }

    // Tests of independent and conditionally independent marking (Pawlas, Karafiátová & Heller
    // 2020; MarkingTests) of each run's inner grains: <prefix>-marking-tests.csv, one row per
    // run, number of volume groups k (--groups 1,10,…; 1 = independent marking) and weight;
    // <prefix>-marking-tests.png, F̄ against its global envelope for the first run of each panel.
    private static List<string> MarkingTestsFigure(string[] args, IReadOnlyDictionary<string, string?> flags, string outPrefix, StudyArgs? study)
    {
        int permutations = ArgParser.GetInt(flags, "--permutations") ?? 1999;
        int seed = ArgParser.GetInt(flags, "--seed") ?? 1;
        var groups = (ArgParser.GetString(flags, "--groups") ?? "1").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(g => int.Parse(g, CultureInfo.InvariantCulture)).ToArray();
        var panels = study is not null
            ? study.Groups().Select(g => (g.Label, g.Group.Runs.Select(r => (r.Id, StudyRunner.RunDirectory(study.Plan.Definition, r))).ToList())).ToList()
            : ArgParser.GetAll(args, "--run").Select(path => (Path.GetFileName(Path.TrimEndingDirectorySeparator(path)),
                new List<(string, string)> { (Path.GetFileName(Path.TrimEndingDirectorySeparator(path)), path) })).ToList();
        if (panels.Count == 0) throw new ArgumentException("Give --run <run dir>... or --study.");

        var csv = new System.Text.StringBuilder(
            "panel,run,cells,pairs,groups,weight,mean_disorientation_deg,null_mean,null_sd,p_avg,p_erl,permutations\n");
        // The figure: the first run of each panel, binary weights, independent marking (k = 1),
        // as in the paper's Fig. 8.
        var envelopes = new List<(string, double[], double[], double[], double[], double[], double, double, int)>();
        foreach (var (label, runs) in panels)
            foreach (var (id, dir) in runs)
            {
                var (orientations, volumes, pairs) = Pipeline.MarkedTessellation(dir);
                foreach (int k in groups)
                    foreach (var r in MarkingTests.Run(orientations, volumes, pairs, permutations, seed, k))
                    {
                        csv.Append(CultureInfo.InvariantCulture,
                            $"\"{label}\",{id},{orientations.Count},{pairs.Count},{k},{WeightName(r.Weight)},{r.MeanDisorientation:R},{r.NullMean:R},{r.NullSd:R},{r.AvgPValue:R},{r.ErlPValue:R},{permutations}\n");
                        if (k == groups[0] && r.Weight == MarkingTests.Weight.Binary && id == runs[0].Item1)
                            envelopes.Add((study is null ? label : $"{label} ({id})", MarkingTests.Grid, r.Distribution, r.NullDistribution,
                                r.EnvelopeLower, r.EnvelopeUpper, r.AvgPValue, r.ErlPValue, permutations));
                    }
            }
        var csvPath = outPrefix + "-marking-tests.csv";
        File.WriteAllText(csvPath, csv.ToString());
        return [Figures.MarkingEnvelopes(envelopes, outPrefix + "-marking-tests.png"), csvPath];

        static string WeightName(MarkingTests.Weight w) => w switch
        {
            MarkingTests.Weight.Binary => "b",
            MarkingTests.Weight.VolumeRatio => "v",
            _ => "a",
        };
    }

    private static List<string> Grains(IReadOnlyDictionary<string, string?> flags, string outPrefix)
    {
        var tessellation = ArgParser.GetString(flags, "--tessellation") ?? throw new ArgumentException("--tessellation is required.");
        var innerPath = ArgParser.GetString(flags, "--inner-cells") ?? throw new ArgumentException("--inner-cells is required.");
        var inner = Pipeline.ReadInnerCells(innerPath).Order().ToList(); // 0-based
        var written = new List<string>();

        if (ArgParser.GetString(flags, "--neighbors") is { } neighborsPath)
        {
            var m = OrientationSampling.ReadNeighborMatrix(neighborsPath);
            var counts = inner.Select(i => inner.Sum(j => m[i, j])).ToList();
            written.Add(Figures.NeighborCounts(counts, outPrefix + "-neighbors.png"));
        }

        var volumes = ArgParser.GetString(flags, "--volumes") is { } stcell
            ? ReadStcell(stcell, inner)
            : ExactVolumes(tessellation, inner);
        written.Add(Figures.GrainVolumes(volumes, outPrefix + "-volumes.png"));
        return written;
    }

    // Exact voro++ cell volumes (inner grains do not touch the domain, so they equal the
    // volumes Neper reports for the clipped tessellation).
    private static List<double> ExactVolumes(string tessellation, IReadOnlyList<int> inner)
    {
        var (generators, radii) = Pipeline.ReadTessellation(tessellation);
        var anyDirection = generators.Select(_ => (IReadOnlyList<double>)AlongZ).ToList();
        var result = FeretGeometry.ComputeClippedToUnitCube(generators, radii, anyDirection);
        return inner.Select(i => result.CellVolumes[i]).ToList();
    }

    // Neper -statcell vol output: "id volume" per line (model.py's tessellation.stcell).
    private static List<double> ReadStcell(string path, IReadOnlyList<int> inner)
    {
        var volumes = File.ReadLines(path)
            .Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length == 2)
            .ToDictionary(p => int.Parse(p[0], CultureInfo.InvariantCulture) - 1,
                          p => double.Parse(p[1], CultureInfo.InvariantCulture));
        return inner.Where(volumes.ContainsKey).Select(i => volumes[i]).ToList();
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: tessa plot <figure> --out <path prefix> [options]");
        Console.WriteLine();
        Console.WriteLine("Figures:");
        Console.WriteLine("  distributions --run [label=]<run> ...   Propensity and volume-fraction histograms per run.");
        Console.WriteLine("  lamellae --run <run>                    Density of lamella positions and semi-widths.");
        Console.WriteLine("  lamella-counts --study <s> --x <key> [--k-max <n>]");
        Console.WriteLine("                                          Share of inner grains with 1, 2, … lamellae against a");
        Console.WriteLine("                                          grid key, mean and 95% CI over the realizations.");
        Console.WriteLine("  disorientations --run <run>... [--permutations <n>] [--seed <n>]");
        Console.WriteLine("                                          Neighbour disorientations vs random pairs and Mackenzie;");
        Console.WriteLine("                                          random-labelling tests per run (orientation-tests.csv).");
        Console.WriteLine("  boundaries --run <run>...               Lamellae across grain boundaries (exact geometry): trace");
        Console.WriteLine("                                          angles and overlap on shared faces; boundaries.csv per run;");
        Console.WriteLine("                                          --contacts: one row per contact (boundary-contacts.csv).");
        Console.WriteLine("  tsed-lin --run <run>... [--grid <n>] [--laminate-voxels] [--rotated] [--grains] [--blocks <k>] [--c11 --c12 --c44 <GPa>]");
        Console.WriteLine("                                          Linear-elastic energy (FFT); laminate voxels where lamella");
        Console.WriteLine("                                          interfaces cut a voxel; --grains: a per-grain table;");
        Console.WriteLine("                                          --blocks k: means over k³ sub-cubes (grid a multiple of k);");
        Console.WriteLine("                                          --rotated: Willot's rotated-scheme Green operator.");
        Console.WriteLine("  sections --run <run>... [--planes <n>] [--seed <s>] [--align-cutoff <deg>] [--min-segment <l>]");
        Console.WriteLine("                                          What random planar sections (EBSD-like maps) show: grain");
        Console.WriteLine("                                          sections, apparent lamella thicknesses, trace statistics");
        Console.WriteLine("                                          per run, touching sections (boundaries), twin traces");
        Console.WriteLine("                                          meeting across grain boundaries and their chains (aligned:");
        Console.WriteLine("                                          angle < cutoff, default 10°; segments shorter than");
        Console.WriteLine("                                          --min-segment, default 0.001, don't count).");
        Console.WriteLine("  grains --tessellation <t> --inner-cells <f> [--neighbors <M>] [--volumes <stcell>]");
        Console.WriteLine("                                          Neighbour counts and volumes of the inner grains.");
        Console.WriteLine();
        Console.WriteLine("  --scale <s>             PNG pixel scale, e.g. 2 for slides or print (default 1; same layout).");
        Console.WriteLine();
        Console.WriteLine("From a study (instead of --run): --study <study.json | dir>");
        Console.WriteLine("  --where <key>=<value>   keep runs with this grid value (repeatable; keys or eps, zeta1, lmax, …)");
        Console.WriteLine("  --by <key>              one panel per value of this key (repeatable)");
        Console.WriteLine("  --labels a,b,…          panel titles instead of key = value");
        Console.WriteLine("Finished runs only; each panel pools its realizations. Writes <out>-<figure>-provenance.json with the");
        Console.WriteLine("study manifest's and every run's run.json and results.json SHA-256.");
    }
}
