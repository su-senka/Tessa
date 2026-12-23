using Avalonia.Controls;
using Avalonia.Interactivity;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Views;

public partial class CompareView : UserControl
{
    public CompareView()
    {
        InitializeComponent();
        Scroller.PropertyChanged += (_, e) =>
        {
            if (e.Property == ScrollViewer.ViewportProperty) Page.MinHeight = Math.Max(0, Scroller.Viewport.Height - 16);
        };
        Tessa.Design.Theme.TextSize.OnLookChanged(this, FitControlsColumn);
        FitControlsColumn();
    }

    // The left view's controls column (SectionView's inline inspector and its gap).
    private void FitControlsColumn()
    {
        if (this.TryFindResource("SectionControlsWidth", out var w) && w is double width)
            Views.ColumnDefinitions[0].Width = new Avalonia.Controls.GridLength(width + 16);
    }

    private void OnSwap(object? sender, RoutedEventArgs e)
    {
        if (DataContext is CompareViewModel vm) (vm.LeftIndex, vm.RightIndex) = (vm.RightIndex, vm.LeftIndex);
    }
}
