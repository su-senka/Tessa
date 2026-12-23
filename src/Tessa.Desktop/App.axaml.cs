using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Tessa.Design.Theme;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;
using Tessa.Desktop.Views;

namespace Tessa.Desktop;

public partial class App : Application
{
    private MainWindowViewModel? Main =>
        (ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow?.DataContext as MainWindowViewModel;

    public SettingsStore Settings { get; private set; } = null!;

    // Tests point settings at a temporary file so they never touch the user's settings.
    public static string? SettingsPathOverride { get; set; }

    // The test session builds the app without Program.Main.
    static App() => Localization.Translations.Install();

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Settings = new SettingsStore(SettingsPathOverride);
        DesignTheme.Install(this);
        DesignTheme.ApplyAppearance(this, Settings.Current.Appearance);
        TextSize.Apply(this, Settings.Current.TextSize);
        Rendering.Colormaps.Scalar = Settings.Current.ScalarColormap;

        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var main = new MainWindowViewModel(Settings);
            desktop.MainWindow = new MainWindow { DataContext = main };
            desktop.Exit += (_, _) => main.Dispose();
        }
        base.OnFrameworkInitializationCompleted();
    }

    private void OnAbout(object? sender, EventArgs e) => Main?.ShowAboutCommand.Execute(null);

    private void OnSettings(object? sender, EventArgs e) => Main?.ShowSettingsCommand.Execute(null);
}
