using Tessa.Geometry;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Tessa.Config;
using Tessa.Crystallography;
using Tessa.Infra;
using Tessa.Neper;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.Runner;

public sealed record PipelineRequest
{
    public required AppConfig Config { get; init; }
    public required RunWorkspace Workspace { get; init; }
    public required int Seed { get; init; }
    public ILogger Logger { get; init; } = NullLogger.Instance;

    // Run Neper for the two-scale tessellation. When false, only its input files are
    // written (artifacts/neper/), e.g. to run Neper elsewhere.
    public bool RunNeper { get; init; } = true;

    // Defaults to the Neper executable found on PATH or via TESSA_NEPER.
    public INeperRunner? Neper { get; init; }
}

// The grain data a run starts from.
internal sealed record SimulationInputs(
    List<double[]> Generators,
    List<double> Radii,
    HashSet<int> InnerCells,
    List<IReadOnlyList<double>> Orientations);

public static class Pipeline
{
    // Number of volume-function samples per cell the reference model uses. voro++ produces
    // FeretGeometry.DefaultSamples + 1 = 101 values (k = 0..100); like the original code
    // (FERET_PARTITION_NUMBER), the model keeps the first 100, so a cell's "volume" is the
    // sample at k = 99. ModelOptions.ExactCellVolume uses all 101 and the exact volume.
    private const int FeretPartitionNumber = 100;

    private static readonly JsonSerializerOptions IndentedJson = new() { WriteIndented = true };

