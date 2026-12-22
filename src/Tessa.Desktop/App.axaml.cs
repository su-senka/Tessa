using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Platform;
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

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        Settings = new SettingsStore(SettingsPathOverride);
        FollowContrastPreference();
        AccentColors.Apply(this, Settings.Current.Accent);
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

    // Increase Contrast: stronger separators, borders and secondary text (both appearances).
    private void FollowContrastPreference()
    {
        if (PlatformSettings is not { } platform) return;

        void Apply()
        {
            bool high = platform.GetColorValues().ContrastPreference == ColorContrastPreference.High;
            if (!high)
            {
                foreach (var key in HighContrastKeys) Resources.Remove(key);
                return;
            }
            bool dark = ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark;
            Resources["SeparatorBrush"] = new SolidColorBrush(Color.Parse(dark ? "#8E8E93" : "#6E6E73"));
            Resources["GroupBorderBrush"] = new SolidColorBrush(Color.Parse(dark ? "#8E8E93" : "#6E6E73"));
            Resources["FieldBorderBrush"] = new SolidColorBrush(Color.Parse(dark ? "#AEAEB2" : "#48484A"));
            Resources["TextSecondaryBrush"] = new SolidColorBrush(Color.Parse(dark ? "#D1D1D6" : "#3A3A3C"));
        }

        Apply();
        platform.ColorValuesChanged += (_, _) => Apply();
        ActualThemeVariantChanged += (_, _) => Apply();
    }

    private static readonly string[] HighContrastKeys = ["SeparatorBrush", "GroupBorderBrush", "FieldBorderBrush", "TextSecondaryBrush"];
}
