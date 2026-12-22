using Tessa.Design.Localization;

namespace Tessa.Desktop.Localization;

// Tessa's Czech catalog (Localization/cs.json, embedded) for the shared localisation helper L.
public static class Translations
{
    private static Dictionary<string, string>? s_czech;

    public static IReadOnlyDictionary<string, string> Czech =>
        s_czech ??= L.LoadCatalog(typeof(Translations).Assembly, "Tessa.Desktop.Localization.cs.json");

    // Before any view is built (Program.Main, the test session).
    public static void Install() => L.Configure(() => Czech);
}
