using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = new MainWindowViewModel();

        // macOS maps these to NSVisualEffectView; on platforms without vibrancy the
        // opaque token brushes still render a complete window.
        TransparencyLevelHint =
        [
            WindowTransparencyLevel.AcrylicBlur,
            WindowTransparencyLevel.Blur,
            WindowTransparencyLevel.None,
        ];
    }

    private void OnRecentRunClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control { DataContext: RecentRun run })
            Reveal.InFileManager(run.Path);
    }
}
