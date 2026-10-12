using MathNet.Numerics.LinearAlgebra;
using MathNet.Numerics.LinearAlgebra.Double;

namespace Tessa.Crystallography;

internal static class MatrixHelper
{
    private static readonly MatrixBuilder<double> M = Matrix<double>.Build;
    private static readonly VectorBuilder<double> V = Vector<double>.Build;

    internal static Vector<double> Cross3(Vector<double> a, Vector<double> b) =>
        V.Dense([
            a[1] * b[2] - a[2] * b[1],
            a[2] * b[0] - a[0] * b[2],
            a[0] * b[1] - a[1] * b[0],
        ]);

    // np.outer(a, b) → M[i,j] = a[i]*b[j]
    internal static Matrix<double> Outer(Vector<double> a, Vector<double> b) =>
        a.OuterProduct(b);

    // np.vstack((r0, r1, r2)) — 3 row vectors → 3×3 matrix
    internal static Matrix<double> VStack3(Vector<double> r0, Vector<double> r1, Vector<double> r2)
    {
        var m = M.Dense(3, 3);
        m.SetRow(0, r0);
        m.SetRow(1, r1);
        m.SetRow(2, r2);
        return m;
    }

    // scipy.linalg.sqrtm for symmetric PSD matrices via eigendecomposition.
    // V*sqrt(D)*V^T  where A = V*D*V^T.
    internal static Matrix<double> Sqrtm(Matrix<double> a)
    {
        var evd = a.Evd();
        var eigenValues = evd.EigenValues;
        var eigenVectors = evd.EigenVectors;
        var sqrtD = M.DiagonalOfDiagonalArray(
            eigenValues.Select(c => Math.Sqrt(Math.Max(c.Real, 0.0))).ToArray());
        return eigenVectors * sqrtD * eigenVectors.Transpose();
    }

    // Build a 3×3 DenseMatrix from a row-major array literal.
    internal static Matrix<double> Mat3(double[,] values) => M.DenseOfArray(values);

    internal static Vector<double> Vec3(double a, double b, double c) => V.Dense([a, b, c]);

    // Round all elements of a vector to given decimal places (mirrors np.round).
    // decimals > 15 is "no rounding" for IEEE 754 doubles; clamp to 15.
    internal static Vector<double> Round(Vector<double> v, int decimals) =>
        decimals >= 15 ? v : v.Map(x => Math.Round(x, decimals));

    // Check if all elements equal their nearest integer (mirrors (v == np.round(v)).all()).
    internal static bool AllInteger(Vector<double> v, double tol = 1e-9) =>
        v.All(x => Math.Abs(x - Math.Round(x)) < tol);

    // Argsort: returns indices that would sort the array.
    internal static int[] Argsort(IReadOnlyList<double> values, bool descending = false)
    {
        var indices = Enumerable.Range(0, values.Count).ToArray();
        Array.Sort(indices, (i, j) => descending
            ? values[j].CompareTo(values[i])
            : values[i].CompareTo(values[j]));
        return indices;
    }
}
