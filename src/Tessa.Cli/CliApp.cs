using Tessa.Cli.Commands;

namespace Tessa.Cli;

internal static class CliApp
{
    internal static int Run(string[] args)
    {
        if (args.Length == 0)
        {
            PrintUsage();
            return 2;
        }

        return args[0] switch
        {
            "run"             => RunCommand.Handle(args[1..]),
            "validate-config" => ValidateConfigCommand.Handle(args[1..]),
            "doctor"          => DoctorCommand.Handle(args[1..]),
            "generate-inputs" => GenerateInputsCommand.Handle(args[1..]),
            "sample-orientations" => SampleOrientationsCommand.Handle(args[1..]),
            "fit"             => FitCommand.Handle(args[1..]),
            "export"          => ExportCommand.Handle(args[1..]),
            "geometry"        => GeometryCommand.Handle(args[1..]),
            "mesh"            => MeshCommand.Handle(args[1..]),
            "study"           => StudyCommand.Handle(args[1..]),
            "plot"            => PlotCommand.Handle(args[1..]),
            "ebsd"            => EbsdCommand.Handle(args[1..]),
            "--help" or "-h" or "help" => Help(),
            var cmd => Unknown(cmd),
        };
    }

    private static int Help()  { PrintUsage(); return 0; }

    private static int Unknown(string cmd)
    {
        Console.Error.WriteLine($"Unknown command '{cmd}'. Run 'tessa --help' for usage.");
        return 2;
    }

    internal static void PrintUsage()
    {
        Console.WriteLine("tessa — NiTi shape-memory alloy simulation CLI");
        Console.WriteLine();
        Console.WriteLine("Usage: tessa <command> [options]");
        Console.WriteLine();
        Console.WriteLine("Commands:");
        Console.WriteLine("  run              Validate config and execute the simulation pipeline.");
        Console.WriteLine("  validate-config  Validate config only; no I/O side effects.");
        Console.WriteLine("  doctor           Check environment and toolchain availability.");
        Console.WriteLine("  generate-inputs  Generate a tessellation, inner cells, M and orientations (thesis model).");
        Console.WriteLine("  sample-orientations  Generate grain orientations (textured / moving average).");
        Console.WriteLine("  export           Write analysis tables (runs, cells, lamellae) from run results.");
        Console.WriteLine("  geometry         Rebuild the exact nested geometry of finished runs.");
        Console.WriteLine("  mesh             Mesh finished runs with Gmsh (2scale.inp, quality report).");
        Console.WriteLine("  study            Run a parameter grid × realizations and summarize it (study.json).");
        Console.WriteLine("  fit              Least-squares regression with an R-style formula.");
        Console.WriteLine("  plot             Thesis figures: distributions, lamellae, grains.");
        Console.WriteLine("  ebsd             Write an exact section as a virtual EBSD map (.ang/.ctf + ground truth).");
        Console.WriteLine();
        Console.WriteLine("Run 'tessa <command> --help' for command-specific options.");
    }
}
