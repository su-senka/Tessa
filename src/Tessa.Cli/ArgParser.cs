namespace Tessa.Cli;

// Minimal "--key value" flag parser shared across all commands.
internal static class ArgParser
{
    // Parse "--key value" pairs; boolean flags (no value) are stored with a null value.
    internal static Dictionary<string, string?> Parse(string[] args)
    {
        var flags = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (int i = 0; i < args.Length; i++)
        {
            if (!args[i].StartsWith("--"))
                continue;

            var key = args[i];
            var nextIsValue = i + 1 < args.Length && !args[i + 1].StartsWith("--");
            flags[key] = nextIsValue ? args[++i] : null;
        }
        return flags;
    }

    internal static string? GetString(IReadOnlyDictionary<string, string?> flags, string key) =>
        flags.TryGetValue(key, out var v) ? v : null;

    internal static int? GetInt(IReadOnlyDictionary<string, string?> flags, string key)
    {
        var v = GetString(flags, key);
        return v is not null && int.TryParse(v, System.Globalization.NumberStyles.Integer,
            System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    internal static bool HasFlag(IReadOnlyDictionary<string, string?> flags, string key) =>
        flags.ContainsKey(key);
}
