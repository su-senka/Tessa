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
            var nextIsValue = !IsSwitch(key) && i + 1 < args.Length && !args[i + 1].StartsWith("--");
            flags[key] = nextIsValue ? args[++i] : null;
        }
        return flags;
    }

    // Arguments that are neither flags nor flag values (e.g. input paths).
    internal static List<string> Positional(string[] args)
    {
        var result = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--", StringComparison.Ordinal))
            {
                if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal) && !IsSwitch(args[i]))
                    i++;
                continue;
            }
            result.Add(args[i]);
        }
        return result;
    }

    // Flags that never take a value.
    private static bool IsSwitch(string flag) =>
        flag is "--help" or "--all-cells" or "--no-neper" or "--moving-average" or "--build" or "--no-improve"
            or "--laminate-voxels" or "--grains" or "--contacts" or "--rotated";

    // All values of a repeatable flag, e.g. --run a --run b.
    internal static List<string> GetAll(string[] args, string key)
    {
        var values = new List<string>();
        for (int i = 0; i + 1 < args.Length; i++)
            if (args[i] == key && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                values.Add(args[++i]);
        return values;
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
