namespace Tessa.Infra;

public sealed class TessellationParseError : Exception
{
    public TessellationParseError(string message) : base(message) { }
    public TessellationParseError(string message, Exception inner) : base(message, inner) { }
}
