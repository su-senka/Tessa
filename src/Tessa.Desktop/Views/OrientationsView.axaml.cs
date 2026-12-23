using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using ScottPlot;
using Tessa.Analysis;
using Tessa.Desktop.Charts;
using Tessa.Desktop.ViewModels;
using Tessa.Design.Localization;

namespace Tessa.Desktop.Views;

public partial class OrientationsView : UserControl
{
    public OrientationsView()
    {
        InitializeComponent();
        Tessa.Design.Theme.TextSize.OnLookChanged(this, ShowPreview);
    }

    private OrientationsViewModel? Vm => DataContext as OrientationsViewModel;
    private IDialogs? Dialogs => (TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel)?.Dialogs;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Vm is { } vm)
            vm.PropertyChanged += (_, a) => { if (a.PropertyName == nameof(OrientationsViewModel.Sample)) ShowPreview(); };
        ShowPreview();
    }

    // cos Φ is uniform on [−1, 1] for a random texture, so texture shows up as deviation.
    private void ShowPreview()
    {
        PreviewHost.Children.Clear();
        if (Vm?.Sample is not { Count: > 0 } sample) return;
        var theme = ActualThemeVariant == ThemeVariant.Dark ? ChartTheme.Dark : ChartTheme.Light;
        PreviewHost.Children.Add(ChartCard.Create(L.T("cos Φ of the sample"), L.T("Flat for a random texture"), plot =>
        {
            theme.Apply(plot);
            var values = sample.Select(o => Math.Cos(o[1])).ToList();
            var h = Histogram.Compute(values, 20, -1, 1);
            plot.Add.Bars(h.Counts.Select((c, i) => new Bar
            {
                Position = (h.Edges[i] + h.Edges[i + 1]) / 2,
                Value = c,
                Size = (h.Edges[i + 1] - h.Edges[i]) * 0.88,
                FillColor = theme.Series1,
                LineWidth = 0,
            }).ToList());
            plot.XLabel(L.T("cos Φ"));
            plot.YLabel(L.T("Grains"));
            plot.Axes.Margins(bottom: 0);
            return new ChartContent(p =>
            {
                if (p.X is < -1 or > 1) return null;
                int i = Math.Min(19, (int)((p.X + 1) / 2 * 20));
                return L.P((long)h.Counts[i], "{0:0.0}–{1:0.0}: {2:0} grain|{0:0.0}–{1:0.0}: {2:0} grains", h.Edges[i], h.Edges[i + 1], h.Counts[i]);
            }, []);
        }, 240));
    }

    private async void OnChooseNeighbors(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && Dialogs is { } d && await d.OpenFileAsync(L.T("Neighbour Matrix")) is { } path) vm.NeighborsPath = path;
    }

    private async void OnChooseInput(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && Dialogs is { } d && await d.OpenFileAsync(L.T("Orientation File")) is { } path) vm.InputPath = path;
    }

    private async void OnChooseOutput(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && Dialogs is { } d && await d.SaveFileAsync(L.T("Save Orientations"), "orientations") is { } path) vm.OutputPath = path;
    }
}
