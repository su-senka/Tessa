using Tessa.Cli;
using Tessa.Cli.Commands;
using Tessa.Config;
using Tessa.Neper;
using Xunit;

namespace Tessa.UnitTests;

public class CliTests
{
    // ── ArgParser ──────────────────────────────────────────────────────────

    [Fact]
    public void ArgParser_ParsesKeyValuePairs()
    {
        var flags = ArgParser.Parse(["--config", "foo.json", "--seed", "42"]);

        Assert.Equal("foo.json", ArgParser.GetString(flags, "--config"));
        Assert.Equal(42, ArgParser.GetInt(flags, "--seed"));
    }

    [Fact]
    public void ArgParser_BooleanFlagHasNullValue()
    {
        var flags = ArgParser.Parse(["--build"]);

        Assert.True(ArgParser.HasFlag(flags, "--build"));
        Assert.Null(ArgParser.GetString(flags, "--build"));
    }

    [Fact]
    public void ArgParser_MissingKeyReturnsNull()
    {
        var flags = ArgParser.Parse(["--config", "foo.json"]);

        Assert.Null(ArgParser.GetString(flags, "--seed"));
        Assert.False(ArgParser.HasFlag(flags, "--seed"));
    }

    [Fact]
    public void ArgParser_GetIntOnNonIntegerReturnsNull()
    {
        var flags = ArgParser.Parse(["--seed", "notanint"]);

        Assert.Null(ArgParser.GetInt(flags, "--seed"));
    }

    // ── RunCommand argument parsing ──────────────────────────────────────

    [Fact]
    public void RunCommand_ParseWorkdirPolicy_RunsSubdir()
    {
        var result = RunCommand.ParseWorkdirPolicy("runs_subdir");
        Assert.Equal(RunWorkdirPolicy.RunsSubdir, result);
    }

    [Fact]
    public void RunCommand_ParseWorkdirPolicy_TargetSubdir()
    {
        var result = RunCommand.ParseWorkdirPolicy("target_subdir");
        Assert.Equal(RunWorkdirPolicy.TargetSubdir, result);
    }

    [Fact]
    public void RunCommand_ParseWorkdirPolicy_NullReturnsNull()
    {
        Assert.Null(RunCommand.ParseWorkdirPolicy(null));
    }

    [Fact]
    public void RunCommand_ParseWorkdirPolicy_InvalidThrows()
    {
        Assert.Throws<ArgumentException>(() => RunCommand.ParseWorkdirPolicy("bad_value"));
    }

    [Fact]
    public void RunCommand_ParseSolverBackend_Deterministic()
    {
        var result = RunCommand.ParseSolverBackend("deterministic");
        Assert.Equal(SolverBackend.Deterministic, result);
    }

    [Fact]
    public void RunCommand_ParseSolverBackend_Annealing()
    {
        var result = RunCommand.ParseSolverBackend("annealing");
        Assert.Equal(SolverBackend.Annealing, result);
    }

    [Fact]
    public void RunCommand_ParseSolverBackend_NullReturnsNull()
    {
        Assert.Null(RunCommand.ParseSolverBackend(null));
    }

    [Fact]
    public void RunCommand_ParseSolverBackend_InvalidThrows()
    {
        Assert.Throws<ArgumentException>(() => RunCommand.ParseSolverBackend("sgd"));
    }

    [Fact]
    public void RunCommand_MissingConfig_ReturnsExitCode2()
    {
        var code = RunCommand.Handle([]);
        Assert.Equal(2, code);
    }

    // ── ValidateConfigCommand ─────────────────────────────────────────────

    [Theory]
    [InlineData("--seed", "abc")]
    [InlineData("--run-workdir-policy", "nested")]
    [InlineData("--solver-backend", "genetic")]
    public void RunCommand_InvalidOptionValue_ReturnsExitCode2(string option, string value)
    {
        var code = RunCommand.Handle(["--config", "does-not-matter.json", option, value]);
        Assert.Equal(2, code);
    }

    [Fact]
    public void ValidateConfigCommand_MissingConfig_ReturnsExitCode2()
    {
        var code = ValidateConfigCommand.Handle([]);
        Assert.Equal(2, code);
    }

    [Fact]
    public void ValidateConfigCommand_SolverBackendLabel_Deterministic()
    {
        Assert.Equal("deterministic", ValidateConfigCommand.SolverBackendLabel(SolverBackend.Deterministic));
    }

    [Fact]
    public void ValidateConfigCommand_SolverBackendLabel_Annealing()
    {
        Assert.Equal("annealing", ValidateConfigCommand.SolverBackendLabel(SolverBackend.Annealing));
    }

    [Fact]
    public void ValidateConfigCommand_WorkdirPolicyLabel_RunsSubdir()
    {
        Assert.Equal("runs_subdir", ValidateConfigCommand.WorkdirPolicyLabel(RunWorkdirPolicy.RunsSubdir));
    }

