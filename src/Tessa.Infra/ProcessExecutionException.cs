namespace Tessa.Infra;

public sealed class ProcessExecutionException : Exception
{
    public ProcessExecutionException(string message) : base(message) { }
}
