namespace Tessa.Infra;

public sealed class ProcessExecutionError : Exception
{
    public ProcessExecutionError(string message) : base(message) { }
}
