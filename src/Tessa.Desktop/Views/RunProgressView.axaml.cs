using Avalonia.Controls;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Views;

public partial class RunProgressView : UserControl
{
    private RunProgressViewModel? _vm;

    public RunProgressView()
    {
        InitializeComponent();
        Services.PlatformUi.Adapt(this);
    }

    // The newest stage stays in view.
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.Lines.CollectionChanged -= OnLines;
        _vm = DataContext as RunProgressViewModel;
        if (_vm is not null) _vm.Lines.CollectionChanged += OnLines;
    }

    private void OnLines(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) =>
        LinesScroll.ScrollToEnd();
}
