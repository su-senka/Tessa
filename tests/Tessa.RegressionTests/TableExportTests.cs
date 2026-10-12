using System.Globalization;
using Tessa.Analysis;
using Tessa.Infra;
using Tessa.RegressionTests.Support;
using Tessa.Runner;

namespace Tessa.RegressionTests;

// The analysis tables that replace the uni/data extraction scripts.
public sealed class TableExportTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-export-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private RunResult RunMedium(string runId)
    {
        var config = FixtureCase.Medium.WithInputs(FixtureCase.BaseConfig());
        return Pipeline.Run(new PipelineRequest
        {
            Config = config,
            Workspace = Filesystem.CreateRunWorkspace(Path.Combine(_dir, "runs"), runsInSubdir: false, runIdOverride: runId),
            Seed = 42,
            Neper = new StubNeperRunner(),
        });
    }

    private static List<Dictionary<string, string>> ReadCsv(string path)
    {
        var lines = File.ReadAllLines(path);
        var header = lines[0].Split(',');
        return lines.Skip(1).Select(l => header.Zip(l.Split(','), (h, v) => (h, v)).ToDictionary(p => p.h, p => p.v)).ToList();
    }

    private static double D(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    [Fact]
    public void TablesDescribeTheRun()
    {
        var result = RunMedium("medium42");
        var labelsPath = Path.Combine(_dir, "labels.csv");
        File.WriteAllText(labelsPath, "run,realization,is_outlier\nmedium42,3,1\n");

        var run = RunData.Load(result.ResultsFile);
        TableExport.Write([run], Path.Combine(_dir, "out"), RunLabels.Load(labelsPath));

        var inner = run.Cells.Where(c => c.IsInner).ToList();
        var runs = ReadCsv(Path.Combine(_dir, "out", "runs.csv"));
        var row = Assert.Single(runs);
        Assert.Equal("medium42", row["run"]);
        Assert.Equal("0.2", row["eps"]);
        Assert.Equal("42", row["seed"]);
        Assert.Equal("3", row["realization"]);
        Assert.Equal("1", row["is_outlier"]);
        Assert.Equal(inner.Count, int.Parse(row["n_cells"], CultureInfo.InvariantCulture));
        double expectedVl = inner.Sum(c => c.Lamellae.Sum(l => l.Volume)) / inner.Sum(c => c.Volume);
        Assert.Equal(expectedVl, D(row["VL_from_results"]));

        var cells = ReadCsv(Path.Combine(_dir, "out", "cells.csv"));
        Assert.Equal(inner.Count, cells.Count);
        Assert.All(cells, c => Assert.Equal("True", c["is_inner"]));

        var lamellae = ReadCsv(Path.Combine(_dir, "out", "lamellae.csv"));
        Assert.Equal(inner.Sum(c => c.Lamellae.Count), lamellae.Count);
        foreach (var l in lamellae)
        {
            var cell = inner.Single(c => c.Cid == int.Parse(l["cid"], CultureInfo.InvariantCulture));
            var lamella = cell.Lamellae[int.Parse(l["k"], CultureInfo.InvariantCulture) - 1];
            Assert.Equal((lamella.Center - cell.A) / cell.Rho, D(l["center_norm"]));
            Assert.Equal(lamella.Width / cell.Rho, D(l["width_norm"]));
            Assert.InRange(D(l["center_norm"]), 0, 1);
        }

        var local = ReadCsv(Path.Combine(_dir, "out", "cells_local.csv"));
        Assert.All(local, c => Assert.Equal(D(c["twinning_propensity"]) - D(c["twinning_threshold"]), D(c["prop_margin"])));
    }

    [Fact]
    public void AllCellsOptionIncludesBoundaryGrains()
    {
        var run = RunData.Load(RunMedium("all").ResultsFile);
        TableExport.Write([run], Path.Combine(_dir, "out"), includeAllCells: true);
        Assert.Equal(run.Cells.Count, ReadCsv(Path.Combine(_dir, "out", "cells.csv")).Count);
    }

    // results.json from runs without a manifest (e.g. produced by the Python code).
    [Fact]
    public void RunsWithoutManifestHaveBlankMetadata()
    {
        var bare = Path.Combine(_dir, "legacy", "simulation0005");
        Directory.CreateDirectory(bare);
        File.Copy(RepoPaths.Fixture("parity", "csharp_seed42_tiny.json"), Path.Combine(bare, "results.json"));

        var runs = RunDiscovery.Find([Path.Combine(_dir, "legacy")]);
        TableExport.Write(runs, Path.Combine(_dir, "out"));

        var row = Assert.Single(ReadCsv(Path.Combine(_dir, "out", "runs.csv")));
        Assert.Equal("simulation0005", row["run"]);
        Assert.Equal("", row["eps"]);
        Assert.Equal("", row["seed"]);
    }
}
