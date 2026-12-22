using System.Net;
using System.Text.RegularExpressions;
using Tessa.Design.Localization;
using Tessa.Desktop.Localization;
using Tessa.Studies;

namespace Tessa.Desktop.Tests;

// The Czech translation (Localization/cs.json) must cover every interface string and only those,
// with the same placeholders as the English text.
public partial class LocalizationTests
{
    private static string Desktop => Path.Combine(Headless.RepoRoot, "src", "Tessa.Desktop");

    // English texts the app translates: L.T/L.F/L.P literals, {l:T '…'} in XAML, and the
    // progress messages and metric titles that come from the libraries.
    private static HashSet<string> InterfaceStrings()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in Directory.EnumerateFiles(Desktop, "*.cs", SearchOption.AllDirectories).Where(Source))
        {
            var text = File.ReadAllText(file);
            foreach (Match m in CallLiteral().Matches(text)) keys.Add(Regex.Unescape(m.Groups["s"].Value));
            foreach (Match m in ContextCall().Matches(text)) keys.Add($"{Regex.Unescape(m.Groups[1].Value)} [{m.Groups[2].Value}]");
        }
        foreach (var file in Directory.EnumerateFiles(Desktop, "*.axaml", SearchOption.AllDirectories).Where(Source))
            foreach (Match m in XamlLiteral().Matches(File.ReadAllText(file)))
                keys.Add(WebUtility.HtmlDecode(m.Groups[1].Value) + (m.Groups[2].Success ? $" [{m.Groups[2].Value}]" : ""));
        var pipeline = File.ReadAllText(Path.Combine(Headless.RepoRoot, "src", "Tessa.Runner", "Pipeline.cs"));
        foreach (Match m in StageMessage().Matches(pipeline)) keys.Add(m.Groups[1].Value);
        var generator = File.ReadAllText(Path.Combine(Headless.RepoRoot, "src", "Tessa.Microstructure", "PglTessellation.cs"));
        foreach (Match m in GeneratorMessage().Matches(generator)) keys.Add(m.Groups[1].Value);
        foreach (var metric in StudySummary.Metrics) keys.Add(metric.Title);
        return keys;
    }

    private static bool Source(string path) =>
        !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal) &&
        !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

    [Fact]
    public void EveryInterfaceStringHasACzechTranslation()
    {
        var keys = InterfaceStrings();
        Assert.True(keys.Count > 500, $"only {keys.Count} strings found; did the extraction break?");
        Assert.Empty(keys.Where(k => !Translations.Czech.ContainsKey(k)).Order());
    }

    [Fact]
    public void TheCzechTranslationHasNoUnusedEntries()
    {
        var keys = InterfaceStrings();
        Assert.Empty(Translations.Czech.Keys.Where(k => !keys.Contains(k)).Order());
    }

    [Fact]
    public void TranslationsKeepThePlaceholders()
    {
        static string Placeholders(string s) => string.Join(" ", Placeholder().Matches(s).Select(m => m.Value).Order());
        foreach (var (english, czech) in Translations.Czech)
        {
            var expected = Placeholders(english.Split('|')[^1]);
            foreach (var form in czech.Split('|'))
                Assert.True(Placeholders(form) == expected, $"\"{form}\" has {Placeholders(form)}, \"{english}\" has {expected}");
        }
    }

    [Fact]
    public void PluralFormsFollowTheCount()
    {
        const string czech = "{0} buňka|{0} buňky|{0} buněk";
        Assert.Equal("{0} buňka", L.Plural(czech, 1, "cs"));
        Assert.Equal("{0} buňky", L.Plural(czech, 3, "cs"));
        Assert.Equal("{0} buněk", L.Plural(czech, 5, "cs"));
        Assert.Equal("{0} buněk", L.Plural(czech, 0, "cs"));
        Assert.Equal("{0} buněk", L.Plural(czech, 22, "cs"));
        // Two Czech forms: 1, then everything else.
        Assert.Equal("z {1} běhů", L.Plural("z {1} běhu|z {1} běhů", 4, "cs"));
        Assert.Equal("{0} cell", L.Plural("{0} cell|{0} cells", 1, "en"));
        Assert.Equal("{0} cells", L.Plural("{0} cell|{0} cells", 2, "en"));
        Assert.Equal("{0} inner", L.Plural("{0} inner", 7, "en"));
    }

    [Fact]
    public void EnglishIsTheDefault()
    {
        Assert.Equal("en", L.Resolve(AppLanguage.English));
        Assert.Equal("cs", L.Resolve(AppLanguage.Czech));
        Assert.Contains(L.Resolve(AppLanguage.System), new[] { "en", "cs" });
        // Tests never switch the language, so the app's text is the English key.
        Assert.Equal("Twinned grains", L.T("Twinned grains"));
        Assert.Equal("3 cells", L.P(3, "{0} cell|{0} cells"));
    }

    // A package's TESSA_LANG decides what System means; an explicit choice still wins, and
    // anything but cs or en is ignored.
    [Fact]
    public void ThePackageLanguageVariableOverridesTheSystemOnly()
    {
        var saved = Environment.GetEnvironmentVariable(Translations.LanguageVariable);
        try
        {
            Translations.Install();
            Environment.SetEnvironmentVariable(Translations.LanguageVariable, "cs");
            Assert.Equal("cs", L.Resolve(AppLanguage.System));
            Assert.Equal("en", L.Resolve(AppLanguage.English));
            Environment.SetEnvironmentVariable(Translations.LanguageVariable, "en");
            Assert.Equal("en", L.Resolve(AppLanguage.System));
            Assert.Equal("cs", L.Resolve(AppLanguage.Czech));
            Environment.SetEnvironmentVariable(Translations.LanguageVariable, "de");
            Assert.Equal(L.SystemLanguage(), L.Resolve(AppLanguage.System));
        }
        finally
        {
            Environment.SetEnvironmentVariable(Translations.LanguageVariable, saved);
        }
    }

    // The literal of L.T("…"), L.F("…", …) or L.P(count, "…", …).
    [GeneratedRegex(@"\bL\.(?:T|F)\(\s*""(?<s>(?:[^""\\]|\\.)*)""|\bL\.P\([^,]+,\s*""(?<s>(?:[^""\\]|\\.)*)""")]
    private static partial Regex CallLiteral();

    // L.T("Run", "verb"): the key is "Run [verb]".
    [GeneratedRegex(@"\bL\.T\(\s*""((?:[^""\\]|\\.)*)"",\s*""([^""]+)""\)")]
    private static partial Regex ContextCall();

    [GeneratedRegex(@"\{l:T '([^']*)'(?:, Context=(\w+))?\}")]
    private static partial Regex XamlLiteral();

    [GeneratedRegex(@"(?:BeginStage|new PipelineProgress)\(PipelineStage\.\w+, ""([^""]+)""")]
    private static partial Regex StageMessage();

    [GeneratedRegex(@"new PglProgress\(""([^""]+)""")]
    private static partial Regex GeneratorMessage();

    [GeneratedRegex(@"\{\d+(?::[^}]*)?\}")]
    private static partial Regex Placeholder();
}
