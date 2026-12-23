using Avalonia.Controls;
using Avalonia.Interactivity;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Views;

public partial class HistoryPanel : UserControl
{
    public HistoryPanel()
    {
        InitializeComponent();
        PlatformUi.Adapt(this);
    }

    private MainWindowViewModel? Shell => TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel;

    // Studies and tessellations: right-click on the entry.
    private void OnRemoveEntry(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is { } entry) Shell?.RemoveFromHistory(entry);
    }

    private void OnRevealEntry(object? sender, RoutedEventArgs e)
    {
        switch ((sender as Control)?.DataContext)
        {
            case HistoryStudy study: Services.Shell.Reveal(study.File); break;
            case HistoryTessellation tess: Services.Shell.Reveal(tess.File); break;
        }
    }
}
