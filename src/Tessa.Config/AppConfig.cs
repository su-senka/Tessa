namespace Tessa.Config;

public sealed record AppConfig
{
    public required double MacroscopicStrain { get; init; }
    public required string OrientationSamplePath { get; init; }
    public required string TessellationPath { get; init; }
    public required string InnerCellsPath { get; init; }
    public required string TargetPath { get; init; }
    public required string ParamPath { get; init; }
    public required string NeighborMatrixPath { get; init; }
    public required int MaxLamellaePerCell { get; init; }
    public required double MinDistanceFromEndpoints { get; init; }
    public required double MinDistanceAmongLamellae { get; init; }
    public required double MinLamellaWidth { get; init; }
    public required double MaxLamellaWidth { get; init; }
    public required IReadOnlyList<double> GrowthRates { get; init; }

    // Critical propensity for twinning of the smallest and the largest grain; the threshold
    // of other grains is interpolated between them by the Hall–Petch function
    // h(V) = (6V/π)^(-1/6). The defaults are those of the original code (Lamella-2.2): the
    // smallest grain needs the higher propensity.
    public const double DefaultCriticalPropensitySmallestCell = 0.4;
    public const double DefaultCriticalPropensityLargestCell = 0.2;
    public double CriticalPropensitySmallestCell { get; init; } = DefaultCriticalPropensitySmallestCell;
    public double CriticalPropensityLargestCell { get; init; } = DefaultCriticalPropensityLargestCell;
    public required double Kappa { get; init; }
    public required IReadOnlyList<double> Us { get; init; }
    public required IReadOnlyList<double> Vs { get; init; }
    public required bool UseMovingAverage { get; init; }
    // Deprecated — present for compatibility; see ConfigLoader for handling
    public required bool UseSimulAnnealing { get; init; }
    public required SolverBackend SolverBackend { get; init; }
    public required string Strain { get; init; }
    public int? Seed { get; init; }
    public required RunWorkdirPolicy RunWorkdirPolicy { get; init; }
    public string? RunId { get; init; }
    public ModelOptions Model { get; init; } = ModelOptions.Default;
    public IReadOnlyList<string> DeprecationNotices { get; init; } = [];
}
