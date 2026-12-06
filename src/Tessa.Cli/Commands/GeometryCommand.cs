using Tessa.Runner;

namespace Tessa.Cli.Commands;

// Rebuilds the exact nested geometry of finished runs (artifacts/geometry), e.g. runs made
// before Tessa computed it during every run.
internal static class GeometryCommand
{
    internal static int Handle(string[] args)
    {
        var flags = ArgParser.Parse(args);
        var runs = ArgParser.Positional(args);
        if (ArgParser.HasFlag(flags, "--help") || runs.Count == 0)
        {
            Console.WriteLine("Usage: tessa geometry <run dir>...");
            Console.WriteLine();
            Console.WriteLine("Rebuilds <run>/artifacts/geometry (nested.tess, nested.vtu, subcells.csv,");
            Console.WriteLine("geometry_check.json) from the run's run.json and results.json.");
            return runs.Count == 0 && !ArgParser.HasFlag(flags, "--help") ? 2 : 0;
        }

        int failures = 0;
        foreach (var run in runs)
        {
            try
            {
                var summary = Pipeline.RebuildGeometry(run);
                Console.WriteLine(
                    $"{run}: {summary["subcells"]} sub-cells in {summary["grains"]} grains, " +
                    $"watertight {summary["watertight"]}, max volume error {summary["max_subcell_volume_error"]}");
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException
                                           or Config.ConfigException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"ERROR: {run}: {ex.Message}");
                failures++;
            }
        }
        return failures == 0 ? 0 : 1;
    }
}
