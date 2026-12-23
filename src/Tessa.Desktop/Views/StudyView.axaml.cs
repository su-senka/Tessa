using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Tessa.Desktop.Charts;
using Tessa.Desktop.ViewModels;
using Tessa.Design.Localization;

namespace Tessa.Desktop.Views;

public partial class StudyView : UserControl
{
    private StudyViewModel? _vm;

    public StudyView()
    {
        InitializeComponent();
        Services.PlatformUi.Adapt(this);
        Tessa.Design.Theme.TextSize.OnLookChanged(this, ShowChart);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.ResultsChanged -= OnResultsChanged;
        _vm = DataContext as StudyViewModel;
        if (_vm is not null) _vm.ResultsChanged += OnResultsChanged;
        ShowChart();
    }

    private void OnResultsChanged(object? sender, EventArgs e) => ShowChart();

    private void ShowChart()
    {
        ChartHost.Content = null;
        DistributionHost.Content = null;
        if (_vm is not { Results: { } results, Layout: { } layout } vm || results.Values.Count == 0) return;
        var theme = ActualThemeVariant == ThemeVariant.Dark ? ChartTheme.Dark : ChartTheme.Light;
        int series = layout.ColumnAxis is null ? 1 : layout.Rows;
        if (series > StudyCharts.MaxSeries)
        {
            ChartHost.Content = new TextBlock
            {
                Classes = { "callout", "secondary" },
                Text = L.F("The chart shows up to {0} rows of the table; this study has {1}. The table above has every value.", StudyCharts.MaxSeries, series),
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            };
            return;
        }
        var metric = Math.Clamp(vm.SelectedMetric, 0, Tessa.Studies.StudySummary.Metrics.Count - 1);
        ChartHost.Content = ChartCard.Create(
            L.T(Tessa.Studies.StudySummary.Metrics[metric].Title),
            L.T("Mean per grid point with its 95% confidence interval (Student's t)"),
            plot => StudyCharts.MeansWithIntervals(plot, results, layout, metric, theme), height: 340);
        DistributionHost.Content = ChartCard.Create(
            L.T("Distribution over the realizations"),
            L.T("Every run as a dot; box from Q1 to Q3 with the median, whiskers to Tukey's fences (1.5·IQR); rings mark outliers"),
            plot => StudyCharts.Distribution(plot, results, layout, metric, theme), height: 340);
    }

    private void OnSaveFigure(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { DataContext: StudyFigureImage image } button || _vm is not { } vm) return;
        Services.ImageExport.Flyout(button, () => image.FileName, (path, scale) => vm.SaveFigureAsync(image, path, scale)).ShowAt(button);
    }

    private async void OnPackage(object? sender, RoutedEventArgs e)
    {
        var dialogs = (TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel)?.Dialogs;
        if (_vm is not { Plan: { } plan } vm || dialogs is null) return;
        vm.PackageText = vm.PackageReadiness();
        if (await dialogs.SaveFileAsync(L.T("Package for FEM"), plan.Definition.Name + "-fem.zip", ["*.zip"]) is not { } path) return;
        await vm.PackageAsync(path);
    }

    private async void OnChooseBaseConfig(object? sender, RoutedEventArgs e)
    {
        var dialogs = (TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel)?.Dialogs;
        if (_vm is not { } vm || dialogs is null || await dialogs.OpenFileAsync(L.T("Base Configuration"), ["*.json"]) is not { } path) return;
        var relative = Path.GetRelativePath(vm.Directory, path).Replace('\\', '/');
        vm.BaseConfig = relative.StartsWith("..", StringComparison.Ordinal) && relative.Count(c => c == '/') > 2 ? path : relative;
    }

    private async void OnRevert(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not StudyViewModel vm || TopLevel.GetTopLevel(this)?.DataContext is not MainWindowViewModel { Dialogs: { } dialogs })
            return;
        if (await dialogs.ConfirmAsync(L.T("Revert to the saved study?"),
                L.T("The changes to the definition since it was last saved are lost."), L.T("Revert")))
            vm.RevertCommand.Execute(null);
    }
}