    [Fact]
    public void ValidateConfigCommand_WorkdirPolicyLabel_TargetSubdir()
    {
        Assert.Equal("target_subdir", ValidateConfigCommand.WorkdirPolicyLabel(RunWorkdirPolicy.TargetSubdir));
    }

    [Fact]
    public void ValidateConfigCommand_ValidConfig_ReturnsExitCode0()
    {
        // Walk up from the test assembly directory until we find examples/tiny/config.json.
        var dir = Path.GetDirectoryName(typeof(CliTests).Assembly.Location);
        while (dir is not null && !File.Exists(Path.Combine(dir, "examples", "tiny", "config.json")))
            dir = Path.GetDirectoryName(dir);

        if (dir is null)
            return; // repo layout changed — skip rather than error

        var configPath = Path.Combine(dir, "examples", "tiny", "config.json");
        var code = ValidateConfigCommand.Handle(["--config", configPath]);
        Assert.Equal(0, code);
    }

    // ── SampleOrientationsCommand ─────────────────────────────────────────

    [Fact]
    public void SampleOrientations_ParsesSeveralTextureComponents()
    {
        var components = SampleOrientationsCommand.ParseComponents("20, 10", "0 0 1;1 0 0", "1 1 1;1 1 0");
        Assert.Equal(2, components.Count);
        Assert.Equal(10, components[1].Kappa);
        Assert.Equal([1.0, 0, 0], components[1].U);
        Assert.Equal([1.0, 1, 0], components[1].V);
    }

    [Fact]
    public void SampleOrientations_MismatchedComponentsThrow()
    {
        Assert.Throws<ArgumentException>(() => SampleOrientationsCommand.ParseComponents("20,10", "0 0 1", "1 1 1"));
    }

    [Fact]
    public void SampleOrientations_MissingOutReturnsExitCode2()
    {
        Assert.Equal(2, SampleOrientationsCommand.Handle(["--neighbors", "M"]));
    }

    [Fact]
    public void SampleOrientations_WritesOneOrientationPerGrain()
    {
        var dir = Directory.CreateTempSubdirectory("tessa-sample-").FullName;
        try
        {
            var m = Path.Combine(dir, "M");
            File.WriteAllText(m, "1 1 0\n1 1 1\n0 1 1\n");
            var outPath = Path.Combine(dir, "ori");
            Assert.Equal(0, SampleOrientationsCommand.Handle(["--neighbors", m, "--out", outPath, "--kappa", "5"]));
            Assert.Equal(3, File.ReadAllLines(outPath).Length);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    // ── DoctorCommand ─────────────────────────────────────────────────────

    [Fact]
    public void DoctorCommand_EmitsAllChecks()
    {
        var checks = DoctorCommand.RunChecks();
        foreach (var name in new[] { "dotnet", "dotnet-compat", "native:tessa_voro", "tool:neper", "tool:cmake" })
            Assert.Contains(checks, c => c.Name == name);
    }

    [Fact]
    public void DoctorCommand_NativeLibraryIsLoaded()
    {
        var check = DoctorCommand.RunChecks().First(c => c.Name == "native:tessa_voro");
        Assert.Equal("ok", check.Status);
    }

    [Fact]
    public void DoctorCommand_DotNetVersionCheck_IsOk()
    {
        var checks = DoctorCommand.RunChecks();

        var dotnetCheck = checks.First(c => c.Name == "dotnet");
        Assert.Equal("ok", dotnetCheck.Status);

        var compatCheck = checks.First(c => c.Name == "dotnet-compat");
        Assert.Equal("ok", compatCheck.Status);
    }

    [Fact]
    public void DoctorCommand_NeperCheckReportsTheVersion()
    {
        var seven = DoctorCommand.NeperCheck("/opt/neper", _ => NeperVersion.Parse("7.0.1"));
        Assert.Equal("ok", seven.Status);
        Assert.Contains("version 7.0.1 (>= 7", seven.Detail);

        var four = DoctorCommand.NeperCheck("/opt/neper", _ => NeperVersion.Parse("4.10.2-22"));
        Assert.Equal("ok", four.Status);
        Assert.Contains("version 4.10.2-22 (< 7", four.Detail);

        Assert.Equal("warn", DoctorCommand.NeperCheck("/opt/neper", _ => null).Status);
        Assert.Equal("warn", DoctorCommand.NeperCheck(null, _ => throw new InvalidOperationException()).Status);
    }

    [Fact]
    public void DoctorCommand_HelpFlag_Returns0()
    {
        var code = DoctorCommand.Handle(["--help"]);
        Assert.Equal(0, code);
    }

    // ── CliApp dispatcher ─────────────────────────────────────────────────

    [Fact]
    public void CliApp_NoArgs_Returns2()
    {
        var code = CliApp.Run([]);
        Assert.Equal(2, code);
    }

    [Fact]
    public void CliApp_UnknownCommand_Returns2()
    {
        var code = CliApp.Run(["notacommand"]);
        Assert.Equal(2, code);
    }

    [Fact]
    public void CliApp_HelpFlag_Returns0()
    {
        var code = CliApp.Run(["--help"]);
        Assert.Equal(0, code);
    }
}
