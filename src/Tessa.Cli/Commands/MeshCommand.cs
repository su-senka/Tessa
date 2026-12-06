using System.Globalization;
using Tessa.Meshing;
using Tessa.Runner;

namespace Tessa.Cli.Commands;

// Meshes finished runs with Gmsh: <run>/artifacts/mesh/2scale.inp and the quality report.
internal static class MeshCommand
{
    internal static int Handle(string[] args)
    {
        var flags = ArgParser.Parse(args);
        var runs = ArgParser.Positional(args);
        if (ArgParser.HasFlag(flags, "--help") || runs.Count == 0)
        {
            PrintHelp();
            return runs.Count == 0 && !ArgParser.HasFlag(flags, "--help") ? 2 : 0;
        }

        MeshSizing sizing;
        GmshRunner gmsh;
        try
        {
            var defaults = new MeshSizing();
            sizing = new MeshSizing
            {
                MaxSize = Number(flags, "--max-size") ?? defaults.MaxSize,
                EdgeFactor = Number(flags, "--edge-factor") ?? defaults.EdgeFactor,
                MinSize = Number(flags, "--min-size") ?? defaults.MinSize,
            };
            sizing.Validate();
            var timeout = Number(flags, "--timeout");
            gmsh = ArgParser.GetString(flags, "--gmsh") is { } path
                ? new GmshRunner(path, timeout)
                : GmshRunner.Create(timeout);
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or FileNotFoundException)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }

        int failures = 0;
        foreach (var run in runs)
        {
            try
            {
                var q = MeshStage.MeshRun(run, sizing, gmsh, ArgParser.HasFlag(flags, "--no-improve") ? null : new ImproveOptions());
                var below = q["elements_with_dihedral_below"]!;
                Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"{run}: {q["elements"]} elements, {q["nodes"]} nodes in {q["seconds"]!.GetValue<double>():F1} s; " +
                    $"smallest dihedral {q["min_dihedral_degrees"]!.GetValue<double>():F2}°, " +
                    $"{below["5"]} elements below 5°, max sub-cell volume error {q["max_subcell_volume_error"]}"));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException
                                           or Config.ConfigException or UnauthorizedAccessException
                                           or Infra.ProcessExecutionException)
            {
                Console.Error.WriteLine($"ERROR: {run}: {ex.Message}");
                failures++;
            }
        }
        return failures == 0 ? 0 : 1;
    }

    private static double? Number(Dictionary<string, string?> flags, string name) =>
        ArgParser.GetString(flags, name) is { } s ? double.Parse(s, CultureInfo.InvariantCulture) : null;

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: tessa mesh <run dir>... [--max-size <h>] [--edge-factor <f>] [--min-size <m>]");
        Console.WriteLine("                  [--gmsh <path>] [--timeout <s>]");
        Console.WriteLine();
        Console.WriteLine("Meshes the exact nested geometry of finished runs with Gmsh (10-node tetrahedra) into");
        Console.WriteLine("<run>/artifacts/mesh: 2scale.inp (laid out like Neper's, poly<N> element sets),");
        Console.WriteLine("subcells.csv and mesh_quality.json. Every geometry vertex gets the element size");
        Console.WriteLine("edge-factor × its shortest edge, clamped to [min-size, max-size].");
        Console.WriteLine();
        Console.WriteLine("Options (lengths in cube edges):");
        Console.WriteLine("  --max-size <h>      Largest element size (default 0.1).");
        Console.WriteLine("  --edge-factor <f>   Size relative to the shortest edge at a vertex (default 3).");
        Console.WriteLine("  --min-size <m>      Smallest element size (default 0.002).");
        Console.WriteLine("  --no-improve        Keep Gmsh's mesh as it is (no constrained smoothing by Tessa).");
        Console.WriteLine("  --gmsh <path>       Gmsh executable (default: TESSA_GMSH, PATH).");
        Console.WriteLine("  --timeout <s>       Give up on a run after this many seconds.");
    }
}
