namespace Tessa.CppIntegration;

public sealed class CppBuildException : Exception
{
    public CppBuildException(string message) : base(message) { }
    public CppBuildException(string message, Exception inner) : base(message, inner) { }
}