    public static RunResult Run(
        PipelineRequest request,
        IProgress<PipelineProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        var config = request.Config;
        var workspace = request.Workspace;
        var logger = request.Logger;
        var started = DateTimeOffset.UtcNow;
        var clock = Stopwatch.StartNew();
        var manifest = new RunManifest
        {
            Config = config,
            Workspace = workspace,
            Seed = request.Seed,
            StartedUtc = started,
        };

        RunnerLog.PipelineStarting(logger);
        var stageClock = new Stopwatch();
        var currentStage = PipelineStage.ReadingInputs;
        void BeginStage(PipelineStage stage, string message, int total = 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (stageClock.IsRunning)
                manifest.RecordStage(currentStage, stageClock.Elapsed);
            currentStage = stage;
            stageClock.Restart();
            RunnerLog.StageStarted(logger, (int)stage + 1, PipelineProgress.StageCount, message);
            progress?.Report(new PipelineProgress(stage, message, 0, total));
        }

        var dataDir = Path.Combine(workspace.ArtifactsDir, "data");
        Directory.CreateDirectory(dataDir);

        BeginStage(PipelineStage.ReadingInputs, "Reading tessellation and orientations");
        var inputs = ReadInputs(config);

        BeginStage(PipelineStage.TwinningAnalysis, "Twinning analysis of every grain");
        var twinning = AnalyzeTwinning(config, inputs, msg => RunnerLog.Stage(logger, msg));
        WriteIndexedRows(Path.Combine(dataDir, "normals"), twinning.Normals);
        WriteIndexedRows(Path.Combine(dataDir, "volume_fractions"), Column(twinning.VolumeFractions));
        WriteIndexedRows(Path.Combine(dataDir, "propensities"), Column(twinning.Propensities));

        BeginStage(PipelineStage.FeretGeometry, "Feret intervals and volume functions (voro++)");
        var feret = ComputeGeometry(config, inputs, twinning);
        Func<double, string> format = config.Model.FullPrecisionGeometry ? FeretText.RoundTrip : LegacyText.Format;
        Filesystem.WriteText(Path.Combine(dataDir, "feret"), FeretText.FormatIntervals(feret, format));
        Filesystem.WriteText(Path.Combine(dataDir, "volume_function"), FeretText.FormatVolumeFunctions(feret, format));
        var cells = BuildCells(config, inputs, twinning, feret);

        BeginStage(PipelineStage.PlacingLamellae, "Placing lamellae", cells.Count);
        var solver = SolverFactory.Build(config.SolverBackend);
        var solverSettings = new SolverSettings(config.MaxLamellaePerCell, config.Model.PlacementRules, config.Model.RandomStreams);
        var solverResult = solver.Solve(new SolverRequest
        {
            Cells = cells,
            Settings = solverSettings,
            Rng = new Xoshiro256StarStar(request.Seed),
            Progress = progress is null ? null : new SyncProgress<int>(done => progress.Report(
                new PipelineProgress(PipelineStage.PlacingLamellae, "Placing lamellae", done, cells.Count))),
            CancellationToken = cancellationToken,
        });
        if (config.Model.MismatchSearchSweeps > 0)
        {
            var polyhedra = CellPolyhedra.Compute(inputs.Generators, inputs.Radii);
            var cubeFaces = config.Model.MismatchCubeFaces;
            var constraint = MismatchSearch.CubeConstraint(inputs, twinning, cells, cubeFaces, polyhedra);
            var search = MismatchSearch.Run(
                cells, MismatchSearch.Energy(inputs, twinning, polyhedra, config.Model.MismatchFluctuationScale, cubeFaces), solver.Placement(cells, solverSettings),
                config.Model.MismatchSearchSweeps, request.Seed,
                progress is null ? null : new SyncProgress<(int Done, int Total)>(p => progress.Report(
                    new PipelineProgress(PipelineStage.PlacingLamellae, "Lowering the boundary mismatch", p.Done, p.Total))),
                constraint, cancellationToken);
            manifest.MismatchSearch = search.ToJson();
            RunnerLog.MismatchSearched(logger, search.InitialMismatch, search.FinalMismatch, search.Accepted, search.Moves);
        }
        if (config.Model.NeighbourCoupling != NeighbourCouplingKind.None)
        {
            var kind = config.Model.NeighbourCoupling;
            int ranks = NeighbourCoupling.ChoosesVariants(kind) ? NeighbourCoupling.VariantCount : 1;
            var byRank = new List<TwinningParameters> { twinning };
            var cellsByRank = new List<List<Cell>> { cells };
            for (int k = 1; k < ranks; k++)
            {
                byRank.Add(AnalyzeTwinning(config, inputs, variantRank: k));
                cellsByRank.Add(BuildCells(config, inputs, byRank[k], ComputeGeometry(config, inputs, byRank[k])));
            }
            var candidates = new NeighbourCoupling.Candidates(byRank, cellsByRank,
                cellsByRank.Select(c => solver.Placement(c, solverSettings)).ToList());
            var coupled = NeighbourCoupling.Run(kind, config.Model.NeighbourCouplingStrength, config.Model.NeighbourCouplingSweeps,
                request.Seed, inputs, candidates, CellPolyhedra.Compute(inputs.Generators, inputs.Radii),
                progress is null ? null : new SyncProgress<(int Done, int Total)>(p => progress.Report(
                    new PipelineProgress(PipelineStage.PlacingLamellae, "Sampling neighbour-aware lamellae", p.Done, p.Total))),
                cancellationToken);
            manifest.NeighbourCoupling = coupled.ToJson();
            if (NeighbourCoupling.ChoosesVariants(kind))
            {
                // Each grain on its chosen variant: the twinning analysis, cells and data files.
                twinning = NeighbourCoupling.Compose(byRank, coupled.Variants);
                cells = Enumerable.Range(0, cells.Count).Select(i => cellsByRank[coupled.Variants[i]][i]).ToList();
                WriteIndexedRows(Path.Combine(dataDir, "normals"), twinning.Normals);
                WriteIndexedRows(Path.Combine(dataDir, "volume_fractions"), Column(twinning.VolumeFractions));
                WriteIndexedRows(Path.Combine(dataDir, "propensities"), Column(twinning.Propensities));
                feret = ComputeGeometry(config, inputs, twinning);
                Filesystem.WriteText(Path.Combine(dataDir, "feret"), FeretText.FormatIntervals(feret, format));
                Filesystem.WriteText(Path.Combine(dataDir, "volume_function"), FeretText.FormatVolumeFunctions(feret, format));
                Filesystem.WriteText(Path.Combine(dataDir, VariantRanksFile), string.Join("\n", coupled.Variants) + "\n");
            }
        }
        var backendName = ConfigLoader.SolverBackendToString(solverResult.Backend);
        RunnerLog.SolverSelected(logger, backendName);

        BeginStage(PipelineStage.WritingResults, "Writing results.json");
        var resultsPath = Filesystem.WriteText(
            Path.Combine(workspace.ArtifactsDir, "results.json"),
            JsonSerializer.Serialize(CellsToSerializable(cells), IndentedJson) + "\n");

        BeginStage(PipelineStage.ExactGeometry, "Exact nested geometry");
        var neperDir = Path.Combine(workspace.ArtifactsDir, "neper");
        // The Neper inputs are written for the Neper that runs them (Neper 7 reads seed
        // weights as w = r²); with Neper not run, for Neper ≤ 6 as the original code did.
        // Neper failures surface as exceptions — no silent fallback. A missing Neper is reported
        // at the Neper stage, so the exact geometry (which doesn't need it) is still written.
        INeperRunner? neper = null;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? neperMissing = null;
        if (request.RunNeper)
        {
            try { neper = request.Neper ?? NeperProcessRunner.Create(); }
            catch (FileNotFoundException ex) { neperMissing = System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex); }
        }
        var neperSyntax = TwoScaleExport.SyntaxFor(neper);
        if (neper is not null && neper.Version is null)
            RunnerLog.NeperVersionUnknown(logger);
        manifest.Neper = NeperJson(neper, neperSyntax);
        var layout = ExportTwoScale(config, inputs, twinning, cells, neperDir, format, neperSyntax);
        var fractionRows = FractionCheck.Compute(inputs, twinning, cells, layout, config.Model.ConsistentNeperExport);
        var fractionPath = FractionCheck.Write(Path.Combine(workspace.ArtifactsDir, FractionCheck.FileName), fractionRows);
        manifest.FractionCheck = FractionCheck.Summary(fractionRows);
        var geometry = GeometryStage.Build(inputs, twinning, layout);
        manifest.Geometry = GeometryStage.Write(geometry, workspace.ArtifactsDir);
        var geometryDir = Path.Combine(workspace.ArtifactsDir, GeometryStage.DirectoryName);

