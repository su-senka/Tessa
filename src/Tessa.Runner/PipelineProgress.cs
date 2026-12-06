namespace Tessa.Runner;

public enum PipelineStage
{
    ReadingInputs,
    TwinningAnalysis,
    FeretGeometry,
    PlacingLamellae,
    WritingResults,
    ExactGeometry,
    TwoScaleTessellation,
}

// Progress of a run. Completed/Total count work items within the stage when the stage
// can measure them (cells in PlacingLamellae), and are 0 otherwise.
public sealed record PipelineProgress(PipelineStage Stage, string Message, int Completed = 0, int Total = 0)
{
    public static int StageCount { get; } = Enum.GetValues<PipelineStage>().Length;

    public int StageNumber => (int)Stage + 1;

    // Overall fraction of the run in [0, 1], treating stages as equal steps.
    public double OverallFraction =>
        ((int)Stage + (Total > 0 ? (double)Completed / Total : 0.0)) / StageCount;
}
