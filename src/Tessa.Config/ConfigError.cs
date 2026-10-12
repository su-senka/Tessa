namespace Tessa.Config;

public sealed class ConfigError : Exception
{
    public ConfigError(string message) : base(message) { }
    public ConfigError(string message, Exception inner) : base(message, inner) { }
}
