using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Views;

public partial class HistoryView : UserControl
{
    public HistoryView()
    {
        InitializeComponent();
        PlatformUi.Adapt(this);
        RunTable.SelectionChanged += (_, _) =>
        {
            // In table order, so Compare puts the newer run on the left.
            if (DataContext is HistoryViewModel vm)
                vm.Selected = vm.Runs.Where(r => RunTable.SelectedItems?.Contains(r) == true).ToList();
        };
        RunTable.SizeChanged += (_, _) => FitColumns();
        Tessa.Design.Theme.TextSize.OnLookChanged(this, FitColumns);
        RunTable.DoubleTapped += (_, e) =>
        {
            if (e.Source is Control { DataContext: HistoryRun run } && DataContext is HistoryViewModel vm) vm.OpenCommand.Execute(run);
        };
        RunTable.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && DataContext is HistoryViewModel vm) vm.OpenCommand.Execute(null);
        };
    }

    // Column widths at 100 % text (Run, Study, κ, ε, Grains, Lamellae, Time, Finished, Status):
    // the Run column takes the rest of the width but never less than its minimum, so names
    // stay readable on a narrow window (the table scrolls sideways instead).
    private static readonly double[] BaseWidths = [180, 80, 56, 60, 64, 76, 72, 140, 96];

    private void FitColumns()
    {
        double k = Tessa.Design.Theme.TextSize.Scale;
        var columns = RunTable.Columns;
        if (columns.Count != BaseWidths.Length) return;
        double others = 0;
        for (int i = 1; i < columns.Count; i++)
        {
            columns[i].Width = new GridLength(Math.Round(BaseWidths[i] * k));
            others += columns[i].Width.Value;
        }
        double available = RunTable.Bounds.Width - 16; // the vertical scroll bar
        columns[0].Width = new GridLength(Math.Max(Math.Round(BaseWidths[0] * k), available - others));
    }

    private MainWindowViewModel? Shell => TopLevel.GetTopLevel(this)?.DataContext as MainWindowViewModel;
    private IReadOnlyList<HistoryRun> Selected => (DataContext as HistoryViewModel)?.Selected ?? [];

    // A study's run can't go to the Trash from here (its study owns the folder).
    private void OnRunMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (Selected.Count == 0)
        {
            e.Cancel = true;
            return;
        }
        TrashItem.IsEnabled = Selected.Count == 1 && !Selected[0].IsStudyRun;
        foreach (var item in RunMenu.Items.OfType<MenuItem>())
            if (item.Header is string header) item.Header = PlatformUi.Text(header);
    }

    private void OnOpen(object? sender, RoutedEventArgs e) => (DataContext as HistoryViewModel)?.OpenCommand.Execute(null);

    private void OnRemove(object? sender, RoutedEventArgs e)
    {
        if (Shell is not { } shell) return;
        foreach (var run in Selected.ToList()) shell.RemoveFromHistory(run);
    }

    private async void OnMoveToTrash(object? sender, RoutedEventArgs e)
    {
        if (Shell is { } shell && Selected is [{ IsStudyRun: false } run]) await shell.MoveRunToTrashAsync(run.Run);
    }

    private void OnReveal(object? sender, RoutedEventArgs e)
    {
        if (Selected is [var run, ..]) Services.Shell.Reveal(run.Run.WorkspaceDir);
    }
}
