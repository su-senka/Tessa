using System.Text.Json.Nodes;
using Tessa.Crystallography;
using Tessa.Geometry;
using Tessa.Infra;
using Tessa.Solver;
using Tessa.Voronoi;

namespace Tessa.Runner;

// Min-TSED search (ModelOptions.MismatchSearchSweeps): after the solver has placed every
// cell's lamellae independently, simulated annealing over the lamellar systems lowers the
// eigenstrain mismatch on the grain boundaries (MismatchEnergy), the geometric proxy for the
// elastic energy that lamellae store where they end. A move re-places one twinning cell's
// lamellae with the solver's own placement (so every cell keeps the paper's per-cell model:
// its count, spacing, widths and target volume) and is accepted with probability
// min(1, exp(−ΔU / T)). T falls geometrically from T₀ to T₀ · FinalTemperatureRatio over
// sweeps × (twinning cells) moves; T₀ makes a typical uphill move from the start accepted
// with probability 1/2. The best configuration seen is kept.
//
// Its random numbers come from the run seed's generator jumped (cells + 1) times, a stream
// that neither RandomStreams mode uses for placement.
internal static class MismatchSearch
{
    public const double FinalTemperatureRatio = 1e-3;
    private const int CalibrationMoves = 64;

    public sealed record Result(
        int Sweeps, int Moves, int Accepted, double InitialMismatch, double FinalMismatch, double BoundaryArea)
    {
        // With a fluctuation scale (ModelOptions.MismatchFluctuationScale): the energy searched, before and after.
        public double FluctuationScale { get; init; }
        public double InitialEnergy { get; init; }
        public double FinalEnergy { get; init; }

        public JsonObject ToJson()
        {
            var json = new JsonObject
            {
                ["sweeps"] = Sweeps,
                ["moves"] = Moves,
                ["accepted"] = Accepted,
                ["boundary_area"] = BoundaryArea,
                // Pooled mean square of the in-plane eigenstrain jump (BoundaryMismatch), before and after.
                ["initial_mean_square"] = InitialMismatch,
                ["final_mean_square"] = FinalMismatch,
            };
            if (FluctuationScale > 0)
            {
                json["fluctuation_scale"] = FluctuationScale;
                json["initial_energy"] = InitialEnergy;
                json["final_energy"] = FinalEnergy;
            }
            return json;
        }
    }

    public static MismatchEnergy Energy(SimulationInputs inputs, TwinningParameters twinning, CellPolyhedra? polyhedra = null, double fluctuationScale = 0)
    {
        polyhedra ??= CellPolyhedra.Compute(inputs.Generators, inputs.Radii);
        var grains = new MismatchEnergy.Grain?[inputs.Radii.Count];
        var faces = new List<(int, int, Vec3[])>();
        for (int i = 0; i < grains.Length; i++)
        {
            if (polyhedra.IsEmpty(i)) continue;
            var vertices = polyhedra.VerticesOf(i);
            grains[i] = new MismatchEnergy.Grain(
                Vec3.From(inputs.Generators[i]),
                Vec3.From(twinning.Normals[i]).Normalized(),
                BoundaryMismatch.Sym3.From(twinning.LamellaEigenstrains[i]))
            { Size = Math.Cbrt(Volume(polyhedra, i)) };
            foreach (var (neighbor, local) in polyhedra.FacesOf(i))
            {
                if (neighbor <= i) continue; // walls (< 0) and each boundary once
                var polygon = new Vec3[local.Length];
                for (int k = 0; k < local.Length; k++)
                    polygon[k] = new Vec3(vertices[3 * local[k]], vertices[3 * local[k] + 1], vertices[3 * local[k] + 2]);
                faces.Add((i, neighbor, polygon));
            }
        }
        // A face lists a neighbour only if that neighbour is non-empty.
        return new MismatchEnergy(grains, faces.Where(f => grains[f.Item2] is not null), fluctuationScale);
    }

    // Volume of a clipped cell: (1/6) Σ_faces p₀ · N_f with N_f the Newell vector (2 × area).
    private static double Volume(CellPolyhedra polyhedra, int cell)
    {
        var vertices = polyhedra.VerticesOf(cell).ToArray();
        double volume = 0;
        foreach (var (_, local) in polyhedra.FacesOf(cell))
        {
            var polygon = new Vec3[local.Length];
            for (int k = 0; k < local.Length; k++)
                polygon[k] = new Vec3(vertices[3 * local[k]], vertices[3 * local[k] + 1], vertices[3 * local[k] + 2]);
            volume += Vec3.Dot(polygon[0], Vec3.Newell(polygon));
        }
        return Math.Abs(volume) / 6;
    }

