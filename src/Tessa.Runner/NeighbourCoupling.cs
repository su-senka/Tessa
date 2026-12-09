using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.Crystallography;
using Tessa.Geometry;
using Tessa.Infra;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.Runner;

// Neighbour-aware lamellae, a PROTOTYPE of two candidate models for the paper's future work
// (ModelOptions.NeighbourCoupling), not a decided model. Both are Gibbs-type models over all
// grains' lamellar systems:
//
//   π(k, L) ∝ Π_i 1{k_i admissible} f_{k_i}(L_i) · exp(θ S(k, L))
//
// with f_k the paper's per-grain model for twin variant k (count, spacing, widths and target
// volume, as the solver places them) and S the CouplingEnergy score summed over the grain
// boundaries.
//
//   Positions: every grain keeps the paper's variant (the largest Schmid factor); S rewards
//              lamellae of neighbours that meet on their shared face. θ = 0 is the paper's
//              independent model.
//   Variants:  a grain may twin on any of its VariantCount best variants whose propensity
//              exceeds its twinning threshold (Eq. 4.3 applied per variant); S penalizes the
//              eigenstrain mismatch with the neighbours. θ = 0 picks the admissible
//              variants uniformly (not the paper's model, which always takes the best).
//   Continuation: variants as in Variants; S rewards the area where neighbours' lamellae
//              meet beyond its chance value (coverage A × coverage B), weighted by
//              w(Δg) = max(0, 1 − Δg / ContinuationCutoff) of the grains' disorientation.
//              Unlike Positions it gains nothing from piling lamellae onto boundaries.
//
// Sampled by Metropolis: a move picks a grain, proposes an admissible variant uniformly and
// lamellae from f_k (the solver's own placement), and accepts with min(1, exp(θ ΔS)), which
// leaves π invariant. The state after sweeps × (grains with a choice) moves is the sample.
// Random numbers: the run seed's generator jumped (cells + 2) times.
internal static class NeighbourCoupling
{
    public const int VariantCount = 3;

    // Disorientation (degrees) at which Continuation's pair weight reaches 0. A prototype
    // choice: adjoining twins across boundaries are rare above ~50° in Mg (Kumar et al. 2016).
    public const double ContinuationCutoff = 50;

    public static bool ChoosesVariants(NeighbourCouplingKind kind) =>
        kind is NeighbourCouplingKind.Variants or NeighbourCouplingKind.Continuation;

    public sealed record Result(
        NeighbourCouplingKind Kind, double Strength, int Sweeps, int Moves, int Accepted,
        double InitialScore, double FinalScore, double InitialMeetingShare, double FinalMeetingShare,
        double InitialMeanSquare, double FinalMeanSquare, int[] Variants,
        double InitialMeetingVsChance = double.NaN, double FinalMeetingVsChance = double.NaN)
    {
        public JsonObject ToJson()
        {
            var json = new JsonObject
            {
                ["kind"] = ConfigLoader.NeighbourCouplingToString(Kind),
                ["strength"] = Strength,
                ["sweeps"] = Sweeps,
                ["moves"] = Moves,
                ["accepted"] = Accepted,
                ["initial_score"] = InitialScore,
                ["final_score"] = FinalScore,
                // Share of the grain-boundary area where both sides' lamellae meet.
                ["initial_meeting_share"] = InitialMeetingShare,
                ["final_meeting_share"] = FinalMeetingShare,
                // Pooled mean square of the eigenstrain jump on the boundaries (BoundaryMismatch).
                ["initial_mean_square"] = InitialMeanSquare,
                ["final_mean_square"] = FinalMeanSquare,
            };
            // Meeting area over its value for independent positions (1 = chance).
            if (double.IsFinite(InitialMeetingVsChance)) json["initial_meeting_vs_chance"] = InitialMeetingVsChance;
            if (double.IsFinite(FinalMeetingVsChance)) json["final_meeting_vs_chance"] = FinalMeetingVsChance;
            if (ChoosesVariants(Kind))
            {
                var counts = new JsonObject();
                for (int k = 0; k < VariantCount; k++) counts[$"rank_{k}"] = Variants.Count(v => v == k);
                json["variant_ranks"] = counts;
            }
            return json;
        }
    }

    // The candidates per variant rank: twinning analysis, cells (with the solver's lamellae
    // for rank 0) and placement.
    public sealed record Candidates(IReadOnlyList<TwinningParameters> Twinning, IReadOnlyList<List<Cell>> Cells,
        IReadOnlyList<Func<Cell, Xoshiro256StarStar, List<Lamella>>> Place);

