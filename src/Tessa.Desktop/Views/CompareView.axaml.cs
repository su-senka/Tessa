using Avalonia.Controls;
using Avalonia.Interactivity;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Views;

public partial class CompareView : UserControl
{
    public CompareView() => InitializeComponent();

    private void OnSwap(object? sender, RoutedEventArgs e)
    {
        if (DataContext is CompareViewModel vm) (vm.LeftIndex, vm.RightIndex) = (vm.RightIndex, vm.LeftIndex);
    }
}
