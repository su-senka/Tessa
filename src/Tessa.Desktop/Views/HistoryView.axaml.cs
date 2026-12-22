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
        RunTable.DoubleTapped += (_, e) =>
        {
            if (e.Source is Control { DataContext: HistoryRun run } && DataContext is HistoryViewModel vm) vm.OpenCommand.Execute(run);
        };
        RunTable.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && DataContext is HistoryViewModel vm) vm.OpenCommand.Execute(null);
        };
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

    // Studies and tessellations: right-click on the entry.
    private void OnRemoveEntry(object? sender, RoutedEventArgs e)
    {
        if ((sender as Control)?.DataContext is { } entry) Shell?.RemoveFromHistory(entry);
    }

    private void OnRevealEntry(object? sender, RoutedEventArgs e)
    {
        switch ((sender as Control)?.DataContext)
        {
            case HistoryStudy study: Services.Shell.Reveal(study.File); break;
            case HistoryTessellation tess: Services.Shell.Reveal(tess.File); break;
        }
    }
}