        BeginStage(PipelineStage.TwoScaleTessellation, "Two-scale Neper tessellation");
        string? smallTess = null, twoScaleTess = null;
        neperMissing?.Throw();
        if (neper is not null)
        {
            var (small, twoScale) = TwoScaleExport.RunNeper(neper, layout, neperDir, config.Model.NeperRegularization);
            smallTess = TessellationIo.CopyArtifact(small, Path.Combine(workspace.ArtifactsDir, TwoScaleExport.SmallTess));
            twoScaleTess = TessellationIo.CopyArtifact(twoScale, Path.Combine(workspace.ArtifactsDir, TwoScaleExport.TwoScaleTess));
        }
        manifest.RecordStage(currentStage, stageClock.Elapsed);

        clock.Stop();
        var manifestPath = manifest.Write(solverResult, cells, new Dictionary<string, string>
        {
            ["results"] = resultsPath,
            ["fraction_check"] = fractionPath,
            ["geometry"] = geometryDir,
            ["small_tess"] = smallTess ?? "",
            ["two_scale_tess"] = twoScaleTess ?? "",
            ["neper_inputs"] = neperDir,
            ["data"] = dataDir,
            ["log"] = workspace.LogFile,
        }, clock.Elapsed);
        RunnerLog.ManifestWritten(logger, manifestPath);