    public static Result Run(
        NeighbourCouplingKind kind, double strength, int sweeps, int seed,
        SimulationInputs inputs, Candidates candidates, CellPolyhedra polyhedra,
        IProgress<(int Done, int Total)>? progress = null, CancellationToken cancellationToken = default)
    {
        int n = inputs.Radii.Count;
        int ranks = ChoosesVariants(kind) ? candidates.Cells.Count : 1;
        var energy = Energy(kind, inputs, candidates, polyhedra, ranks);

        var rng = new Xoshiro256StarStar(seed);
        for (int i = 0; i <= n + 1; i++) rng.Jump();

        var variants = new int[n];
        var slabs = candidates.Cells[0].Select(c => MismatchSearch.Slabs(c.Lamellae)).ToArray();
        var lamellae = candidates.Cells[0].Select(c => c.Lamellae).ToArray();
        // Admissible ranks per grain: those under which it twins.
        var admissible = Enumerable.Range(0, n)
            .Select(i => Enumerable.Range(0, ranks).Where(k => Tessa.Solver.Solver.Twins(candidates.Cells[k][i])).ToArray())
            .ToArray();
        var movable = Enumerable.Range(0, n).Where(i => admissible[i].Length > 0).ToArray();

        double reference = energy.MeanSquare(variants, slabs);
        if (kind == NeighbourCouplingKind.Variants && reference > 0)
            energy = Energy(kind, inputs, candidates, polyhedra, ranks, reference);
        double initialScore = energy.Score(variants, slabs);
        double initialShare = energy.MeetingShare(variants, slabs);
        double initialVsChance = energy.MeetingVsChance(variants, slabs);
        double score = initialScore;
        int moves = sweeps * movable.Length, accepted = 0;
        for (int move = 0; move < moves; move++)
        {
            if ((move & 63) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report((move, moves));
            }
            int i = movable[rng.Next(0, movable.Length)];
            int k = admissible[i][rng.Next(0, admissible[i].Length)];
            var proposal = candidates.Place[k](candidates.Cells[k][i], rng);
            var proposalSlabs = MismatchSearch.Slabs(proposal);
            double change = energy.Change(i, k, proposalSlabs, variants, slabs);
            double u = rng.NextDouble();
            if (strength * change >= 0 || u < Math.Exp(strength * change))
            {
                variants[i] = k;
                slabs[i] = proposalSlabs;
                lamellae[i] = proposal;
                score += change;
                accepted++;
            }
        }
        progress?.Report((moves, moves));
        for (int i = 0; i < n; i++)
            for (int k = 0; k < candidates.Cells.Count; k++)
                candidates.Cells[k][i].Lamellae = k == variants[i] ? lamellae[i] : [];
        return new Result(kind, strength, sweeps, moves, accepted,
            initialScore, energy.Score(variants, slabs), initialShare, energy.MeetingShare(variants, slabs),
            reference, energy.MeanSquare(variants, slabs), variants,
            initialVsChance, energy.MeetingVsChance(variants, slabs));
    }

    private static CouplingEnergy Energy(NeighbourCouplingKind kind, SimulationInputs inputs, Candidates candidates,
        CellPolyhedra polyhedra, int ranks, double reference = 1)
    {
        int n = inputs.Radii.Count;
        var grains = new MismatchEnergy.Grain[]?[n];
        var faces = new List<(int, int, Vec3[])>();
        for (int i = 0; i < n; i++)
        {
            if (polyhedra.IsEmpty(i)) continue;
            grains[i] = Enumerable.Range(0, ranks).Select(k => new MismatchEnergy.Grain(
                Vec3.From(inputs.Generators[i]),
                Vec3.From(candidates.Twinning[k].Normals[i]).Normalized(),
                BoundaryMismatch.Sym3.From(candidates.Twinning[k].LamellaEigenstrains[i]))).ToArray();
            var vertices = polyhedra.VerticesOf(i);
            foreach (var (neighbor, local) in polyhedra.FacesOf(i))
            {
                if (neighbor <= i) continue;
                var polygon = new Vec3[local.Length];
                for (int v = 0; v < local.Length; v++)
                    polygon[v] = new Vec3(vertices[3 * local[v]], vertices[3 * local[v] + 1], vertices[3 * local[v] + 2]);
                faces.Add((i, neighbor, polygon));
            }
        }
        var type = kind switch
        {
            NeighbourCouplingKind.Positions => CouplingEnergy.Kind.Positions,
            NeighbourCouplingKind.Continuation => CouplingEnergy.Kind.Continuation,
            _ => CouplingEnergy.Kind.Variants,
        };
        Func<int, int, double>? weight = null;
        if (kind == NeighbourCouplingKind.Continuation)
        {
            var matrices = inputs.Orientations.Select(CubicDisorientation.Matrix).ToArray();
            weight = (a, b) => Math.Max(0, 1 - CubicDisorientation.Angle(matrices[a], matrices[b]) * 180 / Math.PI / ContinuationCutoff);
        }
        return new CouplingEnergy(type, grains, faces, reference, weight);
    }

    // The twinning analysis with each grain on its chosen variant rank.
    public static TwinningParameters Compose(IReadOnlyList<TwinningParameters> byRank, IReadOnlyList<int> ranks)
    {
        T Pick<T>(Func<TwinningParameters, IReadOnlyList<T>> list, int i) => list(byRank[ranks[i]])[i];
        var n = ranks.Count;
        return new TwinningParameters(
            Enumerable.Range(0, n).Select(i => Pick(t => t.LamellaOrientations, i)).ToList(),
            Enumerable.Range(0, n).Select(i => Pick(t => t.VolumeFractions, i)).ToList(),
            Enumerable.Range(0, n).Select(i => Pick(t => t.Normals, i)).ToList(),
            Enumerable.Range(0, n).Select(i => Pick(t => t.Propensities, i)).ToList(),
            Enumerable.Range(0, n).Select(i => Pick(t => t.Strains, i)).ToList())
        {
            LamellaEigenstrains = Enumerable.Range(0, n).Select(i => Pick(t => t.LamellaEigenstrains, i)).ToList(),
            Variants = byRank.All(t => t.Variants.Count == n) ? Enumerable.Range(0, n).Select(i => Pick(t => t.Variants, i)).ToList() : [],
        };
    }
}
