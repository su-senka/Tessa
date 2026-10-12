using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Crystallography;

// Mirrors crystal_native.B19p_B2_lattice_correspondence(notation='Waitz').
// Returns 4 arrays of shape [3,3,12] — one per variant.
internal static class LatticeCorrespondence
{
    // Returns (Cd, CiD, Cp, CiP) where:
    //   Cd[v]  = B19puvw→B2uvw  for variant v (B19p directions in B2 frame)
    //   CiD[v] = B2uvw→B19puvw (inverse of Cd)
    //   Cp[v]  = B19phkl→B2hkl
    //   CiP[v] = B2hkl→B19phkl (inverse of Cp)
    internal static (Matrix<double>[] Cd, Matrix<double>[] CiD,
                     Matrix<double>[] Cp, Matrix<double>[] CiP)
        B19pB2LatticeCorrespondence()
    {
        // Use the explicit per-variant data from the Python source
        var b19pToB2 = new Matrix<double>[12];
        PopulateWaitzMatrices(b19pToB2);

        var b2ToB19p  = new Matrix<double>[12];
        var b19pHklToB2 = new Matrix<double>[12];
        var b2HklToB19p = new Matrix<double>[12];

        for (int v = 0; v < 12; v++)
        {
            b2ToB19p[v]     = b19pToB2[v].Inverse();
            b19pHklToB2[v]  = b19pToB2[v].Inverse().Transpose();
            b2HklToB19p[v]  = b19pHklToB2[v].Inverse();
        }
        return (b19pToB2, b2ToB19p, b19pHklToB2, b2HklToB19p);
    }

    // Waitz notation — directly from B19p_B2_lattice_correspondence (Python, Waitz branch).
    // Each matrix M is the 3×3 where M[:,k] is the k-th B19p basis vector in B2 coordinates.
    private static void PopulateWaitzMatrices(Matrix<double>[] m)
    {
        static Matrix<double> Cols(double[] c0, double[] c1, double[] c2)
        {
            var mat = Matrix<double>.Build.Dense(3, 3);
            mat.SetColumn(0, c0);
            mat.SetColumn(1, c1);
            mat.SetColumn(2, c2);
            return mat;
        }

        m[0]  = Cols([1, 0, 0], [0, 1,-1], [0, 1, 1]);
        m[1]  = Cols([1, 0, 0], [0,-1, 1], [0,-1,-1]);
        m[2]  = Cols([1, 0, 0], [0, 1, 1], [0,-1, 1]);
        m[3]  = Cols([1, 0, 0], [0,-1,-1], [0, 1,-1]);
        m[4]  = Cols([0,-1, 0], [-1, 0, 1], [-1, 0,-1]);
        m[5]  = Cols([0,-1, 0], [ 1, 0,-1], [ 1, 0, 1]);
        m[6]  = Cols([0, 1, 0], [ 1, 0, 1], [ 1, 0,-1]);
        m[7]  = Cols([0, 1, 0], [-1, 0,-1], [-1, 0, 1]);
        m[8]  = Cols([0, 0,-1], [ 1,-1, 0], [-1,-1, 0]);
        m[9]  = Cols([0, 0,-1], [-1, 1, 0], [ 1, 1, 0]);
        m[10] = Cols([0, 0, 1], [-1,-1, 0], [ 1,-1, 0]);
        m[11] = Cols([0, 0, 1], [ 1, 1, 0], [-1, 1, 0]);
    }
}
