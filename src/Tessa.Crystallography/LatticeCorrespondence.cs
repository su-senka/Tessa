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
        // Waitz notation — 12 variants
        // Each B19puvw→B2uvw column matrix: col0=a_m→B2, col1=b_m→B2, col2=c_m→B2
        double[][,] cols = new double[][,]
        {
            // var 0: [1,0,0] [0,1,-1] [0,1,1]
            new double[,]{{ 1, 0, 0},{ 0, 1, 1},{ 0,-1, 1}},
            // var 1: [1,0,0] [0,-1,1] [0,-1,-1]
            new double[,]{{ 1, 0, 0},{ 0,-1,-1},{ 0, 1,-1}},
            // var 2: [1,0,0] [0,1,1] [0,-1,1]
            new double[,]{{ 1, 0, 0},{ 0, 1,-1},{ 0, 1, 1}},
            // var 3: [1,0,0] [0,-1,-1] [0,1,-1]
            new double[,]{{ 1, 0, 0},{ 0,-1, 1},{ 0,-1,-1}},
            // var 4: [0,-1,0] [-1,0,1] [-1,0,-1]
            new double[,]{{ 0,-1,-1},{ 0, 1, 0},{-1,-1, 0}},
            // var 5: [0,-1,0] [1,0,-1] [1,0,1]
            new double[,]{{ 0,-1, 1},{ 0, 1, 0},{ 1,-1, 0}},
            // var 6: [0,1,0] [1,0,1] [1,0,-1]
            new double[,]{{ 0, 1, 1},{ 0, 1, 0},{ 1,-1, 0}},
            // var 7: [0,1,0] [-1,0,-1] [-1,0,1]
            new double[,]{{ 0, 1,-1},{ 0, 1, 0},{-1,-1, 0}},
            // var 8: [0,0,-1] [1,-1,0] [-1,-1,0]
            new double[,]{{ 0, 1,-1},{ 0,-1,-1},{-1, 0, 0}},
            // var 9: [0,0,-1] [-1,1,0] [1,1,0]
            new double[,]{{ 0,-1, 1},{ 0,-1, 1},{ 1, 0, 0}},
            // var 10: [0,0,1] [-1,-1,0] [1,-1,0]
            new double[,]{{ 0,-1,-1},{ 0, 1,-1},{-1, 0, 0}},
            // var 11: [0,0,1] [1,1,0] [-1,1,0]
            new double[,]{{ 0, 1, 1},{ 0,-1, 1},{ 1, 0, 0}},
        };

        // Waitz column assignments per variant from the Python source
        // B19puvw_2_B2uvw_all[:,0,Variant], [:,1,Variant], [:,2,Variant]
        var waitzCols = new double[][,]
        {
            // var 0
            new double[,]{{1},{0},{0}}, // placeholder — we assign per variant below
        };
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
