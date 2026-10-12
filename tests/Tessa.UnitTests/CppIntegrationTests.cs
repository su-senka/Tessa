using System.IO;
using Tessa.CppIntegration;
using Xunit;

namespace Tessa.UnitTests;

public class CppIntegrationTests
{
    private static string SolutionRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Tessa.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("Cannot locate solution root");
    }

    // ---- discovery ----

    [Fact]
    public void DiscoverFeretToolsFindsPrebuiltBinaries()
    {
        var disc = FeretBuilder.DiscoverFeretTools(SolutionRoot());
        Assert.NotNull(disc.Feret);
        Assert.NotNull(disc.FeretTiny);
        Assert.True(File.Exists(disc.Feret));
        Assert.True(File.Exists(disc.FeretTiny));
    }

    [Fact]
    public void DiscoverFeretToolsSourcePathsAreSet()
    {
        var disc = FeretBuilder.DiscoverFeretTools(SolutionRoot());
        Assert.True(File.Exists(disc.CmakeLists));
        Assert.True(File.Exists(disc.FeretSource));
        Assert.True(File.Exists(disc.FeretTinySource));
        Assert.True(File.Exists(disc.FeretCommonHeader));
    }

    [Fact]
    public void DiscoverFeretToolsCppSrcDirPointsToNativeCpp()
    {
        var disc = FeretBuilder.DiscoverFeretTools(SolutionRoot());
        Assert.EndsWith(Path.Combine("native", "cpp"), disc.CppSrcDir);
    }

    [Fact]
    public void EnvOverrideRedirectsFeret()
    {
        var disc = FeretBuilder.DiscoverFeretTools(SolutionRoot());
        var realPath = disc.Feret!;

        // Point TESSA_FERET at the already-built binary — override should be respected.
        var env = new Dictionary<string, string> { ["TESSA_FERET"] = realPath };
        var discViaEnv = FeretBuilder.DiscoverFeretTools(SolutionRoot(), env);
        Assert.Equal(realPath, discViaEnv.Feret);
    }

    [Fact]
    public void EnvOverrideWithNonExistentPathFallsThrough()
    {
        var env = new Dictionary<string, string>
        {
            ["TESSA_FERET"] = "/nonexistent/Feret",
            ["TESSA_FERET_TINY"] = "/nonexistent/Feret_tiny",
        };
        // Should fall through to native/cpp/bin and still find the pre-built binaries.
        var disc = FeretBuilder.DiscoverFeretTools(SolutionRoot(), env);
        Assert.NotNull(disc.Feret);
        Assert.NotNull(disc.FeretTiny);
    }

    // ---- readiness checks ----

    [Fact]
    public void BuildReadinessHasNoErrorsWithPrebuiltState()
    {
        var checks = FeretBuilder.CheckFeretBuildReadiness(SolutionRoot());
        var errors = checks.Where(c => c.Status == "error").ToList();
        Assert.Empty(errors);
    }

    [Fact]
    public void BuildReadinessBinariesAreOk()
    {
        var checks = FeretBuilder.CheckFeretBuildReadiness(SolutionRoot());
        var feretCheck = checks.Single(c => c.Name == "cpp:binary:Feret");
        var tinyCheck = checks.Single(c => c.Name == "cpp:binary:Feret_tiny");
        Assert.Equal("ok", feretCheck.Status);
        Assert.Equal("ok", tinyCheck.Status);
    }

    [Fact]
    public void BuildReadinessSourceFilesAreOk()
    {
        var checks = FeretBuilder.CheckFeretBuildReadiness(SolutionRoot());
        foreach (var name in new[]
        {
            "cpp:source:feret_full.cpp",
            "cpp:source:feret_bounded.cpp",
            "cpp:source:feret_common.hpp",
        })
        {
            Assert.Equal("ok", checks.Single(c => c.Name == name).Status);
        }
    }

    // ---- runner ----

    [Fact]
    public void RunFeretWithNoArgsExitsNonZeroButBinaryRuns()
    {
        // Feret exits with non-zero (prints usage) when given no args.
        // This confirms the binary is invocable via RunFeret.
        var disc = FeretBuilder.DiscoverFeretTools(SolutionRoot());
        var ex = Assert.Throws<Tessa.Infra.ProcessExecutionException>(
            () => FeretRunner.RunFeret(disc.Feret!, []));
        // Error message must mention the binary name
        Assert.Contains("Feret", ex.Message);
    }

    [Fact]
    public void RunFeretTinyWithNoArgsExitsNonZeroButBinaryRuns()
    {
        var disc = FeretBuilder.DiscoverFeretTools(SolutionRoot());
        var ex = Assert.Throws<Tessa.Infra.ProcessExecutionException>(
            () => FeretRunner.RunFeret(disc.FeretTiny!, []));
        Assert.Contains("Feret_tiny", ex.Message);
    }

    [Fact]
    public void ResolveExecutableFromProjectRootFindsFeretByName()
    {
        var path = FeretRunner.ResolveExecutable("Feret", SolutionRoot());
        Assert.True(File.Exists(path));
        Assert.Contains("Feret", path);
    }

    [Fact]
    public void ResolveExecutableFromAbsolutePathReturnsImmediately()
    {
        var disc = FeretBuilder.DiscoverFeretTools(SolutionRoot());
        var resolved = FeretRunner.ResolveExecutable(disc.Feret!, projectRoot: null);
        Assert.Equal(disc.Feret, resolved);
    }

    [Fact]
    public void ResolveExecutableUnknownNameThrows()
    {
        Assert.Throws<FileNotFoundException>(
            () => FeretRunner.ResolveExecutable("NoSuchBinary_xyz", projectRoot: null));
    }
}
