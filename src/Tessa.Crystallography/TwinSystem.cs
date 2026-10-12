using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Crystallography;

// Typed storage for a single twin system (all variants of one twin type).
// Mirrors the per-twintype sub-dictionary inside Python's twin_systems dict.
internal sealed class TwinSystem
{
    // ── Fields used by GetTwinningData (phase 'a' or 'm') ────────────────────

    public List<double> S { get; } = [];
    public List<double> ShearAngle { get; } = [];

    // Direction vectors (unit, in Cartesian)
    public List<Vector<double>> N1_a { get; } = [];
    public List<Vector<double>> A1_a { get; } = [];
    public List<Vector<double>> N2_a { get; } = [];
    public List<Vector<double>> A2_a { get; } = [];
    public List<Vector<double>> N1_m { get; } = [];
    public List<Vector<double>> A1_m { get; } = [];
    public List<Vector<double>> N2_m { get; } = [];
    public List<Vector<double>> A2_m { get; } = [];

    // Twinning rotation matrices (C_a/C_m rotate orientation by twinning)
    public List<Matrix<double>> C_a { get; } = [];
    public List<Matrix<double>> C_m { get; } = [];

    // ── Miller-index fields ───────────────────────────────────────────────────

    // For deformation twin types (flat lists of Miller-index vectors)
    public List<Vector<double>> K1_a { get; } = [];
    public List<Vector<double>> Eta1_a { get; } = [];
    public List<Vector<double>> K2_a { get; } = [];
    public List<Vector<double>> Eta2_a { get; } = [];
    public List<Vector<double>> K1_m { get; } = [];
    public List<Vector<double>> Eta1_m { get; } = [];
    public List<Vector<double>> K2_m { get; } = [];
    public List<Vector<double>> Eta2_m { get; } = [];

    // For transformation twin types — each element is itself a List (one group per unique system)
    public List<List<Vector<double>>> K1_a_g { get; } = [];
    public List<List<Vector<double>>> Eta1_a_g { get; } = [];
    public List<List<Vector<double>>> K2_a_g { get; } = [];
    public List<List<Vector<double>>> Eta2_a_g { get; } = [];
    public List<List<Vector<double>>> K1_m_g { get; } = [];
    public List<List<Vector<double>>> Eta1_m_g { get; } = [];
    public List<List<Vector<double>>> K2_m_g { get; } = [];
    public List<List<Vector<double>>> Eta2_m_g { get; } = [];
    public List<List<Vector<double>>> N1_a_g { get; } = [];
    public List<List<Vector<double>>> A1_a_g { get; } = [];
    public List<List<Vector<double>>> N2_a_g { get; } = [];
    public List<List<Vector<double>>> A2_a_g { get; } = [];
    public List<List<Vector<double>>> K1_a_type_g { get; } = [];
    public List<List<Vector<double>>> Eta1_a_type_g { get; } = [];
    public List<List<Matrix<double>?>> B_a_g { get; } = [];
    public List<List<Matrix<double>?>> Rij_a_g { get; } = [];
    public List<List<Matrix<double>>> Q_a_g { get; } = [];

    // ── Remaining fields from twin_equation_solution (flat) ──────────────────

    public List<Matrix<double>> Q_a { get; } = [];
    public List<Matrix<double>> Q_m { get; } = [];
    public List<Matrix<double>> R_m { get; } = [];
    public List<Matrix<double>?> B_a { get; } = [];
    public List<Matrix<double>?> Rij_a { get; } = [];
    public List<string> Type { get; } = [];
    public List<double> K { get; } = [];

    // ── Strain / deformation fields ───────────────────────────────────────────

    public List<Matrix<double>> UvwToXyz_m { get; } = [];
    public List<Matrix<double>> UvwToXyz_a { get; } = [];
    public List<Matrix<double>> StrainTensor_m { get; } = [];
    public List<Matrix<double>> StrainTensor_a { get; } = [];
    public List<Matrix<double>> F_m { get; } = [];
    public List<Matrix<double>> F_a { get; } = [];
    public List<Vector<double>> Tension_m { get; } = [];
    public List<Vector<double>> Compression_m { get; } = [];
    public List<Vector<double>> Tension_a { get; } = [];
    public List<Vector<double>> Compression_a { get; } = [];

    // ── Bookkeeping ────────────────────────────────────────────────────────────

    public List<(int i, int j)> Vars { get; } = [];
    public List<List<(int i, int j)>> VariantPairs { get; } = [];
    public List<List<(string i, string j)>> VariantPairs2 { get; } = [];
    public List<double> Dm_a { get; } = [];
    public List<double> Dm_m { get; } = [];
}
