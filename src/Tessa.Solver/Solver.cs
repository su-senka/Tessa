using Tessa.Infra;
using Tessa.Config;

namespace Tessa.Solver;

public abstract class Solver
{
    public abstract string Backend { get; }
    public abstract SolverResult Solve(SolverRequest request);

    // The lamellae the backend places in one cell with the given random stream (empty for a
    // cell that doesn't twin), as Solve does for every cell. `cells` are all cells of the run
    // (the deterministic backend scales by their largest volume fraction).
    public abstract Func<Cell, Xoshiro256StarStar, List<Lamella>> Placement(IReadOnlyList<Cell> cells, SolverSettings settings);

    // Cells that get lamellae: inner grains whose twinning propensity exceeds the threshold.
    public static bool Twins(Cell cell) => cell.IsInner && cell.TwinningPropensity > cell.TwinningThreshold;

    // Calls place(cell, rng) for every cell. With RandomStreams.Shared the cells share the
    // request's generator and are placed in order; with PerGrain cell i gets its own copy
    // jumped i + 1 times and the cells are placed in parallel. Placing one cell must touch
    // only that cell and its generator.
    protected static void PlaceAll(SolverRequest request, Action<Cell, Xoshiro256StarStar> place)
    {
        var cells = request.Cells;
        if (request.Settings.RandomStreams == RandomStreams.Shared)
        {
            for (int i = 0; i < cells.Count; i++)
            {
                request.CancellationToken.ThrowIfCancellationRequested();
                place(cells[i], request.Rng);
                request.Progress?.Report(i + 1);
            }
            return;
        }

        var streams = new Xoshiro256StarStar[cells.Count];
        var jumped = request.Rng.Clone();
        for (int i = 0; i < cells.Count; i++)
        {
            jumped.Jump();
            streams[i] = jumped.Clone();
        }

        int done = 0;
        var progressLock = new Lock();
        var options = new ParallelOptions
        {
            CancellationToken = request.CancellationToken,
            MaxDegreeOfParallelism = request.MaxThreads > 0 ? request.MaxThreads : -1,
        };
        Parallel.For(0, cells.Count, options, i =>
        {
            place(cells[i], streams[i]);
            if (request.Progress is { } progress)
            {
                // Under the lock so the reported counts arrive in increasing order.
                lock (progressLock)
                    progress.Report(++done);
            }
        });
    }
}
