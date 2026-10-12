namespace Tessa.CppIntegration;

public sealed class CppBuildError : Exception
{
    public CppBuildError(string message) : base(message) { }
    public CppBuildError(string message, Exception inner) : base(message, inner) { }
}
