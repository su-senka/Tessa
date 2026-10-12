using Tessa.Analysis;

namespace Tessa.Cli.Commands;

// Writes the analysis tables (runs, cells, lamellae, cells_local) for one or more runs —
// the replacement for the Python extraction scripts in uni/data.
internal static class ExportCommand
{
    internal static int Handle(string[] args)
    {
        var flags = ArgParser.Parse(args);
        if (ArgParser.HasFlag(flags, "--help"))
        {
            PrintHelp();
            return 0;
        }

        var outDir = ArgParser.GetString(flags, "--out");
        var inputs = ArgParser.Positional(args);
        if (outDir is null || inputs.Count == 0)
        {
            Console.Error.WriteLine("ERROR: give one or more run directories (or results.json files) and --out <dir>.");
            PrintHelp();
            return 2;
        }

        try
        {
            var runs = RunDiscovery.Find(inputs);
            if (runs.Count == 0)
            {
                Console.Error.WriteLine("ERROR: no results.json found.");
                return 2;
            }
            var labels = ArgParser.GetString(flags, "--labels") is { } labelsPath ? RunLabels.Load(labelsPath) : null;
            var files = TableExport.Write(runs, outDir, labels, includeAllCells: ArgParser.HasFlag(flags, "--all-cells"));
            Console.WriteLine($"Exported {runs.Count} run(s):");
            foreach (var file in files)
                Console.WriteLine($"  {file}");
            return 0;
        }
        catch (Exception ex) when (ex is IOException or FormatException or System.Text.Json.JsonException)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }
    }

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: tessa export <run dir | results.json>... --out <dir> [--labels <csv>] [--all-cells]");
        Console.WriteLine();
        Console.WriteLine("Writes runs.csv, cells.csv, lamellae.csv and cells_local.csv. Directories are searched");
        Console.WriteLine("recursively for results.json; eps, kappa and seed come from each run's run.json.");
        Console.WriteLine();
        Console.WriteLine("Options:");
        Console.WriteLine("  --labels <csv>   Extra per-run columns; first column is the run (directory) name.");
        Console.WriteLine("  --all-cells      Include boundary grains (default: inner grains only).");
    }
}
