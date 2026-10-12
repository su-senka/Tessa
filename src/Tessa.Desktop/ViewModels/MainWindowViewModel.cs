using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Tessa.Desktop.Services;

namespace Tessa.Desktop.ViewModels;

public sealed record NavItem(string Title, Geometry Icon, ObservableObject Page);

public sealed partial class MainWindowViewModel : ObservableObject
{
    private static readonly Geometry RunIcon =
        Geometry.Parse("M5,2.6 L13.6,8 L5,13.4 Z");

    private static readonly Geometry ResultsIcon =
        Geometry.Parse("M2,14.4 L2,9.2 H4.6 V14.4 Z M6.7,14.4 V3.6 H9.3 V14.4 Z M11.4,14.4 V6.8 H14 V14.4 Z");

    private static readonly Geometry GeometryIcon =
        Geometry.Parse("M8,1.2 L14.2,4.8 V11.2 L8,14.8 L1.8,11.2 V4.8 Z");

    public RunViewModel RunPage { get; }
    public ObservableCollection<NavItem> NavItems { get; }
    public ObservableCollection<RecentRun> RecentRuns { get; } = [];

    [ObservableProperty] private NavItem? _selectedNavItem;

    public MainWindowViewModel()
    {
        var projectRoot = RepoLocator.FindRepoRoot();
        RunPage = new RunViewModel(projectRoot, RefreshRecentRuns);

        NavItems =
        [
            new NavItem("Run", RunIcon, RunPage),
            new NavItem("Results", ResultsIcon, new PlaceholderViewModel(
                "Results",
                "Distribution explorer",
                "Histograms and density plots over twinning propensity, volume fraction and lamella "
                + "geometry from results.json — the interactive counterpart to the scripts in uni/article.",
                ResultsIcon,
                "Planned: LiveChartsCore")),
            new NavItem("Geometry", GeometryIcon, new PlaceholderViewModel(
                "Geometry",
                "Tessellation viewer",
                "Interactive 3D view of the polycrystal from result.tess, with lamellae rendered inside "
                + "each cell. Replaces round-tripping through Neper’s own viewer.",
                GeometryIcon,
                "Planned: Silk.NET / OpenGL")),
        ];

        _selectedNavItem = NavItems[0];
        RefreshRecentRuns();
    }

    public bool HasRecentRuns => RecentRuns.Count > 0;

    private void RefreshRecentRuns()
    {
        RecentRuns.Clear();

        var targetPath = RunPage.ConfigFields
            .FirstOrDefault(field => field.Label == "Target path")?.Value;

        if (targetPath is not null)
        {
            foreach (var run in RunHistory.Discover(targetPath))
                RecentRuns.Add(run);
        }

        OnPropertyChanged(nameof(HasRecentRuns));
    }
}