    public static IReadOnlyList<MismatchEnergy.Slab> Slabs(IEnumerable<Lamella> lamellae) =>
        lamellae.Select(l => new MismatchEnergy.Slab(l.Center - l.Width, l.Center + l.Width)).ToList();

    public static Result Run(
        IReadOnlyList<Cell> cells, MismatchEnergy energy, Func<Cell, Xoshiro256StarStar, List<Lamella>> place,
        int sweeps, int seed, IProgress<(int Done, int Total)>? progress = null, CancellationToken cancellationToken = default)
    {
        var rng = new Xoshiro256StarStar(seed);
        for (int i = 0; i <= cells.Count; i++) rng.Jump();

        var slabs = cells.Select(c => Slabs(c.Lamellae)).ToArray();
        double area = energy.BoundaryArea;
        double current = energy.Total(slabs);
        double initial = current;
        double initialMeanSquare = energy.FluctuationScale > 0 ? MeanSquare(energy, slabs) : initial;
        var twinning = Enumerable.Range(0, cells.Count).Where(i => Tessa.Solver.Solver.Twins(cells[i])).ToArray();
        int moves = sweeps * twinning.Length;
        if (moves == 0 || area <= 0)
            return Finish(sweeps, 0, 0, energy, slabs, initialMeanSquare, initial, initial);

        // T₀ from the uphill moves of a few unaccepted proposals.
        double uphill = 0;
        int count = 0;
        for (int k = 0; k < CalibrationMoves; k++)
        {
            int i = twinning[rng.Next(0, twinning.Length)];
            double change = energy.Change(i, Slabs(place(cells[i], rng)), slabs);
            if (change > 0) { uphill += change; count++; }
        }
        double t0 = count > 0 ? uphill / count / Math.Log(2) : 0;

        var best = cells.Select(c => c.Lamellae).ToArray();
        double bestEnergy = current;
        int accepted = 0;
        for (int move = 0; move < moves; move++)
        {
            if ((move & 63) == 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                progress?.Report((move, moves));
            }
            double temperature = t0 * Math.Pow(FinalTemperatureRatio, (double)move / moves);
            int i = twinning[rng.Next(0, twinning.Length)];
            var proposal = place(cells[i], rng);
            var proposalSlabs = Slabs(proposal);
            double change = energy.Change(i, proposalSlabs, slabs);
            double u = rng.NextDouble();
            if (change <= 0 || (temperature > 0 && u < Math.Exp(-change / temperature)))
            {
                cells[i].Lamellae = proposal;
                slabs[i] = proposalSlabs;
                current += change;
                accepted++;
                if (current < bestEnergy)
                {
                    bestEnergy = current;
                    for (int c = 0; c < cells.Count; c++) best[c] = cells[c].Lamellae;
                }
            }
        }
        for (int c = 0; c < cells.Count; c++) cells[c].Lamellae = best[c];
        progress?.Report((moves, moves));
        // Recomputed rather than accumulated, so rounding doesn't drift.
        var final = cells.Select(c => Slabs(c.Lamellae)).ToArray();
        return Finish(sweeps, moves, accepted, energy, final, initialMeanSquare, initial, energy.Total(final));
    }

    private static double MeanSquare(MismatchEnergy energy, IReadOnlyList<IReadOnlyList<MismatchEnergy.Slab>> slabs)
    {
        var parts = energy.Components(slabs);
        return parts.Uniform + parts.Fluctuation;
    }

    // The result with the pooled mean square before and after; with a fluctuation scale the
    // searched energy differs from it and is reported as well.
    private static Result Finish(int sweeps, int moves, int accepted, MismatchEnergy energy,
        IReadOnlyList<IReadOnlyList<MismatchEnergy.Slab>> finalSlabs, double initialMeanSquare, double initialEnergy, double finalEnergy)
    {
        double area = energy.BoundaryArea;
        if (energy.FluctuationScale <= 0)
            return new Result(sweeps, moves, accepted, initialEnergy / area, finalEnergy / area, area);
        return new Result(sweeps, moves, accepted, initialMeanSquare / area, MeanSquare(energy, finalSlabs) / area, area)
        {
            FluctuationScale = energy.FluctuationScale,
            InitialEnergy = initialEnergy,
            FinalEnergy = finalEnergy,
        };
    }
}
