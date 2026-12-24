using Avalonia.Controls;
using Avalonia.Interactivity;

namespace Tessa.Desktop.Views;

// A destructive action's confirmation; ShowDialog returns true when confirmed.
public partial class ConfirmWindow : Window
{
    public ConfirmWindow()
    {
        InitializeComponent();
        Services.PlatformUi.Adapt(this);
    }

    public ConfirmWindow(string title, string message, string confirmLabel) : this()
    {
        Title = title;
        TitleText.Text = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmLabel;
    }

    private void OnCancel(object? sender, RoutedEventArgs e) => Close(false);
    private void OnConfirm(object? sender, RoutedEventArgs e) => Close(true);
}
