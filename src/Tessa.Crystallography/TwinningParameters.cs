namespace Tessa.Crystallography;

// Mirrors parameters.TwinningParameters dataclass.
public sealed record TwinningParameters(
    IReadOnlyList<IReadOnlyList<double>> LamellaOrientations,
    IReadOnlyList<double> VolumeFractions,
    IReadOnlyList<IReadOnlyList<double>> Normals,
    IReadOnlyList<double> Propensities,
    IReadOnlyList<IReadOnlyDictionary<string, double>> Strains);
