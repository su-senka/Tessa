using Tessa.Cli;
using Tessa.Cli.Commands;
using Tessa.Config;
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

    // ── DoctorCommand ─────────────────────────────────────────────────────

    [Fact]
    public void DoctorCommand_MissingProjectRoot_EmitsChecks()
    {
        // Use a temp dir so Feret binary checks produce warn rather than erroring.
        var tmp = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tmp);
        try
        {
            var checks = DoctorCommand.RunChecks(tmp);
            Assert.NotEmpty(checks);
            Assert.Contains(checks, c => c.Name == "dotnet");
            Assert.Contains(checks, c => c.Name == "dotnet-compat");
            Assert.Contains(checks, c => c.Name == "tool:neper");
        }
        finally
        {
            Directory.Delete(tmp, recursive: true);
        }
    }

    [Fact]
    public void DoctorCommand_DotNetVersionCheck_IsOk()
    {
        var checks = DoctorCommand.RunChecks(Environment.CurrentDirectory);

        var dotnetCheck = checks.First(c => c.Name == "dotnet");
        Assert.Equal("ok", dotnetCheck.Status);

        var compatCheck = checks.First(c => c.Name == "dotnet-compat");
        Assert.Equal("ok", compatCheck.Status);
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
