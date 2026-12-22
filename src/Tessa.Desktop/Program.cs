using System.Globalization;
using Avalonia;
using Tessa.Design;
using Tessa.Design.Localization;
using Tessa.Desktop.Localization;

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
        Translations.Install();
        L.Use(L.Resolve(new Services.SettingsStore(App.SettingsPathOverride).Current.Language));
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = true })
            .WithDesignFonts()
            .LogToTrace();
}
