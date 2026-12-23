using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Styling;
using ScottPlot;
using ScottPlot.Avalonia;
using Tessa.Desktop.Charts;
using Tessa.Desktop.ViewModels;
using Tessa.Design.Localization;

namespace Tessa.Desktop.Views;

public partial class RunDetailView : UserControl
{
    private RunDetailViewModel? _vm;
    private bool _chartsBuilt;

    public RunDetailView()
    {
        InitializeComponent();
        Services.PlatformUi.Adapt(this);
        Tessa.Design.Theme.TextSize.OnLookChanged(this, () => { if (_chartsBuilt) BuildCharts(); });
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_vm is not null) _vm.PropertyChanged -= OnViewModelChanged;
        _vm = DataContext as RunDetailViewModel;
        _chartsBuilt = false;
        ChartGrid.Children.Clear();
        if (_vm is null) return;
        _vm.PropertyChanged += OnViewModelChanged;
        if (_vm.SelectedTab == RunTab.Charts) BuildCharts();
    }

    private void OnViewModelChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RunDetailViewModel.SelectedTab) && _vm?.SelectedTab == RunTab.Charts && !_chartsBuilt)
            BuildCharts();
    }

    private void BuildCharts()
    {
        if (_vm is null) return;
        _chartsBuilt = true;
        ChartGrid.Children.Clear();
        var theme = ActualThemeVariant == ThemeVariant.Dark ? ChartTheme.Dark : ChartTheme.Light;
        var run = _vm.Run;

        AddChart(L.T("Twinning propensity"), L.T("All grains"), p => RunCharts.PropensityHistogram(p, run, theme));
        AddChart(L.T("Twin volume fraction"), L.T("All grains"), p => RunCharts.VolumeFractionHistogram(p, run, theme));
        AddChart(L.T("Propensity and threshold"), L.T("Inner grains above the line can twin"), p => RunCharts.PropensityVsThreshold(p, run, theme));
        AddChart(L.T("Lamella position and width"), L.T("Grains with one lamella"), p => RunCharts.LamellaDensity(p, run, theme));
    }

    // A chart card: title, caption, a hover readout and the plot.
    internal void AddChart(string title, string caption, Func<Plot, ChartContent> draw) =>
        ChartGrid.Children.Add(ChartCard.Create(title, caption, draw));
}
