using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Tessa.Desktop.Charts;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Views;

public partial class StudyView : UserControl
{
    private StudyViewModel? _vm;

    public StudyView()
    {
        InitializeComponent();
        Services.PlatformUi.Adapt(this);
        ActualThemeVariantChanged += (_, _) => ShowChart();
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
                Text = $"The chart shows up to {StudyCharts.MaxSeries} rows of the table; this study has {series}. The table above has every value.",
                TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            };
            return;
        }
        var metric = Math.Clamp(vm.SelectedMetric, 0, Tessa.Studies.StudySummary.Metrics.Count - 1);
        ChartHost.Content = ChartCard.Create(
            Tessa.Studies.StudySummary.Metrics[metric].Title,
            "Mean per grid point with its 95% confidence interval (Student's t)",
            plot => StudyCharts.MeansWithIntervals(plot, results, layout, metric, theme), height: 340);
        DistributionHost.Content = ChartCard.Create(
            "Distribution over the realizations",
            "Every run as a dot; box from Q1 to Q3 with the median, whiskers to Tukey's fences (1.5·IQR); rings mark outliers",
            plot => StudyCharts.Distribution(plot, results, layout, metric, theme), height: 340);
    }

    private async void OnPackage(object? sender, RoutedEventArgs e)
    {
        var dialogs = (TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel)?.Dialogs;
        if (_vm is not { Plan: { } plan } vm || dialogs is null) return;
        vm.PackageText = vm.PackageReadiness();
        if (await dialogs.SaveFileAsync("Package for FEM", plan.Definition.Name + "-fem.zip", ["*.zip"]) is not { } path) return;
        await vm.PackageAsync(path);
    }

    private async void OnChooseBaseConfig(object? sender, RoutedEventArgs e)
    {
        var dialogs = (TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel)?.Dialogs;
        if (_vm is not { } vm || dialogs is null || await dialogs.OpenFileAsync("Base Configuration", ["*.json"]) is not { } path) return;
        var relative = Path.GetRelativePath(vm.Directory, path).Replace('\\', '/');
        vm.BaseConfig = relative.StartsWith("..", StringComparison.Ordinal) && relative.Count(c => c == '/') > 2 ? path : relative;
    }
}
