using System.Globalization;
using Avalonia;

namespace Tessa.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Numbers are shown and parsed with a decimal point, as in configs and the CLI.
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .With(new MacOSPlatformOptions { ShowInDock = true })
            .LogToTrace();
}
