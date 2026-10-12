namespace Tessa.Config;

public sealed class ConfigValidationError : Exception
{
    public IReadOnlyList<string> Errors { get; }

    public ConfigValidationError(IReadOnlyList<string> errors)
        : base(string.Join("; ", errors))
    {
        Errors = errors;
    }
}
