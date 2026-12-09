using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Tessa.Desktop.Services;

// Settings ▸ General ▸ Accent colour.
public enum AppAccent { Ink, Blue }

// Ink (the default): near-black is the only accent, so the colour on screen is the results'.
// Blue: Klein blue on links, the selected sidebar row and Fluent's own
// controls (checks, sliders, switches). Primary buttons keep the logo's navy gradient in
// both (PrimaryFillBrush in Tokens.axaml). Applied at once, no restart.
public static class AccentColors
{
    private static IResourceProvider? s_blue;

    private static readonly (Color Light, Color Dark) Ink = (Color.Parse("#1C1C1C"), Color.Parse("#F8F8F8"));
    private static readonly (Color Light, Color Dark) Blue = (Color.Parse("#002FA7"), Color.Parse("#2F5BEA"));

    public static void Apply(Application app, AppAccent accent)
    {
        s_blue ??= (IResourceProvider)AvaloniaXamlLoader.Load(new Uri("avares://Tessa/Theme/AccentBlue.axaml"));
        var merged = app.Resources.MergedDictionaries;
        merged.Remove(s_blue);
        // Merged dictionaries are searched last to first, so this one overrides Tokens.axaml.
        if (accent == AppAccent.Blue) merged.Add(s_blue);

        var (light, dark) = accent == AppAccent.Blue ? Blue : Ink;
        if (app.Styles.OfType<FluentTheme>().FirstOrDefault() is { } fluent)
        {
            if (fluent.Palettes.TryGetValue(ThemeVariant.Light, out var l)) l.Accent = light;
            if (fluent.Palettes.TryGetValue(ThemeVariant.Dark, out var d)) d.Accent = dark;
        }
    }
}
