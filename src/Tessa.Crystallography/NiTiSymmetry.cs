using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Crystallography;

// Hard-coded symmetry operations for B2 (Pm-3m, 48 ops) and B19p (P2_1/m, 4 ops).
// Derived from NiTi_pm3m.cif and NiTiB19p.cif.
// All matrices are orthogonal → reciprocal ops = direct ops (M^{-T} = M).
internal static class NiTiSymmetry
{
    // 48 rotational symmetry operations for B2 (Pm-3m / space group 221).
    // Row i of the matrix M gives the i-th component of the output vector
    // when applied as [x',y',z']^T = M [x,y,z]^T.
    internal static IReadOnlyList<Matrix<double>> B2SymOps { get; } = BuildB2();

    // For Pm-3m (orthogonal matrices), reciprocal ops equal direct ops.
    internal static IReadOnlyList<Matrix<double>> B2RecSymOps => B2SymOps;

    // 4 rotational symmetry operations for B19p (P2_1/m, monoclinic).
    internal static IReadOnlyList<Matrix<double>> B19pSymOps { get; } = BuildB19p();

    // For P2_1/m these happen to be orthogonal matrices too.
    internal static IReadOnlyList<Matrix<double>> B19pRecSymOps => B19pSymOps;

    private static Matrix<double> M(double[,] v) => Matrix<double>.Build.DenseOfArray(v);

