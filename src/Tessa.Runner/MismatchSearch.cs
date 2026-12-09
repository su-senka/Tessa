using System.Text.Json.Nodes;
using Tessa.Config;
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
//
// Grains cut by the cube (ModelOptions.MismatchCubeFaces): Periodic adds the boundaries
// across opposite faces to the energy; Frozen never moves a cut grain; KeepInCube rejects a
// move of a cut grain whose twinned volume inside the cube would differ from the placed one
// by more than InCubeTolerance of the grain's volume inside the cube.
internal static class MismatchSearch
{
    public const double FinalTemperatureRatio = 1e-3;
    public const double InCubeTolerance = 0.01;
    private const int CalibrationMoves = 64;

    public sealed record Result(
        int Sweeps, int Moves, int Accepted, double InitialMismatch, double FinalMismatch, double BoundaryArea)
    {
        // With a fluctuation scale (ModelOptions.MismatchFluctuationScale): the energy searched, before and after.
        public double FluctuationScale { get; init; }
        public double InitialEnergy { get; init; }
        public double FinalEnergy { get; init; }

        // How the cube's faces were treated, the grains cut by the cube, and the moves of cut
        // grains rejected by KeepInCube.
        public MismatchCubeFaces CubeFaces { get; init; }
        public int CutGrains { get; init; }
        public int RejectedAtCube { get; init; }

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
            if (CubeFaces != MismatchCubeFaces.Free)
            {
                json["cube_faces"] = ConfigLoader.MismatchCubeFacesToString(CubeFaces);
                json["cut_grains"] = CutGrains;
                json["rejected_at_cube"] = RejectedAtCube;
            }
            return json;
        }
    }

    // Which grains the search may move and which of their placements it accepts.
    public sealed record Constraint(MismatchCubeFaces CubeFaces, bool[] Cut, Func<int, IReadOnlyList<MismatchEnergy.Slab>, bool> Allowed)
    {
        public static Constraint None(int cells) => new(MismatchCubeFaces.Free, new bool[cells], (_, _) => true);

        public bool Movable(int cell) => CubeFaces != MismatchCubeFaces.Frozen || !Cut[cell];
    }

    public static Constraint CubeConstraint(SimulationInputs inputs, TwinningParameters twinning, IReadOnlyList<Cell> cells,
        MismatchCubeFaces cubeFaces, CellPolyhedra? polyhedra = null)
    {
        polyhedra ??= CellPolyhedra.Compute(inputs.Generators, inputs.Radii);
        int n = inputs.Radii.Count;
        var cut = new bool[n];
        var faces = new Vec3[]?[n][];
        for (int i = 0; i < n; i++)
        {
            if (polyhedra.IsEmpty(i)) continue;
            cut[i] = polyhedra.FacesOf(i).Any(f => f.Neighbor < 0);
            if (cut[i]) faces[i] = Polygons(polyhedra, i).Select(f => f.Polygon).ToArray();
        }
        if (cubeFaces != MismatchCubeFaces.KeepInCube)
            return new Constraint(cubeFaces, cut, (_, _) => true);

        // The twinned volume inside the cube of each cut grain as placed, and its volume there.
        var normals = twinning.Normals.Select(v => Vec3.From(v).Normalized()).ToArray();
        double InCube(int i, IReadOnlyList<MismatchEnergy.Slab> slabs) =>
            slabs.Sum(s => CubeWalls.SlabVolume(faces[i]!, Vec3.From(inputs.Generators[i]), normals[i], s.Lower, s.Upper));
        var placed = new double[n];
        var volume = new double[n];
        for (int i = 0; i < n; i++)
        {
            if (!cut[i]) continue;
            placed[i] = InCube(i, Slabs(cells[i].Lamellae));
            volume[i] = Volume(polyhedra, i);
        }
        return new Constraint(cubeFaces, cut,
            (i, slabs) => !cut[i] || Math.Abs(InCube(i, slabs) - placed[i]) <= InCubeTolerance * volume[i]);
    }

    private static IEnumerable<(int Neighbor, Vec3[] Polygon)> Polygons(CellPolyhedra polyhedra, int cell)
    {
        var vertices = polyhedra.VerticesOf(cell).ToArray();
        foreach (var (neighbor, local) in polyhedra.FacesOf(cell))
        {
            var polygon = new Vec3[local.Length];
            for (int k = 0; k < local.Length; k++)
                polygon[k] = new Vec3(vertices[3 * local[k]], vertices[3 * local[k] + 1], vertices[3 * local[k] + 2]);
            yield return (neighbor, polygon);
        }
    }

    public static MismatchEnergy Energy(SimulationInputs inputs, TwinningParameters twinning, CellPolyhedra? polyhedra = null,
        double fluctuationScale = 0, MismatchCubeFaces cubeFaces = MismatchCubeFaces.Free)
    {
        polyhedra ??= CellPolyhedra.Compute(inputs.Generators, inputs.Radii);
        var grains = new MismatchEnergy.Grain?[inputs.Radii.Count];
        var faces = new List<(int, int, Vec3[])>();
        var walls = new List<CubeWalls.WallFace>();
        for (int i = 0; i < grains.Length; i++)
        {
            if (polyhedra.IsEmpty(i)) continue;
            grains[i] = new MismatchEnergy.Grain(
                Vec3.From(inputs.Generators[i]),
                Vec3.From(twinning.Normals[i]).Normalized(),
                BoundaryMismatch.Sym3.From(twinning.LamellaEigenstrains[i]))
            { Size = Math.Cbrt(Volume(polyhedra, i)) };
            foreach (var (neighbor, polygon) in Polygons(polyhedra, i))
            {
                if (neighbor < 0)
                {
                    // WallX0 = −1, WallX1 = −2, …, WallZ1 = −6.
                    walls.Add(new CubeWalls.WallFace(i, (-neighbor - 1) / 2, (-neighbor - 1) % 2 == 1, polygon));
                    continue;
                }
                if (neighbor <= i) continue; // each boundary once
                faces.Add((i, neighbor, polygon));
            }
        }
        // A face lists a neighbour only if that neighbour is non-empty.
        var all = faces.Where(f => grains[f.Item2] is not null).Select(f => (f.Item1, f.Item2, f.Item3, default(Vec3)));
        if (cubeFaces == MismatchCubeFaces.Periodic)
            all = all.Concat(CubeWalls.PeriodicPatches(walls));
        return new MismatchEnergy(grains, all.ToList(), fluctuationScale);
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
        int sweeps, int seed, IProgress<(int Done, int Total)>? progress = null, Constraint? constraint = null,
        CancellationToken cancellationToken = default)
    {
        constraint ??= Constraint.None(cells.Count);
        var rng = new Xoshiro256StarStar(seed);
        for (int i = 0; i <= cells.Count; i++) rng.Jump();

        var slabs = cells.Select(c => Slabs(c.Lamellae)).ToArray();
        double area = energy.BoundaryArea;
        double current = energy.Total(slabs);
        double initial = current;
        double initialMeanSquare = energy.FluctuationScale > 0 ? MeanSquare(energy, slabs) : initial;
        var twinning = Enumerable.Range(0, cells.Count).Where(i => Tessa.Solver.Solver.Twins(cells[i]) && constraint.Movable(i)).ToArray();
        int moves = sweeps * twinning.Length;
        int rejectedAtCube = 0;
        Result Done(Result r) => r with
        {
            CubeFaces = constraint.CubeFaces,
            CutGrains = constraint.Cut.Count(c => c),
            RejectedAtCube = rejectedAtCube,
        };
        if (moves == 0 || area <= 0)
            return Done(Finish(sweeps, 0, 0, energy, slabs, initialMeanSquare, initial, initial));

        // T₀ from the uphill moves of a few unaccepted proposals.
        double uphill = 0;
        int count = 0;
        for (int k = 0; k < CalibrationMoves; k++)
        {
            int i = twinning[rng.Next(0, twinning.Length)];
            var calibration = Slabs(place(cells[i], rng));
            if (!constraint.Allowed(i, calibration)) continue;
            double change = energy.Change(i, calibration, slabs);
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
            if (!constraint.Allowed(i, proposalSlabs))
            {
                rejectedAtCube++;
                continue;
            }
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
        return Done(Finish(sweeps, moves, accepted, energy, final, initialMeanSquare, initial, energy.Total(final)));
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
