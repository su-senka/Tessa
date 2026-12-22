using Avalonia;
using Avalonia.Headless;
using Tessa.Design;
using Tessa.Desktop;

namespace Tessa.Desktop.Tests;

// One headless Avalonia session (real Skia rendering) shared by the UI tests.
public static class Headless
{
    private static readonly Lazy<HeadlessUnitTestSession> Session = new(() =>
    {
        App.SettingsPathOverride = Path.Combine(Path.GetTempPath(), $"tessa-test-settings-{Environment.ProcessId}.json");
        // As Program.Main does for the app.
        System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        return HeadlessUnitTestSession.StartNew(typeof(Headless));
    });

    // Entry point used by HeadlessUnitTestSession.
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseSkia()
            .WithDesignFonts()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

    public static Task Run(Action action) => Session.Value.Dispatch(action, CancellationToken.None);

    public static Task<T> Run<T>(Func<T> action) => Session.Value.Dispatch(action, CancellationToken.None);

    public static Task RunAsync(Func<Task> action) => Session.Value.Dispatch(action, CancellationToken.None);

    public static string RepoRoot
    {
        get
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
                if (File.Exists(Path.Combine(dir.FullName, "Tessa.slnx"))) return dir.FullName;
            throw new InvalidOperationException("Repository root not found.");
        }
    }
}
