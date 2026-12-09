using System.Globalization;
using Avalonia;
using Avalonia.Media;

namespace Tessa.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Numbers are shown and parsed with a decimal point, as in configs and the CLI.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        // The interface language is fixed for the session (before any view is built).
        Localization.L.Use(Localization.L.Resolve(new Services.SettingsStore(App.SettingsPathOverride).Current.Language));
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    // Inter, bundled with the app, on every platform. The macOS system font as Skia draws it
    // keeps its display spacing at text sizes, so small letters run together ("rn" reads as
    // "m"); Inter is drawn for screens at 11–13 px, has the Czech carons (Skia's default,
    // Helvetica, drops them) and looks the same on Linux and Windows. Glyphs Inter lacks
    // (⌘, ⌥) come from the system fonts.
    public static AppBuilder WithTessaFonts(this AppBuilder builder) =>
        builder.WithInterFont().With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" });

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = true })
            .WithTessaFonts()
            .LogToTrace();
}
