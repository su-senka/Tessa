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

    // On macOS the default font would be Helvetica (Skia's default), which draws Č, Ř, Š and Ž
    // without the caron; the system font is what native apps use anyway.
    public static FontManagerOptions FontOptions => OperatingSystem.IsMacOS()
        ? new FontManagerOptions { DefaultFamilyName = ".AppleSystemUIFont" }
        : new FontManagerOptions();

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = true })
            .With(FontOptions)
            .LogToTrace();
}
