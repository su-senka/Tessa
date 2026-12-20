using System.Globalization;
using Tessa.Geometry;
using Tessa.Runner;

namespace Tessa.Cli.Commands;

// A virtual EBSD map of a finished run (Tessa.Runner.VirtualEbsd): an exact planar section
// sampled on a grid, as .ang and/or .ctf, with the ground truth in <prefix>-truth.csv.
internal static class EbsdCommand
{
    internal static int Handle(string[] args)
    {
        var flags = ArgParser.Parse(args);
        var runs = ArgParser.Positional(args);
        if (ArgParser.HasFlag(flags, "--help") || runs.Count != 1)
        {
            PrintHelp();
            return ArgParser.HasFlag(flags, "--help") ? 0 : 2;
        }
        var run = runs[0];

        try
        {
            var plane = Plane(flags);
            var options = new VirtualEbsd.Options
            {
                Step = Number(flags, "--step") ?? 0.005,
                Grid = (ArgParser.GetString(flags, "--grid") ?? "square") switch
                {
                    "square" => VirtualEbsd.GridKind.Square,
                    "hex" or "hexagonal" => VirtualEbsd.GridKind.Hexagonal,
                    var g => throw new ArgumentException($"--grid: expected square or hex, got '{g}'."),
                },
                NoiseDegrees = Number(flags, "--noise") ?? 0,
                NonIndexedFraction = Number(flags, "--non-indexed") ?? 0,
                Seed = ArgParser.GetInt(flags, "--seed") ?? 1,
                Scale = Number(flags, "--scale") ?? 1,
            };
            var formats = (ArgParser.GetString(flags, "--format") ?? "ang") switch
            {
                "ang" => new[] { VirtualEbsd.FileFormat.Ang },
                "ctf" => [VirtualEbsd.FileFormat.Ctf],
                "both" => [VirtualEbsd.FileFormat.Ang, VirtualEbsd.FileFormat.Ctf],
                var f => throw new ArgumentException($"--format: expected ang, ctf or both, got '{f}'."),
            };
            if (options.Grid == VirtualEbsd.GridKind.Hexagonal && formats.Contains(VirtualEbsd.FileFormat.Ctf))
                throw new ArgumentException(".ctf files have square grids only; use --format ang with --grid hex.");

            var prefix = ArgParser.GetString(flags, "--out")
                ?? Path.Combine(run, "artifacts", "ebsd", DefaultName(plane));
            var map = VirtualEbsd.FromRun(run, plane, options);
            foreach (var path in VirtualEbsd.Write(map, prefix, formats))
                Console.WriteLine($"Wrote {path}");
            int inside = map.Points.Count(p => p.Region >= 0);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture,
                $"{map.Columns} × {map.Rows} points ({options.Grid.ToString().ToLowerInvariant()} grid), {inside} in the section, {map.Points.Count(p => p.Indexed)} indexed."));
            return 0;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or InvalidDataException or FormatException
                                       or System.Text.Json.JsonException or Config.ConfigException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"ERROR: {ex.Message}");
            return 2;
        }
    }

    // --plane x|y|z (default z) with --offset (the coordinate, default 0.5), or --normal "a b c"
    // with --offset n̂ · p (default: through the cube's centre).
    internal static SectionPlane Plane(IReadOnlyDictionary<string, string?> flags)
    {
        double? offset = Number(flags, "--offset");
        if (ArgParser.GetString(flags, "--normal") is { } normalText)
        {
            var parts = normalText.Split([' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries)
                .Select(t => double.Parse(t, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
            if (parts.Length != 3) throw new ArgumentException("--normal: expected three numbers, e.g. \"1 1 0\".");
            var n = new Vec3(parts[0], parts[1], parts[2]);
            if (n.Length == 0) throw new ArgumentException("--normal: the normal can't be zero.");
            n = n.Normalized();
            return new SectionPlane(n, offset ?? Vec3.Dot(n, new Vec3(0.5, 0.5, 0.5)));
        }
        var normal = (ArgParser.GetString(flags, "--plane") ?? "z") switch
        {
            "x" => new Vec3(1, 0, 0),
            "y" => new Vec3(0, 1, 0),
            "z" => new Vec3(0, 0, 1),
            var p => throw new ArgumentException($"--plane: expected x, y or z, got '{p}'."),
        };
        double d = offset ?? 0.5;
        if (d is <= 0 or >= 1) throw new ArgumentException("--offset: expected a coordinate strictly between 0 and 1.");
        return new SectionPlane(normal, d);
    }

    private static string DefaultName(SectionPlane plane)
    {
        var n = plane.Normal;
        var inv = CultureInfo.InvariantCulture;
        string axis = n.X == 1 ? "x" : n.Y == 1 ? "y" : n.Z == 1 ? "z" : "oblique";
        return string.Create(inv, $"section-{axis}-{plane.Offset:0.####}");
    }

    private static double? Number(IReadOnlyDictionary<string, string?> flags, string key) =>
        ArgParser.GetString(flags, key) is { } v
            ? double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x
                : throw new ArgumentException($"{key}: expected a number, got '{v}'.")
            : null;

    private static void PrintHelp()
    {
        Console.WriteLine("Usage: tessa ebsd <run dir> [--plane x|y|z] [--offset <d>] [--normal \"a b c\"] [--step <s>]");
        Console.WriteLine("                  [--grid square|hex] [--format ang|ctf|both] [--noise <deg>] [--non-indexed <f>]");
        Console.WriteLine("                  [--seed <n>] [--scale <µm per cube edge>] [--out <path prefix>]");
        Console.WriteLine();
        Console.WriteLine("Writes an exact section of the run as a virtual EBSD map: EDAX/TSL .ang (Bunge, radians,");
        Console.WriteLine("EDAX setting 2) and/or Oxford .ctf (Bunge, degrees, CS0), B2 NiTi (a = 3.015 Å, m-3m), and");
        Console.WriteLine("<prefix>-truth.csv with every point's grain, lamella (0: matrix), phase, variant and exact");
        Console.WriteLine("orientation. See docs/07-ebsd.md.");
        Console.WriteLine();
        Console.WriteLine("  --plane, --offset   axis plane at a coordinate (default z = 0.5)");
        Console.WriteLine("  --normal \"a b c\"     oblique plane n · p = offset (default through the cube's centre)");
        Console.WriteLine("  --step <s>          grid step in units of the cube's edge (default 0.005)");
        Console.WriteLine("  --grid hex          hexagonal grid (.ang only)");
        Console.WriteLine("  --noise <deg>       orientation noise: rotation vector components normal with this SD");
        Console.WriteLine("  --non-indexed <f>   share of points written as not indexed (at random; --seed)");
        Console.WriteLine("  --scale <s>         micrometres per cube edge in the files (default 1)");
        Console.WriteLine("  --out <prefix>      default <run>/artifacts/ebsd/section-<axis>-<offset>");
    }
}
