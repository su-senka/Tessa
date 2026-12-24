using Avalonia;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Tessa.Design.Theme;
using Tessa.Desktop.Controls;
using Tessa.Desktop.Services;
using Tessa.Desktop.ViewModels;
using Tessa.Desktop.Views;

namespace Tessa.Desktop.Tests;

// Nothing overlaps or collapses at the smallest window, in either language, at any text size.
[Collection("Headless")]
public sealed class LayoutTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("tessa-layout-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static Rect BoundsIn(Visual v, Visual root) =>
        v.TransformToVisual(root) is { } m ? new Rect(v.Bounds.Size).TransformToAABB(m) : default;

    // The toolbar's items while a run is going, at the minimum width and at 200 % text.
    [Theory]
    [InlineData(100)]
    [InlineData(200)]
    public async Task ToolbarItemsNeverOverlap(int textSize)
    {
        await Headless.Run(() =>
        {
            var settings = new SettingsStore(Path.Combine(_dir, $"toolbar-{textSize}.json"));
            using var vm = new MainWindowViewModel(settings);
            var window = new MainWindow { DataContext = vm, Width = 900, Height = 560 };
            window.Show();
            try
            {
                vm.TextSizePercent = textSize;
                vm.SelectedItem = vm.NewRunItem;
                vm.IsRunning = true;
                vm.ProgressText = "Monte Carlo placement · stage 6 of 9 · 1,234,567 of 9,876,543 moves";
                Dispatcher.UIThread.RunJobs();
                var toolbar = window.FindControl<ToolbarLayout>("Toolbar")!;
                var items = toolbar.Children.Where(c => c.IsVisible).Select(c => BoundsIn(c, toolbar)).ToList();
                Assert.True(items.Count >= 4);
                for (int i = 0; i < items.Count; i++)
                    for (int j = i + 1; j < items.Count; j++)
                        Assert.False(items[i].Intersects(items[j]) && items[i].Intersect(items[j]).Width > 0.5,
                            $"toolbar items {i} and {j} overlap: {items[i]} {items[j]}");
                Assert.All(items, r => Assert.True(r.Right <= toolbar.Bounds.Width + 0.5));
            }
            finally
            {
                vm.IsRunning = false;
                TextSize.Apply(Application.Current!, 100);
                window.Close();
            }
        });
    }

    // History at the minimum width: the run names keep their column; the studies are in the
    // inspector, closed on a narrow window and opened with its toggle.
    [Fact]
    public async Task HistoryKeepsRunNamesOnANarrowWindow()
    {
        await Headless.Run(() =>
        {
            var settings = new SettingsStore(Path.Combine(_dir, "history.json"));
            using var vm = new MainWindowViewModel(settings);
            var window = new MainWindow { DataContext = vm, Width = 900, Height = 560 };
            window.Show();
            try
            {
                vm.SelectedItem = vm.HistoryItem;
                Dispatcher.UIThread.RunJobs();
                var table = window.GetVisualDescendants().OfType<TableView>().First(t => t.IsEffectivelyVisible);
                Assert.True(table.Columns[0].ActualWidth >= 180, $"Run column {table.Columns[0].ActualWidth}");
                Assert.False(vm.InspectorShown);
                vm.ToggleInspectorCommand.Execute(null);
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(window.GetVisualDescendants(), v => v is HistoryPanel { IsEffectivelyVisible: true });
            }
            finally
            {
                window.Close();
            }
        });
    }

    // A confirmation's action comes after Cancel on the Mac and before it on Windows.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConfirmButtonsFollowThePlatformOrder(bool mac)
    {
        await Headless.Run(() =>
        {
            PlatformUi.OverrideIsMac = mac;
            try
            {
                var window = new ConfirmWindow("Move to Trash?", "", "Move to Trash");
                var row = window.GetLogicalDescendants().OfType<StackPanel>().Single(p => p.Classes.Contains("dialogButtons"));
                Assert.Equal(mac ? "CancelButton" : "ConfirmButton", ((Control)row.Children[0]).Name);
            }
            finally
            {
                PlatformUi.OverrideIsMac = null;
            }
        });
    }
}
