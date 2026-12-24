using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using MathNet.Numerics.Distributions;
using ScottPlot;
using Tessa.Analysis;
using Tessa.Desktop.Charts;
using Tessa.Desktop.ViewModels;
using Tessa.Design.Localization;

namespace Tessa.Desktop.Views;

public partial class RegressionView : UserControl
{
    public RegressionView()
    {
        InitializeComponent();
        Tessa.Design.Theme.TextSize.OnLookChanged(this, ShowCharts);
    }

    private RegressionViewModel? Vm => DataContext as RegressionViewModel;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Vm is { } vm)
            vm.PropertyChanged += (_, a) => { if (a.PropertyName == nameof(RegressionViewModel.Model)) ShowCharts(); };
        ShowCharts();
    }

    private void ShowCharts()
    {
        ChartGrid.Children.Clear();
        if (Vm is not { Model: { } model, Data: { } data } vm) return;
        var theme = ActualThemeVariant == ThemeVariant.Dark ? ChartTheme.Dark : ChartTheme.Light;

        if (vm.CurveRange is { } range)
            ChartGrid.Children.Add(ChartCard.Create(L.T("Data and fit"), vm.GroupVariable is { } g ? L.F("One curve per {0}", g) : L.T("Fitted curve"),
                plot => Curves(plot, model, data, vm.CurveVariable, vm.GroupVariable, range, theme)));
        ChartGrid.Children.Add(ChartCard.Create(L.T("Normal Q–Q"), L.T("Residual quantiles against the normal distribution"),
            plot => QQ(plot, model, theme)));
        ChartGrid.Children.Add(ChartCard.Create(L.T("Residuals"), L.T("Against fitted values"),
            plot => Residuals(plot, model, theme)));
    }

    private static ChartContent Curves(Plot plot, LinearModel model, DataTable data, string x, string? group,
        (double From, double To) range, ChartTheme theme)
    {
        theme.Apply(plot);
        var y = Formula.Evaluate(model.Formula.Response, data);
        var xs = data.Numeric(x);
        var levels = group is null ? [""] : data.Levels(group);
        // Two categorical slots validated; more levels would need folding or facets.
        var colors = new[] { theme.Series1, theme.Series2 };
        for (int g = 0; g < levels.Length; g++)
        {
            var color = colors[g % colors.Length];
            var rows = Enumerable.Range(0, data.RowCount).Where(i => group is null || data.Categorical(group)[i] == levels[g]).ToArray();
            var m = plot.Add.Markers(rows.Select(i => xs[i]).ToArray(), rows.Select(i => y[i]).ToArray(), MarkerShape.FilledCircle, 8, color);
            m.MarkerStyle.OutlineColor = theme.Surface;
            m.MarkerStyle.OutlineWidth = 2;

            var grid = Enumerable.Range(0, 100).Select(i => range.From + (range.To - range.From) * i / 99).ToArray();
            var columns = new Dictionary<string, string[]> { [x] = grid.Select(v => v.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).ToArray() };
            if (group is not null) columns[group] = Enumerable.Repeat(levels[g], grid.Length).ToArray();
            var line = plot.Add.ScatterLine(grid, model.Predict(new DataTable(columns)), color);
            line.LineWidth = 2;
        }
        plot.XLabel(x);
        plot.YLabel(model.Formula.Response);
        var legend = group is null ? [] : levels.Select((level, g) => new LegendEntry(level, colors[g % colors.Length])).ToArray();
        return new ChartContent(p => $"{x} = {p.X:G4} · {model.Formula.Response} = {p.Y:G4}", legend);
    }

    private static ChartContent QQ(Plot plot, LinearModel model, ChartTheme theme)
    {
        theme.Apply(plot);
        var sorted = model.Residuals.Order().ToArray();
        int n = sorted.Length;
        double a = n <= 10 ? 3.0 / 8 : 0.5;
        var theoretical = Enumerable.Range(1, n).Select(i => Normal.InvCDF(0, 1, (i - a) / (n + 1 - 2 * a))).ToArray();
        var m = plot.Add.Markers(theoretical, sorted, MarkerShape.FilledCircle, 8, theme.Series1);
        m.MarkerStyle.OutlineColor = theme.Surface;
        m.MarkerStyle.OutlineWidth = 2;

        static double Quantile(double[] s, double p)
        {
            double h = (s.Length - 1) * p;
            int lo = (int)Math.Floor(h);
            return s[lo] + (h - lo) * (s[Math.Min(lo + 1, s.Length - 1)] - s[lo]);
        }
        double x1 = Normal.InvCDF(0, 1, 0.25), x3 = Normal.InvCDF(0, 1, 0.75);
        double slope = (Quantile(sorted, 0.75) - Quantile(sorted, 0.25)) / (x3 - x1);
        double intercept = Quantile(sorted, 0.25) - slope * x1;
        var line = plot.Add.Line(theoretical[0], intercept + slope * theoretical[0], theoretical[^1], intercept + slope * theoretical[^1]);
        line.Color = theme.Reference;
        plot.XLabel(L.T("Theoretical quantiles"));
        plot.YLabel(L.T("Residual quantiles"));
        return new ChartContent(p => L.F("z = {0:0.00} · residual = {1:G4}", p.X, p.Y), []);
    }

    private static ChartContent Residuals(Plot plot, LinearModel model, ChartTheme theme)
    {
        theme.Apply(plot);
        var m = plot.Add.Markers(model.Fitted, model.Residuals, MarkerShape.FilledCircle, 8, theme.Series1);
        m.MarkerStyle.OutlineColor = theme.Surface;
        m.MarkerStyle.OutlineWidth = 2;
        var zero = plot.Add.HorizontalLine(0);
        zero.Color = theme.Reference;
        zero.LineWidth = 1;
        plot.XLabel(L.T("Fitted values"));
        plot.YLabel(L.T("Residuals"));
        return new ChartContent(p => L.F("fitted = {0:G4} · residual = {1:G4}", p.X, p.Y), []);
    }

    private async void OnChooseData(object? sender, RoutedEventArgs e)
    {
        var dialogs = (TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel)?.Dialogs;
        if (Vm is { } vm && dialogs is not null && await dialogs.OpenFileAsync(L.T("Data"), ["*.csv"]) is { } path) vm.DataPath = path;
    }
}
