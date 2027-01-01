using Tessa.Config;
using Tessa.Geometry;
using Tessa.Infra;
using Tessa.RegressionTests.Support;
using Tessa.Runner;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.RegressionTests;

// The neighbour-aware lamella prototypes (NeighbourCoupling) on the medium fixture.
public sealed class NeighbourCouplingTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-coupling-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static (AppConfig Config, SimulationInputs Inputs, NeighbourCoupling.Candidates Candidates) Setup(int ranks)
    {
        var config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig());
        var inputs = Pipeline.ReadInputs(config);
        var byRank = Enumerable.Range(0, ranks).Select(k => Pipeline.AnalyzeTwinning(config, inputs, variantRank: k)).ToList();
        var cells = byRank.Select(t => Pipeline.BuildCells(config, inputs, t, Pipeline.ComputeGeometry(config, inputs, t))).ToList();
        FixtureCase.Solve(config, cells[0], seed: 42);
        var settings = new SolverSettings(config.MaxLamellaePerCell, config.Model.PlacementRules, config.Model.RandomStreams);
        var place = cells.Select(c => SolverFactory.Build(config.SolverBackend).Placement(c, settings)).ToList();
        return (config, inputs, new NeighbourCoupling.Candidates(byRank, cells, place));
    }

    private static CellPolyhedra Polyhedra(SimulationInputs inputs) => CellPolyhedra.Compute(inputs.Generators, inputs.Radii);

    // θ > 0 on positions raises the share of boundary area where neighbours' lamellae meet;
    // every grain keeps a placement of its own model; the reported score is recomputed.
    [Fact]
    public void PositionsCouplingMakesLamellaeMeet()
    {
        double Share(double theta)
        {
            var (_, inputs, candidates) = Setup(1);
            var result = NeighbourCoupling.Run(NeighbourCouplingKind.Positions, theta, sweeps: 10, seed: 7, inputs, candidates, Polyhedra(inputs));
            Assert.True(result.Moves > 0);
            Assert.All(result.Variants, v => Assert.Equal(0, v));
            foreach (var cell in candidates.Cells[0])
            {
                Assert.InRange(cell.Lamellae.Count, 0, 3);
                foreach (var l in cell.Lamellae) Assert.InRange(l.Center, cell.A, cell.B);
            }
            return result.FinalMeetingShare;
        }
        double free = Share(0), coupled = Share(30);
        Assert.True(coupled > free * 1.2, $"{free} -> {coupled}");
    }

    // Change is the difference of Score, for both kinds and a change of variant.
    [Fact]
    public void ScoreChangeIsTheDifference()
    {
        var (_, inputs, candidates) = Setup(NeighbourCoupling.VariantCount);
        var polyhedra = Polyhedra(inputs);
        var grains = new MismatchEnergy.Grain[]?[inputs.Radii.Count];
        var faces = new List<(int, int, Vec3[])>();
        for (int i = 0; i < grains.Length; i++)
        {
            if (polyhedra.IsEmpty(i)) continue;
            grains[i] = candidates.Twinning.Select(t => new MismatchEnergy.Grain(Vec3.From(inputs.Generators[i]),
                Vec3.From(t.Normals[i]).Normalized(), BoundaryMismatch.Sym3.From(t.LamellaEigenstrains[i]))).ToArray();
            var v = polyhedra.VerticesOf(i).ToArray();
            foreach (var (n, local) in polyhedra.FacesOf(i))
                if (n > i) faces.Add((i, n, local.Select(k => new Vec3(v[3 * k], v[3 * k + 1], v[3 * k + 2])).ToArray()));
        }
        var rng = new Xoshiro256StarStar(5);
        var slabs = candidates.Cells[0].Select(c => MismatchSearch.Slabs(c.Lamellae)).ToArray();
        var variants = new int[slabs.Length];
        foreach (var kind in new[] { CouplingEnergy.Kind.Positions, CouplingEnergy.Kind.Variants, CouplingEnergy.Kind.Continuation })
        {
            var energy = new CouplingEnergy(kind, grains, faces, reference: 0.01, weight: (a, b) => 0.25 + (a + b) % 4 / 4.0);
            foreach (int i in Enumerable.Range(0, slabs.Length).Where(i => Tessa.Solver.Solver.Twins(candidates.Cells[2][i])).Take(5))
            {
                int k = kind == CouplingEnergy.Kind.Positions ? 0 : 2;
                var replacement = MismatchSearch.Slabs(candidates.Place[k](candidates.Cells[k][i], rng));
                var after = slabs.ToArray();
                after[i] = replacement;
                var afterVariants = variants.ToArray();
                afterVariants[i] = k;
                Assert.Equal(energy.Score(afterVariants, after) - energy.Score(variants, slabs),
                    energy.Change(i, k, replacement, variants, slabs), 10);
            }
        }
    }

    // θ > 0 on continuation raises the meeting area above its chance value (which positions
    // can't do by piling lamellae onto boundaries); variants may change. One seed's gain
    // varies a lot (0.02–0.16 on seeds 1–10), so the gain is averaged over five.
    [Fact]
    public void ContinuationMeetsAboveChance()
    {
        NeighbourCoupling.Result Sample(double theta, int seed)
        {
            var (_, inputs, candidates) = Setup(NeighbourCoupling.VariantCount);
            return NeighbourCoupling.Run(NeighbourCouplingKind.Continuation, theta, sweeps: 10, seed, inputs, candidates, Polyhedra(inputs));
        }
        var gains = new List<double>();
        for (int seed = 1; seed <= 5; seed++)
        {
            var free = Sample(0, seed);
            var coupled = Sample(30, seed);
            Assert.True(coupled.FinalMeetingVsChance > 1, $"seed {seed}: {coupled.FinalMeetingVsChance}");
            Assert.Contains(coupled.Variants, v => v != 0);
            Assert.True(coupled.FinalScore > free.FinalScore, $"seed {seed}");
            gains.Add(coupled.FinalMeetingVsChance - free.FinalMeetingVsChance);
        }
        Assert.True(gains.Average() > 0.05, string.Join(", ", gains));
    }

    // A run with the variant coupling records its variants; rebuilding the run from run.json
    // and data/variant_ranks reproduces its geometry. Without coupling (θ = 0) grains take
    // other admissible variants; strong coupling has less mismatch than none.
    [Fact]
    public void VariantRunRebuilds()
    {
        System.Text.Json.Nodes.JsonNode Coupling(double theta, string id, bool rebuild)
        {
            var baseConfig = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig());
            var config = baseConfig with
            {
                Model = baseConfig.Model with
                {
                    NeighbourCoupling = NeighbourCouplingKind.Variants, NeighbourCouplingStrength = theta, NeighbourCouplingSweeps = 10,
                },
            };
            var result = Pipeline.Run(new PipelineRequest
            {
                Config = config,
                Workspace = Filesystem.CreateRunWorkspace(_dir, runsInSubdir: false, runIdOverride: id),
                Seed = 42,
                Neper = new StubNeperRunner(),
            });
            var ranks = File.ReadAllLines(Path.Combine(result.Workspace.ArtifactsDir, "data", Pipeline.VariantRanksFile));
            Assert.Equal(125, ranks.Length);
            if (rebuild)
            {
                Assert.Contains(ranks, r => r != "0");
                var dir = Path.Combine(result.Workspace.ArtifactsDir, GeometryStage.DirectoryName);
                var tess = File.ReadAllBytes(Path.Combine(dir, GeometryStage.TessFile));
                Directory.Delete(dir, recursive: true);
                Assert.True(Pipeline.RebuildGeometry(result.Workspace.WorkspaceDir)["watertight"]!.GetValue<bool>());
                Assert.Equal(tess, File.ReadAllBytes(Path.Combine(dir, GeometryStage.TessFile)));
            }
            var coupling = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(result.ManifestFile))!["neighbour_coupling"]!;
            Assert.Equal("variants", coupling["kind"]!.GetValue<string>());
            return coupling;
        }
        var free = Coupling(0, "free", rebuild: true);
        var coupled = Coupling(50, "coupled", rebuild: false);
        Assert.True(coupled["final_mean_square"]!.GetValue<double>() < free["final_mean_square"]!.GetValue<double>());
    }
}
