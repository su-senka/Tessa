using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;

namespace Tessa.Desktop.Localization;

// The app's language: System (macOS's preferred language, else .NET's UI culture), English or
// Czech. Set once at startup (Settings ▸ General; a change takes effect after a restart).
public enum AppLanguage { System, English, Czech }

// Translations, gettext-style: the English text is the key and Localization/cs.json maps it
// to Czech. Missing entries fall back to English (a test checks there are none). Numbers are
// formatted with the invariant culture: the decimal point stays, as in configs and the CLI.
//
// Czech plurals have three forms (1 buňka, 2–4 buňky, 5 buněk): an entry used with P lists
// them separated by '|'.
public static class L
{
    private static IReadOnlyDictionary<string, string>? s_table;

    // "en" or "cs".
    public static string Language { get; private set; } = "en";

    public static void Use(string language)
    {
        Language = language == "cs" ? "cs" : "en";
        s_table = Language == "cs" ? Czech : null;
    }

    public static string Resolve(AppLanguage preference) => preference switch
    {
        AppLanguage.English => "en",
        AppLanguage.Czech => "cs",
        _ => SystemLanguage(),
    };

    public static string T(string english) =>
        s_table is { } table && table.TryGetValue(english, out var text) ? text : english;

    // One English word with two meanings ("Run" the verb and the noun): the translation's key
    // names the meaning, "Run [verb]"; English shows the word.
    public static string T(string english, string context) =>
        s_table is { } table && table.TryGetValue($"{english} [{context}]", out var text) ? text : english;

    public static string F(string format, params object?[] args) =>
        string.Format(CultureInfo.InvariantCulture, T(format), args);

    // A count with its plural form; args default to the count itself ({0}).
    public static string P(long count, string format, params object?[] args) =>
        string.Format(CultureInfo.InvariantCulture, Plural(T(format), count, Language), args.Length == 0 ? [count] : args);

    // The form of "one|few|many" (Czech: 1, 2–4, else; with two forms 2–4 takes the second) or
    // "one|other" (English) for a count.
    internal static string Plural(string text, long count, string language)
    {
        if (!text.Contains('|')) return text;
        var forms = text.Split('|');
        return forms[language == "cs"
            ? count == 1 ? 0 : count is >= 2 and <= 4 ? Math.Min(1, forms.Length - 1) : forms.Length - 1
            : count == 1 ? 0 : forms.Length - 1];
    }

    private static IReadOnlyDictionary<string, string>? s_czech;

    public static IReadOnlyDictionary<string, string> Czech => s_czech ??= Load("cs");

    private static Dictionary<string, string> Load(string language)
    {
        using var stream = typeof(L).Assembly.GetManifestResourceStream($"Tessa.Desktop.Localization.{language}.json")
            ?? throw new InvalidOperationException($"No {language}.json translation resource.");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(stream)
            ?? throw new InvalidOperationException($"{language}.json is empty.");
    }

    internal static string SystemLanguage()
    {
        var preferred = OperatingSystem.IsMacOS() ? MacPreferredLanguage() : null;
        preferred ??= CultureInfo.CurrentUICulture.Name;
        return preferred.StartsWith("cs", StringComparison.OrdinalIgnoreCase) ? "cs" : "en";
    }

    // The first of macOS's preferred languages (System Settings ▸ General ▸ Language & Region);
    // apps started from Finder get no LANG, so .NET's UI culture doesn't reflect it.
    private static string? MacPreferredLanguage()
    {
        try
        {
            var array = CFLocaleCopyPreferredLanguages();
            if (array == IntPtr.Zero) return null;
            try
            {
                if (CFArrayGetCount(array) == 0) return null;
                var text = CFArrayGetValueAtIndex(array, 0);
                var buffer = new byte[64];
                return CFStringGetCString(text, buffer, buffer.Length, 0x08000100 /* UTF-8 */)
                    ? System.Text.Encoding.UTF8.GetString(buffer).TrimEnd('\0')
                    : null;
            }
            finally
            {
                CFRelease(array);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    [DllImport(CoreFoundation)] private static extern IntPtr CFLocaleCopyPreferredLanguages();
    [DllImport(CoreFoundation)] private static extern long CFArrayGetCount(IntPtr array);
    [DllImport(CoreFoundation)] private static extern IntPtr CFArrayGetValueAtIndex(IntPtr array, long index);
    [DllImport(CoreFoundation)] [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool CFStringGetCString(IntPtr text, byte[] buffer, long size, uint encoding);
    [DllImport(CoreFoundation)] private static extern void CFRelease(IntPtr value);
}