    private static IReadOnlyList<Matrix<double>> BuildB2()
    {
        // Ops sourced from NiTi_pm3m.cif _symmetry_equiv_pos_as_xyz (1-indexed).
        // Expression 'a,b,c' means x'=a, y'=b, z'=c in terms of original x,y,z.
        return new[]
        {
            M(new double[,] {{ 0, 0, 1},{ 0, 1, 0},{-1, 0, 0}}), // 1: z, y,-x
            M(new double[,] {{ 0, 1, 0},{ 1, 0, 0},{ 0, 0,-1}}), // 2: y, x,-z
            M(new double[,] {{ 1, 0, 0},{ 0, 0, 1},{ 0,-1, 0}}), // 3: x, z,-y
            M(new double[,] {{ 0, 0, 1},{ 1, 0, 0},{ 0,-1, 0}}), // 4: z, x,-y
            M(new double[,] {{ 0, 1, 0},{ 0, 0, 1},{-1, 0, 0}}), // 5: y, z,-x
            M(new double[,] {{ 1, 0, 0},{ 0, 1, 0},{ 0, 0,-1}}), // 6: x, y,-z
            M(new double[,] {{ 0, 0, 1},{ 0,-1, 0},{ 1, 0, 0}}), // 7: z,-y, x
            M(new double[,] {{ 0, 1, 0},{-1, 0, 0},{ 0, 0, 1}}), // 8: y,-x, z
            M(new double[,] {{ 1, 0, 0},{ 0, 0,-1},{ 0, 1, 0}}), // 9: x,-z, y
            M(new double[,] {{ 0, 0, 1},{-1, 0, 0},{ 0, 1, 0}}), // 10: z,-x, y
            M(new double[,] {{ 0, 1, 0},{ 0, 0,-1},{ 1, 0, 0}}), // 11: y,-z, x
            M(new double[,] {{ 1, 0, 0},{ 0,-1, 0},{ 0, 0, 1}}), // 12: x,-y, z
            M(new double[,] {{ 0, 0,-1},{ 0, 1, 0},{ 1, 0, 0}}), // 13:-z, y, x
            M(new double[,] {{ 0,-1, 0},{ 1, 0, 0},{ 0, 0, 1}}), // 14:-y, x, z
            M(new double[,] {{-1, 0, 0},{ 0, 0, 1},{ 0, 1, 0}}), // 15:-x, z, y
            M(new double[,] {{ 0, 0,-1},{ 1, 0, 0},{ 0, 1, 0}}), // 16:-z, x, y
            M(new double[,] {{ 0,-1, 0},{ 0, 0, 1},{ 1, 0, 0}}), // 17:-y, z, x
            M(new double[,] {{-1, 0, 0},{ 0, 1, 0},{ 0, 0, 1}}), // 18:-x, y, z
            M(new double[,] {{ 0, 0,-1},{ 0,-1, 0},{-1, 0, 0}}), // 19:-z,-y,-x
            M(new double[,] {{ 0,-1, 0},{-1, 0, 0},{ 0, 0,-1}}), // 20:-y,-x,-z
            M(new double[,] {{-1, 0, 0},{ 0, 0,-1},{ 0,-1, 0}}), // 21:-x,-z,-y
            M(new double[,] {{ 0, 0,-1},{-1, 0, 0},{ 0,-1, 0}}), // 22:-z,-x,-y
            M(new double[,] {{ 0,-1, 0},{ 0, 0,-1},{-1, 0, 0}}), // 23:-y,-z,-x
            M(new double[,] {{-1, 0, 0},{ 0,-1, 0},{ 0, 0,-1}}), // 24:-x,-y,-z
            M(new double[,] {{ 0, 0,-1},{ 0,-1, 0},{ 1, 0, 0}}), // 25:-z,-y, x
            M(new double[,] {{ 0,-1, 0},{-1, 0, 0},{ 0, 0, 1}}), // 26:-y,-x, z
            M(new double[,] {{-1, 0, 0},{ 0, 0,-1},{ 0, 1, 0}}), // 27:-x,-z, y
            M(new double[,] {{ 0, 0,-1},{-1, 0, 0},{ 0, 1, 0}}), // 28:-z,-x, y
            M(new double[,] {{ 0,-1, 0},{ 0, 0,-1},{ 1, 0, 0}}), // 29:-y,-z, x
            M(new double[,] {{-1, 0, 0},{ 0,-1, 0},{ 0, 0, 1}}), // 30:-x,-y, z
            M(new double[,] {{ 0, 0,-1},{ 0, 1, 0},{-1, 0, 0}}), // 31:-z, y,-x
            M(new double[,] {{ 0,-1, 0},{ 1, 0, 0},{ 0, 0,-1}}), // 32:-y, x,-z
            M(new double[,] {{-1, 0, 0},{ 0, 0, 1},{ 0,-1, 0}}), // 33:-x, z,-y
            M(new double[,] {{ 0, 0,-1},{ 1, 0, 0},{ 0,-1, 0}}), // 34:-z, x,-y
            M(new double[,] {{ 0,-1, 0},{ 0, 0, 1},{-1, 0, 0}}), // 35:-y, z,-x
            M(new double[,] {{-1, 0, 0},{ 0, 1, 0},{ 0, 0,-1}}), // 36:-x, y,-z
            M(new double[,] {{ 0, 0, 1},{ 0,-1, 0},{-1, 0, 0}}), // 37: z,-y,-x
            M(new double[,] {{ 0, 1, 0},{-1, 0, 0},{ 0, 0,-1}}), // 38: y,-x,-z
            M(new double[,] {{ 1, 0, 0},{ 0, 0,-1},{ 0,-1, 0}}), // 39: x,-z,-y
            M(new double[,] {{ 0, 0, 1},{-1, 0, 0},{ 0,-1, 0}}), // 40: z,-x,-y
            M(new double[,] {{ 0, 1, 0},{ 0, 0,-1},{-1, 0, 0}}), // 41: y,-z,-x
            M(new double[,] {{ 1, 0, 0},{ 0,-1, 0},{ 0, 0,-1}}), // 42: x,-y,-z
            M(new double[,] {{ 0, 0, 1},{ 0, 1, 0},{ 1, 0, 0}}), // 43: z, y, x
            M(new double[,] {{ 0, 1, 0},{ 1, 0, 0},{ 0, 0, 1}}), // 44: y, x, z
            M(new double[,] {{ 1, 0, 0},{ 0, 0, 1},{ 0, 1, 0}}), // 45: x, z, y
            M(new double[,] {{ 0, 0, 1},{ 1, 0, 0},{ 0, 1, 0}}), // 46: z, x, y
            M(new double[,] {{ 0, 1, 0},{ 0, 0, 1},{ 1, 0, 0}}), // 47: y, z, x
            M(new double[,] {{ 1, 0, 0},{ 0, 1, 0},{ 0, 0, 1}}), // 48: x, y, z (identity)
        };
    }

    private static IReadOnlyList<Matrix<double>> BuildB19p()
    {
        // From NiTiB19p.cif (P2_1/m, space group 11).
        // Only the rotational 3×3 part (translational part discarded).
        return new[]
        {
            M(new double[,] {{ 1, 0, 0},{ 0, 1, 0},{ 0, 0, 1}}), // x, y, z
            M(new double[,] {{-1, 0, 0},{ 0, 1, 0},{ 0, 0,-1}}), // -x, y+1/2, -z
            M(new double[,] {{-1, 0, 0},{ 0,-1, 0},{ 0, 0,-1}}), // -x, -y, -z
            M(new double[,] {{ 1, 0, 0},{ 0,-1, 0},{ 0, 0, 1}}), // x, -y-1/2, z
        };
    }
}
