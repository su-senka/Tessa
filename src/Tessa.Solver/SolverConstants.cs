namespace Tessa.Solver;

internal static class SolverConstants
{
    internal const int MaxAttemptsToPlacePoints = 100000;
    internal const int TargetVolumePartition = 100;

    // PlacementRules.Lamella22: MAX_ITERATION and MAX_ATTEMPTS_TO_PLACE_POINTS of the
    // original code (core/const.py and the hard-coded override in solver.grow).
    internal const int Lamella22MaxIteration = 10000;
    internal const int Lamella22MaxAttemptsToPlacePoints = 10000;

    internal const double SaTolerance = 0.01;
    internal const int SaTemperatureSteps = 1000;
    internal const int SaTrialsPerTemperature = 100;
    internal const double SaCenterPerturbation = 0.001;
    internal const double SaWidthPerturbation = 0.0005;
    internal const double SaInitialTemperature = 0.01;
    internal const double SaCoolingAlpha = 0.99;
}
