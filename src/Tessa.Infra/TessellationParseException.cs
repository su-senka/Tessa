namespace Tessa.Infra;

public sealed class TessellationParseException : Exception
{
    public TessellationParseException(string message) : base(message) { }
    public TessellationParseException(string message, Exception inner) : base(message, inner) { }
}
