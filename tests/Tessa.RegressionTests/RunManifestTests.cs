using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Tessa.Config;
using Tessa.Infra;
using Tessa.RegressionTests.Support;
using Tessa.Runner;

namespace Tessa.RegressionTests;

// run.json, progress reporting and cancellation of a full pipeline run.
public sealed class RunManifestTests : IDisposable
{
    private readonly string _target = Directory.CreateTempSubdirectory("tessa-manifest-").FullName;

    public void Dispose() => Directory.Delete(_target, recursive: true);

    private static AppConfig TinyConfig() =>
        ConfigLoader.LoadConfig(Path.Combine(RepoPaths.Root, "examples", "tiny", "config.json"));

    private RunResult RunTiny(AppConfig config, string runId, IProgress<PipelineProgress>? progress = null,
        CancellationToken cancellationToken = default) =>
        Pipeline.Run(new PipelineRequest
        {
            Config = config,
            Workspace = Filesystem.CreateRunWorkspace(_target, runsInSubdir: false, runIdOverride: runId),
            Seed = 42,
            Neper = new StubNeperRunner(),
        }, progress, cancellationToken);

    [Fact]
    public void ManifestDescribesTheRun()
    {
        var config = TinyConfig();
        var result = RunTiny(config, "manifest");
        var manifest = JsonNode.Parse(File.ReadAllText(result.ManifestFile))!;

        Assert.Equal(Path.Combine(result.Workspace.WorkspaceDir, "run.json"), result.ManifestFile);
        Assert.Equal(1, manifest["schema_version"]!.GetValue<int>());
        Assert.Equal("manifest", manifest["run_id"]!.GetValue<string>());
        Assert.Equal(42, manifest["seed"]!.GetValue<int>());
        Assert.False(manifest["seed_was_random"]!.GetValue<bool>());
        Assert.Contains("+", manifest["tessa_version"]!.GetValue<string>()); // version + commit
        Assert.True(manifest["model"]!["is_reference_model"]!.GetValue<bool>());
        Assert.Equal(5, manifest["platform"]!["native_abi"]!.GetValue<int>());

        Assert.Equal("deterministic", manifest["solver"]!["backend"]!.GetValue<string>());
        Assert.Equal(5, manifest["counts"]!["cells"]!.GetValue<int>());
        Assert.Equal(result.LamellaCount, manifest["counts"]!["lamellae"]!.GetValue<int>());

        var stages = manifest["stages"]!.AsArray().Select(s => s!["stage"]!.GetValue<string>()).ToList();
        Assert.Equal(
            ["reading_inputs", "twinning_analysis", "feret_geometry", "placing_lamellae", "writing_results",
             "exact_geometry", "two_scale_tessellation"],
            stages);

        var geometry = manifest["geometry"]!;
        Assert.True(geometry["watertight"]!.GetValue<bool>());
        Assert.Equal(1.0, geometry["cube_volume"]!.GetValue<double>(), 12);
        foreach (var file in new[] { "nested.tess", "nested.vtu", "subcells.csv", "geometry_check.json" })
            Assert.True(File.Exists(Path.Combine(result.Workspace.ArtifactsDir, "geometry", file)), file);

        foreach (var input in manifest["inputs"]!.AsArray())
        {
            var path = input!["path"]!.GetValue<string>();
            var expected = Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
            Assert.Equal(expected, input["sha256"]!.GetValue<string>());
        }

        foreach (var (_, relative) in manifest["outputs"]!.AsObject())
        {
            var path = Path.Combine(result.Workspace.WorkspaceDir, relative!.GetValue<string>());
            Assert.True(File.Exists(path) || Directory.Exists(path), path);
        }
    }

    // The manifest's config section is a complete config file: running it again
    // reproduces the run exactly.
    [Fact]
    public void ManifestConfigReproducesTheRun()
    {
        var first = RunTiny(TinyConfig() with { Seed = null }, "first");
        var manifest = JsonNode.Parse(File.ReadAllText(first.ManifestFile))!;

        var configPath = Path.Combine(_target, "from-manifest.json");
        File.WriteAllText(configPath, manifest["config"]!.ToJsonString());
        var reloaded = ConfigLoader.LoadConfig(configPath);
        Assert.Equal(first.Seed, reloaded.Seed);

        var second = Pipeline.Run(new PipelineRequest
        {
            Config = reloaded,
            Workspace = Filesystem.CreateRunWorkspace(_target, runsInSubdir: false, runIdOverride: "second"),
            Seed = reloaded.Seed!.Value,
            Neper = new StubNeperRunner(),
        });

        Assert.Equal(File.ReadAllText(first.ResultsFile), File.ReadAllText(second.ResultsFile));
    }

    [Fact]
    public void NonDefaultModelOptionsAreRecorded()
    {
        var config = TinyConfig() with { Model = new ModelOptions { CanonicalNormalSign = true } };
        var manifest = JsonNode.Parse(File.ReadAllText(RunTiny(config, "model").ManifestFile))!;

        Assert.False(manifest["model"]!["is_reference_model"]!.GetValue<bool>());
        Assert.True(manifest["model"]!["canonical_normal_sign"]!.GetValue<bool>());
        Assert.True(manifest["config"]!["model"]!["canonical_normal_sign"]!.GetValue<bool>());
    }

    [Fact]
    public void ProgressVisitsEveryStageInOrder()
    {
        var reports = new List<PipelineProgress>();
        RunTiny(TinyConfig(), "progress", new ListProgress(reports));

        var stages = reports.Select(r => r.Stage).Distinct().ToList();
        Assert.Equal(Enum.GetValues<PipelineStage>(), stages);

        var placing = reports.Where(r => r.Stage == PipelineStage.PlacingLamellae).ToList();
        Assert.Equal(5, placing[^1].Completed);
        Assert.Equal(5, placing[^1].Total);
        Assert.True(reports.Select(r => r.OverallFraction).SequenceEqual(reports.Select(r => r.OverallFraction).Order()));
    }

    [Fact]
    public void CancelledRunStopsWithOperationCanceled()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => RunTiny(TinyConfig(), "cancelled", cancellationToken: cts.Token));
    }

    [Fact]
    public void CancellationDuringLamellaPlacementStopsTheRun()
    {
        using var cts = new CancellationTokenSource();
        var progress = new ListProgress([], p =>
        {
            if (p.Stage == PipelineStage.PlacingLamellae && p.Completed == 2) cts.Cancel();
        });

        Assert.ThrowsAny<OperationCanceledException>(
            () => RunTiny(TinyConfig(), "cancelled-midway", progress, cts.Token));
    }

    private sealed class ListProgress(List<PipelineProgress> reports, Action<PipelineProgress>? onReport = null)
        : IProgress<PipelineProgress>
    {
        public void Report(PipelineProgress value)
        {
            reports.Add(value);
            onReport?.Invoke(value);
        }
    }
}
