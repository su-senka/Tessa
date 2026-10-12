namespace Tessa.Microstructure;

public sealed class MicrostructureException : Exception
{
    public MicrostructureException() { }
    public MicrostructureException(string message) : base(message) { }
    public MicrostructureException(string message, Exception inner) : base(message, inner) { }
}