        return new RunResult
        {
            Workspace = workspace,
            Seed = request.Seed,
            Solver = solverResult,
            ResultsFile = resultsPath,
            ManifestFile = manifestPath,
            SmallTess = smallTess,
            TwoScaleTess = twoScaleTess,
            TwoScaleGrains = layout.Cells.Count,
            CellCount = cells.Count,
            LamellaCount = cells.Sum(c => c.NumberOfLamellae()),
            Duration = clock.Elapsed,
        };
    }

    // ── Stages (internal so tests can run the model without the I/O around it) ─────

    internal static SimulationInputs ReadInputs(AppConfig config)
    {
        var (generators, radii) = ReadTessellation(config.TessellationPath);
        var innerCells = ReadInnerCells(config.InnerCellsPath);
        var orientations = ReadOrientation(config.OrientationSamplePath);

        if (orientations.Count < generators.Count)
            throw new InvalidOperationException(
                $"Orientation sample has fewer rows ({orientations.Count}) than tessellation cells ({generators.Count})");

        return new SimulationInputs(generators, radii, innerCells, orientations);
    }

    // variantRank 0: each grain twins on the variant with the largest Schmid factor (the
    // paper); k: on its (k + 1)-th best (NeighbourCoupling's variant choice).
    internal static TwinningParameters AnalyzeTwinning(
        AppConfig config, SimulationInputs inputs, Action<string>? log = null, int variantRank = 0) =>
        TwinningService.GenerateTwinParameters(
            config.MacroscopicStrain,
            inputs.Orientations,
            config.Strain,
            log,
            canonicalNormalSign: config.Model.CanonicalNormalSign,
            symmetryOrder: config.Model.TwinVariantOrder == TwinVariantOrder.Lamella22
                ? SymmetryOrder.Crystals
                : SymmetryOrder.Cif,
            variantRank: variantRank);

    // Feret intervals and volume functions along each grain's twinning normal (voro++).
    // The reference model uses them rounded to 6 significant digits, as written by the
    // former Feret tool (ModelOptions.FullPrecisionGeometry keeps full precision).
    internal static FeretResult ComputeGeometry(
        AppConfig config, SimulationInputs inputs, TwinningParameters twinning)
    {
        var feret = FeretGeometry.Compute(inputs.Generators, inputs.Radii, twinning.Normals);
        return config.Model.FullPrecisionGeometry ? feret : feret.RoundedToLegacyPrecision();
    }

    // prepare_for_neper(): clips every grain's Feret interval to the unit cube (voro++ with
    // wall planes), maps its lamellae into it and writes the Neper input files. The clipped
    // intervals are rounded like the other Feret values unless full precision is requested.
    internal static TwoScaleLayout ExportTwoScale(
        AppConfig config, SimulationInputs inputs, TwinningParameters twinning,
        IReadOnlyList<Cell> cells, string neperDir, Func<double, string> format,
        NeperSyntax syntax = NeperSyntax.Legacy)
    {
        var (layout, clipped) = TwoScaleLayoutOf(config, inputs, twinning, cells);
        Filesystem.WriteText(Path.Combine(neperDir, "feret_small"), FeretText.FormatIntervals(clipped, format));
        TwoScaleExport.WriteInputs(layout, neperDir, config.Model.ConsistentNeperExport, syntax);
        return layout;
    }

    // run.json "neper": whether Neper ran, its version and the syntax of the input files.
    private static JsonObject NeperJson(INeperRunner? neper, NeperSyntax syntax) => new()
    {
        ["ran"] = neper is not null,
        ["version"] = neper?.Version?.Text,
        ["input_syntax"] = syntax == NeperSyntax.Neper7 ? "neper7" : "legacy",
    };

    internal static (TwoScaleLayout Layout, FeretResult Clipped) TwoScaleLayoutOf(
        AppConfig config, SimulationInputs inputs, TwinningParameters twinning, IReadOnlyList<Cell> cells)
    {
        var clipped = FeretGeometry.ComputeClippedToUnitCube(inputs.Generators, inputs.Radii, twinning.Normals);
        if (!config.Model.FullPrecisionGeometry)
            clipped = clipped.RoundedToLegacyPrecision();
        return (TwoScaleExport.Layout(cells, clipped.A, clipped.B), clipped);
    }

    // Rebuilds the exact nested geometry of a finished run (<run>/artifacts/geometry), e.g.
    // one made before Tessa computed it. The deterministic steps are redone from the config
    // recorded in run.json and the lamellae are taken from results.json; every grain's Feret
    // interval must come out as recorded, otherwise the run was made with another model and
    // can't be rebuilt faithfully. Returns the geometry summary.
    public static JsonObject RebuildGeometry(string runDirectory) =>
        GeometryStage.Write(LoadGeometry(runDirectory), Path.Combine(runDirectory, "artifacts"));

    // How the lamellae of neighbouring grains meet (BoundaryLamellae) and how incompatible
    // their eigenstrains are on the boundaries (BoundaryMismatch), from one rebuild of the run's
    // exact geometry.
    public static (IReadOnlyList<BoundaryLamellae.Contact> Contacts, IReadOnlyList<BoundaryMismatch.Contact> Mismatches)
        BoundaryAnalysis(string runDirectory)
    {
        var (result, twinning) = LoadGeometryAndTwinning(runDirectory);
        return (BoundaryLamellae.Compute(result.Geometry), Mismatches(result.Geometry, twinning));
    }

    // The lamella contacts of a finished run with each pair's cubic disorientation (degrees).
    public static IReadOnlyList<(BoundaryLamellae.Contact Contact, double Disorientation)> ContactsWithDisorientation(string runDirectory)
    {
        var (config, inputs, twinning, cells) = LoadRun(runDirectory);
        var (layout, _) = TwoScaleLayoutOf(config, inputs, twinning, cells);
        var geometry = GeometryStage.Build(inputs, twinning, layout).Geometry;
        var matrices = inputs.Orientations.Select(CubicDisorientation.Matrix).ToArray();
        return BoundaryLamellae.Compute(geometry)
            .Select(c => (c, CubicDisorientation.Angle(matrices[c.CellA], matrices[c.CellB]) * 180 / Math.PI))
            .ToList();
    }

    // The boundary mismatch of a finished run split into the proxy terms of MismatchEnergy.Parts.
    public static MismatchEnergy.Parts MismatchParts(string runDirectory)
    {
        var (_, inputs, twinning, cells) = LoadRun(runDirectory);
        return MismatchSearch.Energy(inputs, twinning).Components(cells.Select(c => MismatchSearch.Slabs(c.Lamellae)).ToList());
    }

    internal static IReadOnlyList<BoundaryMismatch.Contact> Mismatches(NestedGeometry geometry, TwinningParameters twinning) =>
        BoundaryMismatch.Compute(geometry, cell => BoundaryMismatch.Sym3.From(twinning.LamellaEigenstrains[cell]));

    // The exact nested geometry of a finished run, rebuilt as RebuildGeometry describes.
    internal static GeometryStage.Result LoadGeometry(string runDirectory) => LoadGeometryAndTwinning(runDirectory).Geometry;

    internal static (GeometryStage.Result Geometry, TwinningParameters Twinning) LoadGeometryAndTwinning(string runDirectory)
    {
        var (config, inputs, twinning, cells) = LoadRun(runDirectory);
        var (layout, _) = TwoScaleLayoutOf(config, inputs, twinning, cells);
        return (GeometryStage.Build(inputs, twinning, layout), twinning);
    }

    // A finished run's inputs, twinning analysis and cells with their lamellae (results.json),
    // the deterministic steps redone from run.json's config.
    internal static (AppConfig Config, SimulationInputs Inputs, TwinningParameters Twinning, List<Cell> Cells) LoadRun(string runDirectory)
    {
        var resultsPath = Path.Combine(runDirectory, "artifacts", "results.json");
        var config = RunConfig(runDirectory);
        var inputs = ReadInputs(config);
        var twinning = RunTwinning(runDirectory, config, inputs);
        var cells = BuildCells(config, inputs, twinning, ComputeGeometry(config, inputs, twinning));

        var stored = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(resultsPath))!.AsArray();
        if (stored.Count != cells.Count)
            throw new InvalidDataException($"{resultsPath} has {stored.Count} cells, the config gives {cells.Count}.");
        for (int i = 0; i < cells.Count; i++)
        {
            var entry = stored[i]!;
            var cell = cells[i];
            if (entry["cid"]!.GetValue<int>() != cell.Cid
                || entry["a"]!.GetValue<double>() != cell.A || entry["b"]!.GetValue<double>() != cell.B)
                throw new InvalidDataException(
                    $"Cell {cell.Cid}: the recomputed Feret interval differs from results.json; " +
                    "the run was made with another Tessa model or version.");
            cell.Lamellae = entry["lamellae"]!.AsArray()
                .Select(l => new Lamella(l!["center"]!.GetValue<double>(), l["width"]!.GetValue<double>(), l["volume"]!.GetValue<double>()))
                .ToList();
        }

        return (config, inputs, twinning, cells);
    }

    // A run's grains twin on variant rank 0 (the largest Schmid factor) unless the variant
    // coupling chose others (NeighbourCoupling), listed one per grain in data/variant_ranks.
    public const string VariantRanksFile = "variant_ranks";

    internal static TwinningParameters RunTwinning(string runDirectory, AppConfig config, SimulationInputs inputs)
    {
        var path = Path.Combine(runDirectory, "artifacts", "data", VariantRanksFile);
        if (!File.Exists(path)) return AnalyzeTwinning(config, inputs);
        var ranks = File.ReadAllLines(path).Where(l => l.Length > 0)
            .Select(l => int.Parse(l, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        var byRank = Enumerable.Range(0, ranks.Max() + 1).Select(k => AnalyzeTwinning(config, inputs, variantRank: k)).ToList();
        return NeighbourCoupling.Compose(byRank, ranks);
    }

    // The config recorded in a run's run.json.
    internal static AppConfig RunConfig(string runDirectory)
    {
        var manifestPath = Path.Combine(runDirectory, "run.json");
        var manifest = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(manifestPath))!;
        if (manifest["config"] is not JsonObject configJson)
            throw new InvalidDataException($"{manifestPath} has no config.");
        return ConfigLoader.LoadFromJson((JsonObject)configJson.DeepClone(), runDirectory);
    }

    // A run's inner grains as a marked tessellation for MarkingTests: their orientations
    // (sample → crystal matrices), exact volumes (clipped to the unit cube) and the pairs that
    // share a face, with the face's area; indices are positions among the inner grains.
    public static (IReadOnlyList<double[,]> Orientations, IReadOnlyList<double> Volumes, IReadOnlyList<MarkingTests.Pair> Pairs)
        MarkedTessellation(string runDirectory)
    {
        var inputs = ReadInputs(RunConfig(runDirectory));
        var inner = inputs.InnerCells.Order().ToArray();
        var position = new Dictionary<int, int>();
        for (int k = 0; k < inner.Length; k++) position[inner[k]] = k;

        var polyhedra = CellPolyhedra.Compute(inputs.Generators, inputs.Radii);
        var anyDirection = inputs.Generators.Select(_ => (IReadOnlyList<double>)[0.0, 0.0, 1.0]).ToList();
        var volumes = FeretGeometry.ComputeClippedToUnitCube(inputs.Generators, inputs.Radii, anyDirection).CellVolumes;
        var pairs = new List<MarkingTests.Pair>();
        foreach (int cell in inner)
        {
            var vertices = polyhedra.VerticesOf(cell);
            foreach (var (neighbor, local) in polyhedra.FacesOf(cell))
            {
                if (neighbor <= cell || !position.ContainsKey(neighbor)) continue;
                var polygon = new Vec3[local.Length];
                for (int k = 0; k < local.Length; k++)
                    polygon[k] = new Vec3(vertices[3 * local[k]], vertices[3 * local[k] + 1], vertices[3 * local[k] + 2]);
                pairs.Add(new MarkingTests.Pair(position[cell], position[neighbor], Vec3.Newell(polygon).Length / 2));
            }
        }
        return (inner.Select(c => CubicDisorientation.Matrix(inputs.Orientations[c])).ToList(),
            inner.Select(c => volumes[c]).ToList(), pairs);
    }

    // Twinning analysis, geometry and cell assembly — everything before the solver.
    internal static List<Cell> PrepareCells(AppConfig config, SimulationInputs inputs)
    {
        var twinning = AnalyzeTwinning(config, inputs);
        return BuildCells(config, inputs, twinning, ComputeGeometry(config, inputs, twinning));
    }

    // Mirrors initialize_cells() + twinning_threshold(): assembles cells from the
    // twinning parameters and Feret output, scaling the geometric constraints by
    // each cell's Feret interval length.
    internal static List<Cell> BuildCells(
        AppConfig config, SimulationInputs inputs, TwinningParameters twinning, FeretResult feret)
    {
        bool exactVolume = config.Model.ExactCellVolume;
        double widthExponent = config.Model.LamellaWidthExponent;
        double medianLength = widthExponent == 1 ? 1 : MedianInnerFeretLength(inputs, feret);
        var cells = new List<Cell>(inputs.Generators.Count);
        for (int index = 0; index < inputs.Generators.Count; index++)
        {
            var volumeFunction = feret.VolumeFunctions![index];
            var cell = new Cell(
                cid: index + 1,
                generator: inputs.Generators[index],
                radius: inputs.Radii[index],
                a: feret.A[index],
                b: feret.B[index],
                volumeFraction: twinning.VolumeFractions[index],
                twinningNormal: twinning.Normals[index],
                twinningPropensity: twinning.Propensities[index],
                volumeFunction: exactVolume ? volumeFunction : volumeFunction[..FeretPartitionNumber],
                twinningStrain: twinning.Strains[index].ToDictionary(kv => kv.Key, kv => kv.Value),
                volume: exactVolume ? feret.CellVolumes[index] : 0.0);

            double scale = Math.Abs(cell.B - cell.A);
            cell.MinDistanceFromEndpoints = scale * config.MinDistanceFromEndpoints;
            cell.MinDistanceAmongLamellae = scale * config.MinDistanceAmongLamellae;
            // Widths ∝ L^α (ModelOptions.LamellaWidthExponent); α = 1 leaves them ∝ L untouched.
            double widthScale = widthExponent == 1 ? scale : scale * Math.Pow(scale / medianLength, widthExponent - 1);
            cell.MinLamellaWidth = widthScale * config.MinLamellaWidth;
            cell.MaxLamellaWidth = widthScale * config.MaxLamellaWidth;
            cell.GrowthRates = config.GrowthRates.ToList();
            cell.Orientation = inputs.Orientations[index];
            cell.LamellaOrientation = twinning.LamellaOrientations[index];
            cell.IsInner = inputs.InnerCells.Contains(index);
            cells.Add(cell);
        }

        ComputeTwinningThresholds(cells, config.CriticalPropensitySmallestCell, config.CriticalPropensityLargestCell);
        return cells;
    }

    // The median Feret length |B − A| of the inner grains (all grains if none is inner).
    internal static double MedianInnerFeretLength(SimulationInputs inputs, FeretResult feret)
    {
        var lengths = Enumerable.Range(0, inputs.Generators.Count)
            .Where(i => inputs.InnerCells.Count == 0 || inputs.InnerCells.Contains(i))
            .Select(i => Math.Abs(feret.B[i] - feret.A[i]))
            .Order()
            .ToList();
        int n = lengths.Count;
        return n % 2 == 1 ? lengths[n / 2] : (lengths[n / 2 - 1] + lengths[n / 2]) / 2;
    }

    private static List<IReadOnlyList<double>> Column(IReadOnlyList<double> values) =>
        values.Select(v => (IReadOnlyList<double>)new[] { v }).ToList();

    // Reports synchronously on the calling thread (Progress<T> would post to the
    // captured context and could reorder or lag behind the run).
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    // ── File-format helpers ──────────────────────────────────────────────────

    // Mirrors _read_tessellation(): 5-column whitespace-delimited text.
    // Column 0 is ignored; 1-3 are x/y/z; 4 is radius.
    public static (List<double[]> generators, List<double> radii) ReadTessellation(string path)
    {
        var generators = new List<double[]>();
        var radii = new List<double>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            var parts = line.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 5) continue;
            generators.Add([
                double.Parse(parts[1], CultureInfo.InvariantCulture),
                double.Parse(parts[2], CultureInfo.InvariantCulture),
                double.Parse(parts[3], CultureInfo.InvariantCulture),
            ]);
            radii.Add(double.Parse(parts[4], CultureInfo.InvariantCulture));
        }
        return (generators, radii);
    }

    // Mirrors _read_orientation(): 3-column whitespace-delimited (phi1, phi, phi2).
    public static List<IReadOnlyList<double>> ReadOrientation(string path)
    {
        var result = new List<IReadOnlyList<double>>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            var parts = line.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3) continue;
            result.Add(new double[]
            {
                double.Parse(parts[0], CultureInfo.InvariantCulture),
                double.Parse(parts[1], CultureInfo.InvariantCulture),
                double.Parse(parts[2], CultureInfo.InvariantCulture),
            });
        }
        return result;
    }

    // Mirrors _read_inner_cells(): one index per line, 1-based in file → 0-based in set.
    public static HashSet<int> ReadInnerCells(string path)
    {
        var inner = new HashSet<int>();
        foreach (var line in File.ReadLines(path, Encoding.UTF8))
        {
            var parts = line.Split(default(char[]), StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;
            inner.Add(int.Parse(parts[0], CultureInfo.InvariantCulture) - 1);
        }
        return inner;
    }

    // Mirrors _write_indexed_rows(): "1 v1 v2...\n2 v1...\n" with 1-based indices.
    internal static string WriteIndexedRows(string path, IReadOnlyList<IReadOnlyList<double>> rows)
    {
        var sb = new StringBuilder();
        for (int i = 0; i < rows.Count; i++)
        {
            sb.Append(i + 1);
            foreach (var v in rows[i])
            {
                sb.Append(' ');
                sb.Append(v.ToString(CultureInfo.InvariantCulture));
            }
            sb.Append('\n');
        }
        return Filesystem.WriteText(path, sb.ToString());
    }

    // Mirrors _compute_twinning_thresholds(): Hall-Petch relation, linear interpolation.
    // minLoc is the threshold for the smallest cell; maxLoc for the largest (config
    // critical_propensity_smallest_cell / _largest_cell).
    internal static void ComputeTwinningThresholds(
        IReadOnlyList<Cell> cells,
        double minLoc = 0.4,
        double maxLoc = 0.2)
    {
        if (cells.Count == 0) return;

        static double HallPetch(double volume) =>
            1.0 / Math.Pow(6.0 * volume / Math.PI, 1.0 / 6.0);

        double vmin = cells.Min(c => c.Volume);
        double vmax = cells.Max(c => c.Volume);

        if (Math.Abs(vmax - vmin) < 1e-12)
        {
            foreach (var cell in cells)
                cell.TwinningThreshold = minLoc;
            return;
        }

        double hpMin = HallPetch(vmin);
        double hpMax = HallPetch(vmax);
        double denom = hpMax - hpMin;

        if (Math.Abs(denom) < 1e-12)
        {
            foreach (var cell in cells)
                cell.TwinningThreshold = minLoc;
            return;
        }

        foreach (var cell in cells)
            cell.TwinningThreshold = minLoc +
                (HallPetch(cell.Volume) - hpMin) / denom * (maxLoc - minLoc);
    }

    // Mirrors _cells_to_serializable(): builds list of plain-dict representations for JSON output.
    // Field names match the Python source for results.json compatibility.
    internal static List<Dictionary<string, object?>> CellsToSerializable(IReadOnlyList<Cell> cells) =>
        cells.Select(cell => new Dictionary<string, object?>
        {
            ["cid"] = cell.Cid,
            ["generator"] = cell.Generator,
            ["radius"] = cell.Radius,
            ["a"] = cell.A,
            ["b"] = cell.B,
            ["volume_fraction"] = cell.VolumeFraction,
            ["twinning_normal"] = cell.TwinningNormal,
            ["twinning_strain"] = cell.TwinningStrain,
            ["twinning_propensity"] = cell.TwinningPropensity,
            ["volume_function_approximation"] = cell.VolumeFunction,
            ["volume"] = cell.Volume,
            ["is_inner"] = cell.IsInner,
            ["twinning_threshold"] = cell.TwinningThreshold,
            ["min_distance_among_lamellae"] = cell.MinDistanceAmongLamellae,
            ["min_distance_from_endpoints"] = cell.MinDistanceFromEndpoints,
            ["min_lamellae_width"] = cell.MinLamellaWidth,
            ["max_lamellae_width"] = cell.MaxLamellaWidth,
            ["growth_rates"] = cell.GrowthRates,
            ["orientation"] = cell.Orientation,
            ["lamella_orientation"] = cell.LamellaOrientation,
            ["lamellae"] = cell.Lamellae
                .Select(lam => new Dictionary<string, double>
                {
                    ["center"] = lam.Center,
                    ["width"] = lam.Width,
                    ["volume"] = lam.Volume,
                })
                .ToList(),
        }).ToList();

    // Mirrors _write_placeholder_tess(): minimal Neper .tess stub.
    // Used in tests; production code surfaces Neper failures as exceptions (decision #5).
    internal static string WritePlaceholderTess(string path, int numCells)
    {
        var content = "***tess\n**format\n2.0\n**cell\n" + numCells + "\n";
        return Filesystem.WriteText(path, content);
    }
}
