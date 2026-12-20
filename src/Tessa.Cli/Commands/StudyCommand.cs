using System.Globalization;
using Tessa.Studies;

namespace Tessa.Cli.Commands;

// Runs (or continues) a study and writes its tables; see docs/06-studies.md.
internal static class StudyCommand
{
    internal static int Handle(string[] args)
    {
        var flags = ArgParser.Parse(args);
        var positional = ArgParser.Positional(args);
        if (ArgParser.HasFlag(flags, "--help") || positional.Count != 1)
        {
            PrintHelp();
            return ArgParser.HasFlag(flags, "--help") ? 0 : 2;
        }

        StudyPlan plan;
        int jobs;
        try
        {
            var path = positional[0];
            if (Directory.Exists(path)) path = Path.Combine(path, "study.json");
            var definition = StudyDefinition.Load(path);
            plan = StudyRunner.Plan(definition);
            jobs = StudyRunOptions.DefaultJobs;
            if (ArgParser.GetString(flags, "--jobs") is { } text &&
                (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out jobs) || jobs < 1))
                throw new ArgumentException($"--jobs must be a positive integer, got '{text}'.");
        }
        catch (Exception ex) when (ex is StudyException or ArgumentException or IOException)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }

        var d = plan.Definition;
        int done = plan.Runs.Count(r => StudyRunner.StateOf(d, r) == StudyRunState.Done);
        Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
            $"Study {d.Name}: {plan.PointCount} grid points × {d.Realizations} realizations = {plan.Runs.Count} runs, " +
            $"{done} done; seed {plan.Seed}{(plan.SeedWasRandom ? " (random)" : "")}, geometry " +
            $"{(d.Geometry == StudyGeometry.Fixed ? "fixed" : "regenerated per realization")}" +
            $"{(d.RunNeper ? ", with Neper" : "")}."));

        if (ArgParser.HasFlag(flags, "--plan"))
        {
            foreach (var run in plan.Runs)
                Console.WriteLine($"  {run.Id,-40} seed {run.Seeds.Run,10}  {StudyRunner.StateOf(d, run).ToString().ToLowerInvariant()}");
            return 0;
        }

        if (ArgParser.GetString(flags, "--package") is { } zip)
        {
            try
            {
                var p = StudyPackage.Write(plan, zip, finishedOnly: ArgParser.HasFlag(flags, "--finished-only"));
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"wrote {p.ZipPath}: {p.Runs} runs, {p.Bytes / 1e6:F1} MB"));
                return 0;
            }
            catch (Exception ex) when (ex is StudyException or IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"ERROR: {ex.Message}");
                return 1;
            }
        }

        if (ArgParser.HasFlag(flags, "--summary"))
        {
            foreach (var file in StudySummary.Write(plan)) Console.WriteLine($"wrote {file}");
            return 0;
        }

        using var cancellation = new CancellationTokenSource();
        ConsoleCancelEventHandler onCancel = (_, e) =>
        {
            e.Cancel = true;
            Console.Error.WriteLine("Stopping; unfinished runs are redone when the study is run again…");
            cancellation.Cancel();
        };
        Console.CancelKeyPress += onCancel;
        try
        {
            var outcome = StudyRunner.Run(plan, new StudyRunOptions
            {
                Jobs = jobs,
                Progress = new Printer(),
                CancellationToken = cancellation.Token,
            });
            foreach (var file in outcome.SummaryFiles) Console.WriteLine($"wrote {file}");
            Console.WriteLine($"{outcome.Done} done, {outcome.Failed} failed, {outcome.Pending} not run.");
            if (outcome.Cancelled) return 130;
            if (outcome.Failed > 0)
            {
                Console.Error.WriteLine($"See {Path.Combine(d.Directory, StudyRunner.ManifestFile)} for the errors; " +
                                        "running the study again retries the failed runs.");
                return 1;
            }
            return 0;
        }
        catch (StudyException ex)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }
        finally
        {
            Console.CancelKeyPress -= onCancel;
        }
    }

    private sealed class Printer : IProgress<StudyProgress>
    {
        private readonly object _lock = new();
        public void Report(StudyProgress p)
        {
            if (p.State == StudyRunState.Running || (p.RunId is not null && p.Message is null)) return;
            lock (_lock)
                Console.Error.WriteLine(p.Message is null
                    ? $"[{p.Done}/{p.Total}]"
                    : $"[{p.Done + p.Failed}/{p.Total}] {p.Message}");
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: tessa study <study.json | study dir> [--jobs <n>] [--plan | --summary | --package <zip>]");
        Console.WriteLine();
        Console.WriteLine("Runs every grid point of the study for each realization into <study dir>/runs and");
        Console.WriteLine("writes study.csv, summary.csv and summary.md (mean, SD and 95% t interval per grid");
        Console.WriteLine("point). Running it again continues: finished runs are kept, the rest are redone.");
        Console.WriteLine("Mesh the runs afterwards with 'tessa mesh <study dir>/runs/*'.");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --jobs <n>    Runs at a time (default: half the processor count).");
        Console.WriteLine("  --plan        List the runs, their seeds and state; run nothing.");
        Console.WriteLine("  --summary     Only rewrite the tables from the finished runs.");
        Console.WriteLine("  --package <zip>   Pack the meshed runs for FEM: per run 2scale.inp, subcells.csv,");
        Console.WriteLine("                    mesh quality, nested.tess, results and run.json, plus the tables.");
        Console.WriteLine("  --finished-only   With --package: skip runs that aren't done or meshed.");
    }
}
