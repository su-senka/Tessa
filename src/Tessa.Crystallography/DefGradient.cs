using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Crystallography;

// Mirrors crystal_native.def_gradient_stressfree(Cd, LA, LM).
internal static class DefGradient
{
    // Returns (F_AM, U_AM, Q_M, T_MA, T_AM) where each is an array of 12 matrices.
    // Cd[v] = B19puvw→B2uvw (lattice correspondence, variant v).
    internal static (Matrix<double>[] F_AM, Matrix<double>[] U_AM, Matrix<double>[] Q_M,
                     Matrix<double>[] T_MA, Matrix<double>[] T_AM)
        Compute(Matrix<double>[] Cd, Matrix<double> LA, Matrix<double> LM)
    {
        int n = Cd.Length;
        var T_MA = new Matrix<double>[n];
        var T_AM = new Matrix<double>[n];
        var F_AM = new Matrix<double>[n];
        var U_AM = new Matrix<double>[n];
        var Q_M  = new Matrix<double>[n];

        for (int v = 0; v < n; v++)
        {
            // T_MA = Cd * inv(sqrtm(Cd^T * Cd))
            var CdT_Cd = Cd[v].Transpose() * Cd[v];
            var sqrtCdTCd = MatrixHelper.Sqrtm(CdT_Cd);
            T_MA[v] = Cd[v] * sqrtCdTCd.Inverse();
            T_AM[v] = T_MA[v].Inverse();

            // F_AM = T_MA * LM * inv(Cd) * inv(LA)
            F_AM[v] = T_MA[v] * LM * Cd[v].Inverse() * LA.Inverse();

            // U_AM = sqrtm(F_AM^T * F_AM)
            U_AM[v] = MatrixHelper.Sqrtm(F_AM[v].Transpose() * F_AM[v]);

            // Q_M = F_AM * inv(U_AM)
            Q_M[v] = F_AM[v] * U_AM[v].Inverse();
        }

        return (F_AM, U_AM, Q_M, T_MA, T_AM);
    }
}
