using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Tessa.Design.Localization;

namespace Tessa.Desktop.ViewModels;

// The Run mode of a run: while a simulation runs, its progress and the stages as they start;
// otherwise the run in context, with where its time went and its log.
public sealed partial class RunProgressViewModel : ObservableObject, IPage
{
    private readonly Stopwatch _clock = new();
    private string? _lastMessage;

    public string Title => IsRunning || Run is null ? L.T("Run") : Run.Title;
    public string? Subtitle => IsRunning ? ProgressText : Run?.Subtitle;
    public object? Inspector => IsRunning ? null : Run?.Inspector;

    // The run whose record is shown when nothing is running (null before the first run).
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Subtitle), nameof(Inspector), nameof(ShowsRecord), nameof(IsIdle))]
    private RunDetailViewModel? _run;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Title), nameof(Subtitle), nameof(Inspector), nameof(ShowsRecord), nameof(IsIdle), nameof(ShowsSession))]
    private bool _isRunning;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Subtitle))] private string? _progressText;
    [ObservableProperty] private double _progressFraction;
    [ObservableProperty] private string? _runName;

    // The stages of the current (or last) session, with the time each started.
    public ObservableCollection<string> Lines { get; } = [];

    public bool ShowsSession => IsRunning || (Lines.Count > 0 && Run is null);
    public bool ShowsRecord => !IsRunning && Run is not null;
    public bool IsIdle => !IsRunning && Run is null && Lines.Count == 0;

    public void Begin(string name)
    {
        Lines.Clear();
        _lastMessage = null;
        RunName = name;
        ProgressFraction = 0;
        ProgressText = L.T("Starting…");
        Run = null;
        IsRunning = true;
        _clock.Restart();
        OnPropertyChanged(nameof(ShowsSession));
    }

    public void Report(double fraction, string text, string message)
    {
        ProgressFraction = fraction;
        ProgressText = text;
        if (message == _lastMessage) return;
        _lastMessage = message;
        Lines.Add(string.Create(CultureInfo.InvariantCulture, $"{_clock.Elapsed.TotalSeconds,6:0.0} s   {message}"));
    }

    public void End(string text)
    {
        _clock.Stop();
        ProgressText = text;
        Lines.Add(string.Create(CultureInfo.InvariantCulture, $"{_clock.Elapsed.TotalSeconds,6:0.0} s   {text}"));
        IsRunning = false;
        OnPropertyChanged(nameof(ShowsSession));
        OnPropertyChanged(nameof(IsIdle));
    }
}
