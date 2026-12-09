namespace Tessa.Crystallography;

// Mirrors parameters.TwinningParameters dataclass.
public sealed record TwinningParameters(
    IReadOnlyList<IReadOnlyList<double>> LamellaOrientations,
    IReadOnlyList<double> VolumeFractions,
    IReadOnlyList<IReadOnlyList<double>> Normals,
    IReadOnlyList<double> Propensities,
    IReadOnlyList<IReadOnlyDictionary<string, double>> Strains)
{
    // Each grain's lamella eigenstrain in the sample frame: the paper's Lagrangian strain
    // E_L = ½(FᵀF − I), F = I + s a₁⊗n₁ (Eq. 3.4), rotated out of the crystal frame, as
    // [xx, yy, zz, yz, zx, xy]. It equals sym(b ⊗ n) with n the grain's twinning normal, so it
    // is compatible across the twinning plane. Not used by the reference model.
    public IReadOnlyList<IReadOnlyList<double>> LamellaEigenstrains { get; init; } = [];

    // Each grain's twin variant: the 0-based index of its {114} twin system in the catalogue
    // (in the run's symmetry order). Empty when not known.
    public IReadOnlyList<int> Variants { get; init; } = [];
}
