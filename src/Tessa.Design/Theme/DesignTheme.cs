using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;

namespace Tessa.Design.Theme;

// Wires the shared look into an app. The app's App.axaml merges, in this order,
//
//   avares://Tessa.Design/Theme/Tokens.axaml   surfaces, text, status hues, radii
//   avares://Tessa.Design/Theme/Icons.axaml    the icon set
//   its own accent dictionary                  the accent contract below
//
// adds FluentTheme and then avares://Tessa.Design/Theme/Styles.axaml to its styles, and calls
// Install once the framework is up.
//
// The accent contract: the app's dictionary defines these keys in both its Light and Dark theme
// dictionaries (Install checks):
//   AccentColor      the accent as a Color (Fluent's checks, sliders and switches take it)
//   AccentBrush      fills: the primary button, progress, the selected segment's mark
//   OnAccentBrush    text and icons on AccentBrush (>= 4.5:1)
//   AccentTextBrush  the accent as text and lines on the app's surfaces: links, selection
//   AccentSoftBrush  a quiet tint of the accent behind selected table rows
// Settings ▸ General ▸ Appearance. Dark is the default: chrome recedes behind the results.
public enum AppAppearance { Dark, Light, System }

public static class DesignTheme
{
    public static readonly IReadOnlyList<string> AccentKeys =
        ["AccentColor", "AccentBrush", "OnAccentBrush", "AccentTextBrush", "AccentSoftBrush"];

    public static void Install(Application app)
    {
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            foreach (var key in AccentKeys)
                if (!app.TryGetResource(key, variant, out _))
                    throw new InvalidOperationException($"The app's accent dictionary has no {key} for {variant}.");
        SyncFluentAccent(app);
        FollowContrastPreference(app);
    }

    // Applied at once, no restart.
    public static void ApplyAppearance(Application app, AppAppearance appearance) =>
        app.RequestedThemeVariant = appearance switch
        {
            AppAppearance.Light => ThemeVariant.Light,
            AppAppearance.System => ThemeVariant.Default,
            _ => ThemeVariant.Dark,
        };

    // Fluent's own controls take the app's accent in both appearances (the app declares a
    // Light and a Dark ColorPaletteResources in its FluentTheme).
    private static void SyncFluentAccent(Application app)
    {
        if (app.Styles.OfType<FluentTheme>().FirstOrDefault() is not { } fluent) return;
        foreach (var variant in new[] { ThemeVariant.Light, ThemeVariant.Dark })
        {
            if (!app.TryGetResource("AccentColor", variant, out var value) || value is not Color color) continue;
            if (fluent.Palettes.TryGetValue(variant, out var palette)) palette.Accent = color;
        }
    }

    // Increase Contrast: stronger separators, borders and secondary text (both appearances).
    private static void FollowContrastPreference(Application app)
    {
        if (app.PlatformSettings is not { } platform) return;

        void Apply()
        {
            bool high = platform.GetColorValues().ContrastPreference == ColorContrastPreference.High;
            if (!high)
            {
                foreach (var key in HighContrastKeys) app.Resources.Remove(key);
                return;
            }
            bool dark = app.ActualThemeVariant == ThemeVariant.Dark;
            app.Resources["SeparatorBrush"] = new SolidColorBrush(Color.Parse(dark ? "#6E7078" : "#6E6E73"));
            app.Resources["HairlineBrush"] = new SolidColorBrush(Color.Parse(dark ? "#8E9098" : "#6E6E73"));
            app.Resources["GroupBorderBrush"] = new SolidColorBrush(Color.Parse(dark ? "#8E9098" : "#6E6E73"));
            app.Resources["FieldBorderBrush"] = new SolidColorBrush(Color.Parse(dark ? "#AEB0B6" : "#48484A"));
            app.Resources["TextSecondaryBrush"] = new SolidColorBrush(Color.Parse(dark ? "#D1D2D6" : "#3A3A3C"));
            app.Resources["TextTertiaryBrush"] = new SolidColorBrush(Color.Parse(dark ? "#C4C6CC" : "#48484A"));
        }

        Apply();
        platform.ColorValuesChanged += (_, _) => Apply();
        app.ActualThemeVariantChanged += (_, _) => Apply();
    }

    private static readonly string[] HighContrastKeys =
        ["SeparatorBrush", "HairlineBrush", "GroupBorderBrush", "FieldBorderBrush", "TextSecondaryBrush", "TextTertiaryBrush"];
}
