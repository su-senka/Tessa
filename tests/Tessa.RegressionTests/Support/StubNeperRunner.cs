using Tessa.Neper;

namespace Tessa.RegressionTests.Support;

// Stands in for Neper: records the calls and writes minimal .tess files with the
// requested number of grains (the "-n" argument), as the real outputs would have.
// Version stands for the detected Neper version (null: unknown, Neper ≤ 6 syntax).
internal sealed class StubNeperRunner : INeperRunner
{
    public List<(IReadOnlyList<string> Arguments, string WorkingDirectory)> Calls { get; } = [];

    public NeperVersion? Version { get; init; }

    public void Run(IReadOnlyList<string> arguments, string workingDirectory)
    {
        Calls.Add((arguments, workingDirectory));
        var grains = arguments[arguments.ToList().IndexOf("-n") + 1].Split("::")[0];
        var output = arguments[arguments.ToList().IndexOf("-o") + 1];
        File.WriteAllText(Path.Combine(workingDirectory, output + ".tess"),
            $"***tess\n **format\n   {(Version?.IsAtLeast7 == true ? "3.6" : "3.5")}\n **cell\n   {grains}\n***end\n");
    }
}
