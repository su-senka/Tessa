namespace Tessa.Infra;

public sealed record ProcessResult(
    string[] Args,
    int ExitCode,
    string Stdout,
    string Stderr);
