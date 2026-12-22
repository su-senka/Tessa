using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Design.Localization;
using Tessa.Desktop.Services;

namespace Tessa.Desktop.ViewModels;

public enum HistoryFilter { All, Runs, Studies, Today, Warnings }

public enum RunStatus { Done, Modified, Warning }

// One run of the History table: a run of its own or one of a study's.
public sealed record HistoryRun(RunSummary Run, string? Study)
{
    private static string Number(double? value, string format) =>
        value is { } v ? v.ToString(format, CultureInfo.InvariantCulture) : "–";

    public string Name => Run.Name;
    public string StudyText => Study ?? "–";
    public bool IsStudyRun => Study is not null;
    public string KappaText => Number(Run.Kappa, "0.##");
    public string StrainText => Number(Run.MacroscopicStrain, "0.00#");
    public string GrainsText => Run.Cells?.ToString(CultureInfo.InvariantCulture) ?? "–";
    public string LamellaeText => Run.Lamellae?.ToString(CultureInfo.InvariantCulture) ?? "–";
    public string TimeText => Run.DurationSeconds is { } s ? string.Create(CultureInfo.InvariantCulture, $"{s:0.0} s") : "–";
    public string FinishedText => Run.CreatedText;
    public bool IsToday => Run.Created.ToLocalTime().Date == DateTime.Today;

    // A run that used non-reference model options, or whose solver reported anything but ok.
    public RunStatus Status =>
        Run.SolverStatus is { } s && s != "ok" ? RunStatus.Warning
        : Run.IsReferenceModel == false ? RunStatus.Modified
        : RunStatus.Done;

    public bool HasWarnings => Status != RunStatus.Done;
    public bool IsDone => Status == RunStatus.Done;
    public string StatusText => Status switch
    {
        RunStatus.Warning => L.F("Solver: {0}", Run.SolverStatus),
        RunStatus.Modified => L.T("Modified"),
        _ => L.T("Done"),
    };

    public bool Matches(string search) =>
        search.Length == 0 ||
        Name.Contains(search, StringComparison.OrdinalIgnoreCase) ||
        (Study?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false) ||
        StrainText.StartsWith(search, StringComparison.Ordinal) ||
        KappaText.StartsWith(search, StringComparison.Ordinal);
}

public sealed record HistoryStudy(string File, string Name, string? Progress);

public sealed record HistoryTessellation(string File, string Name, string? Description);

// History: every run Tessa knows (in the results folders and in the studies you opened), the
// studies and the tessellation files. Double-click a run to open it in Analyze; select two to
// compare them. Removing never deletes files (Move to Trash asks first).
public sealed partial class HistoryViewModel : ObservableObject, IPage
{
    private IReadOnlyList<HistoryRun> _all = [];

    public string Title => L.T("History");
    public string? Subtitle => L.P(_all.Count, "{0} run|{0} runs|{0} runs") + " · " + L.P(Studies.Count, "{0} study|{0} studies|{0} studies");
    public object? Inspector => null;

    public ObservableCollection<HistoryRun> Runs { get; } = [];
    public ObservableCollection<HistoryStudy> Studies { get; } = [];
    public ObservableCollection<HistoryTessellation> Tessellations { get; } = [];
    public IReadOnlyList<HistoryRun> AllRuns => _all;

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private HistoryFilter _filter = HistoryFilter.All;
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(CompareSelectedCommand))] private IReadOnlyList<HistoryRun> _selected = [];

    public bool HasTessellations => Tessellations.Count > 0;
    public bool HasStudies => Studies.Count > 0;
    public bool IsEmpty => _all.Count == 0;

    // Raised for the shell, which owns navigation.
    public event EventHandler<HistoryRun>? OpenRequested;
    public event EventHandler<(HistoryRun Left, HistoryRun Right)>? CompareRequested;
    public event EventHandler<HistoryStudy>? OpenStudyRequested;
    public event EventHandler<HistoryTessellation>? OpenTessellationRequested;

    public void SetContents(IReadOnlyList<HistoryRun> runs, IEnumerable<HistoryStudy> studies, IEnumerable<HistoryTessellation> tessellations)
    {
        _all = runs;
        Studies.Clear();
        foreach (var s in studies) Studies.Add(s);
        Tessellations.Clear();
        foreach (var t in tessellations) Tessellations.Add(t);
        ApplyFilter();
        OnPropertyChanged(nameof(Subtitle));
        OnPropertyChanged(nameof(AllRuns));
        OnPropertyChanged(nameof(HasStudies));
        OnPropertyChanged(nameof(HasTessellations));
        OnPropertyChanged(nameof(IsEmpty));
    }

    // A study's progress as its page reports it.
    public void UpdateStudy(string file, string? progress)
    {
        for (int i = 0; i < Studies.Count; i++)
            if (Studies[i].File == file) Studies[i] = Studies[i] with { Progress = progress };
    }

    partial void OnSearchChanged(string value) => ApplyFilter();
    partial void OnFilterChanged(HistoryFilter value) => ApplyFilter();

    private void ApplyFilter()
    {
        var search = Search.Trim();
        Runs.Clear();
        foreach (var run in _all)
        {
            bool shown = Filter switch
            {
                HistoryFilter.Runs => !run.IsStudyRun,
                HistoryFilter.Studies => run.IsStudyRun,
                HistoryFilter.Today => run.IsToday,
                HistoryFilter.Warnings => run.HasWarnings,
                _ => true,
            };
            if (shown && run.Matches(search)) Runs.Add(run);
        }
        Selected = Selected.Where(Runs.Contains).ToList();
    }

    [RelayCommand]
    private void Open(HistoryRun? run)
    {
        if ((run ?? (Selected.Count > 0 ? Selected[0] : null)) is { } r) OpenRequested?.Invoke(this, r);
    }

    private bool CanCompare() => Selected.Count >= 2;

    // The first two selected runs, in table order (newest on the left).
    [RelayCommand(CanExecute = nameof(CanCompare))]
    private void CompareSelected()
    {
        if (Selected.Count >= 2) CompareRequested?.Invoke(this, (Selected[0], Selected[1]));
    }

    [RelayCommand]
    private void OpenStudy(HistoryStudy study) => OpenStudyRequested?.Invoke(this, study);

    [RelayCommand]
    private void OpenTessellation(HistoryTessellation tessellation) => OpenTessellationRequested?.Invoke(this, tessellation);
}
