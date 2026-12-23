using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using ScottPlot;
using Tessa.Analysis;
using Tessa.Desktop.Charts;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;
using Tessa.Design.Localization;

namespace Tessa.Desktop.Views;

public partial class GrainStructureView : UserControl
{
    private const int Bins = 24;

    public GrainStructureView()
    {
        InitializeComponent();
        Services.PlatformUi.Adapt(this);
        Tessa.Design.Theme.TextSize.OnLookChanged(this, ShowPreview);
    }

    private GrainStructureViewModel? Vm => DataContext as GrainStructureViewModel;
    private IDialogs? Dialogs => (TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel)?.Dialogs;

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (Vm is { } vm)
            vm.PropertyChanged += async (_, a) =>
            {
                if (a.PropertyName == nameof(GrainStructureViewModel.Result)) ShowPreview();
                else if (a.PropertyName == nameof(GrainStructureViewModel.ConfirmReplace) && vm.ConfirmReplace) await AskReplaceAsync(vm);
            };
        ShowPreview();
    }

    // Generate is in the toolbar, so its question is a dialog rather than a line further down
    // the page. Without a window (tests) the view model's state stays as it is.
    private async Task AskReplaceAsync(GrainStructureViewModel vm)
    {
        if (Dialogs is not { } dialogs) return;
        bool replace = await dialogs.ConfirmAsync(L.T("Replace the simulation inputs?"),
            L.F("{0} already contains simulation inputs. Generating replaces them.", vm.OutputFolder), L.T("Replace Inputs"));
        if (replace) vm.ReplaceCommand.Execute(null);
        else vm.CancelReplaceCommand.Execute(null);
    }

    // Grain size distribution: volume-equivalent diameters of the inner grains (the grains
    // the simulation twins), as in the thesis.
    private void ShowPreview()
    {
        PreviewHost.Children.Clear();
        if (Vm?.Result is not { } grains) return;
        var theme = ActualThemeVariant == ThemeVariant.Dark ? ChartTheme.Dark : ChartTheme.Light;
        var all = grains.EquivalentDiameters();
        var diameters = grains.InnerCells.Select(i => all[i]).ToList();
        if (diameters.Count == 0) return;

        PreviewHost.Children.Add(ChartCard.Create(L.T("Grain size"), L.T("Volume-equivalent diameter of the inner grains"), plot =>
        {
            theme.Apply(plot);
            double max = diameters.Max();
            var h = Histogram.Compute(diameters, Bins, 0, max);
            plot.Add.Bars(h.Counts.Select((c, i) => new Bar
            {
                Position = (h.Edges[i] + h.Edges[i + 1]) / 2,
                Value = c,
                Size = (h.Edges[i + 1] - h.Edges[i]) * 0.88,
                FillColor = theme.Series1,
                LineWidth = 0,
            }).ToList());
            plot.XLabel(L.T("Diameter (cube edge = 1)"));
            plot.YLabel(L.T("Grains"));
            plot.Axes.Margins(bottom: 0);
            return new ChartContent(p =>
            {
                if (p.X < 0 || p.X > max) return null;
                int i = Math.Min(Bins - 1, (int)(p.X / max * Bins));
                return L.P((long)h.Counts[i], "{0:0.000}–{1:0.000}: {2:0} grain|{0:0.000}–{1:0.000}: {2:0} grains", h.Edges[i], h.Edges[i + 1], h.Counts[i]);
            }, []);
        }, 240));
    }

    private async void OnChooseFolder(object? sender, RoutedEventArgs e)
    {
        if (Vm is { } vm && Dialogs is { } d && await d.PickFolderAsync(L.T("Folder for Generated Inputs")) is { } path)
            vm.OutputFolder = path;
    }

    private void OnReveal(object? sender, RoutedEventArgs e)
    {
        if (Vm?.Written is { } paths) Shell.Reveal(paths.Tessellation);
    }
}
