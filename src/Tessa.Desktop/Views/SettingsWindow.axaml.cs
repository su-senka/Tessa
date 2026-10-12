using Avalonia.Controls;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Views;

public partial class SettingsWindow : Window
{
    private static SettingsWindow? s_open;

    public SettingsWindow() => InitializeComponent();

    // One settings window at a time; ⌘, brings it to the front.
    public static void ShowSingle(Window owner, MainWindowViewModel main)
    {
        if (s_open is not null)
        {
            s_open.Activate();
            return;
        }
        var store = ((App)Avalonia.Application.Current!).Settings;
        s_open = new SettingsWindow { DataContext = new SettingsViewModel(store, main) };
        s_open.Closed += (_, _) => s_open = null;
        s_open.Show(owner);
    }
}
