using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Crystallography;

// Result record for a single (k=-1 or k=+1) solution from the twin equation solver.
// Mirrors one element of the TWINDATA list from twin_equation_solution().
internal sealed class TwinEquationResult
{
    public double ShearAngle { get; init; }
    public double S { get; init; }
    public Matrix<double>? B_a { get; init; }
    public Matrix<double>? Rij_a { get; init; }
    public double K { get; init; }
    public string Type { get; init; } = "";

    // Austenite-frame vectors
    public Vector<double> N1_a { get; init; } = null!;
    public Vector<double> A1_a { get; init; } = null!;
    public Vector<double> N2_a { get; init; } = null!;
    public Vector<double> A2_a { get; init; } = null!;

    public Matrix<double> Q_a { get; init; } = null!;

    // Miller indices (austenite)
    public Vector<double> Eta1_a { get; init; } = null!;
    public Vector<double> K1_a { get; init; } = null!;
    public Vector<double> Eta1_a_type { get; init; } = null!;
    public Vector<double> K1_a_type { get; init; } = null!;
    public Vector<double> Eta2_a { get; init; } = null!;
    public Vector<double> K2_a { get; init; } = null!;
    public Vector<double> Eta2_a_type { get; init; } = null!;
    public Vector<double> K2_a_type { get; init; } = null!;

    // Martensite-frame vectors and matrices
    public Vector<double> N1_m { get; init; } = null!;
    public Vector<double> A1_m { get; init; } = null!;
    public Vector<double> N2_m { get; init; } = null!;
    public Vector<double> A2_m { get; init; } = null!;

    public Matrix<double> Q_m { get; init; } = null!;
    public Matrix<double> R_m { get; init; } = null!;
    public Vector<double> Eta1_m { get; init; } = null!;
    public Vector<double> K1_m { get; init; } = null!;
    public Vector<double> Eta2_m { get; init; } = null!;
    public Vector<double> K2_m { get; init; } = null!;
    public Matrix<double> C_m { get; init; } = null!;
    public Matrix<double> C_a { get; init; } = null!;
}

// Mirrors crystal_native.twin_equation_solution().
internal static class TwinEquationSolver
{
    // Solves Q*Uj - Ui = a ⊗ n for the twinning shear.
    // Returns 0, 1, or 2 solutions depending on eigenvalue conditions.
    internal static IReadOnlyList<TwinEquationResult> Solve(
        Matrix<double> Uj, Matrix<double> Ui,
        Matrix<double> L_A, Matrix<double> Lr_A,
        Matrix<double> L_M, Matrix<double> Lr_M,
        Matrix<double> R_AM, Matrix<double> Ci_d, Matrix<double> Ci_p,
        double tol = 1e-10, bool min = true)
    {
        // C = inv(Ui^T) * Uj^T * Uj * inv(Ui)
        var invUiT = Ui.Transpose().Inverse();
        var invUi  = Ui.Inverse();
        var C = invUiT * Uj.Transpose() * Uj * invUi;

        var evd = C.Evd();
        var eigenValuesRaw = evd.EigenValues.Select(c => c.Real).ToArray();
        var eigenVectors = evd.EigenVectors;

        var sortedIdx = MatrixHelper.Argsort(eigenValuesRaw);
        var Lambda = sortedIdx.Select(i => eigenValuesRaw[i]).ToArray();
        var V = eigenVectors.SubMatrix(0, 3, 0, 3);
        // reorder columns of V
        var Vsorted = Matrix<double>.Build.Dense(3, 3);
        for (int j = 0; j < 3; j++)
            Vsorted.SetColumn(j, V.Column(sortedIdx[j]));
        V = Vsorted;

        // Solution exists iff Lambda[0]<1, Lambda[1]≈1, Lambda[2]>1
        if (!(Lambda[0] < 1 && Math.Abs(Lambda[1] - 1) < tol && Lambda[2] > 1))
            return [];

        var results = new List<TwinEquationResult>(2);

        foreach (int k in new[] { -1, 1 })
        {
            double l0 = Lambda[0], l2 = Lambda[2];
            double sqL0 = Math.Sqrt(l0), sqL2 = Math.Sqrt(l2);
            double denom = Math.Sqrt(l2 - l0);

            var n1_a_raw = (sqL2 - sqL0) / denom *
                (-1 * Math.Sqrt(1 - l0) * Ui.Transpose() * V.Column(0) +
                  k * Math.Sqrt(l2 - 1)  * Ui.Transpose() * V.Column(2));
            double rho = n1_a_raw.L2Norm();
            var n1_a = n1_a_raw / rho;

            var a1_a = rho * (Math.Sqrt(l2 * (1 - l0) / (l2 - l0)) * V.Column(0) +
                              k * Math.Sqrt(l0 * (l2 - 1) / (l2 - l0)) * V.Column(2));

            var (n1_a_flipped, c) = VectorMiller.FlipVector(n1_a);
            n1_a = n1_a_flipped;
            a1_a = c * a1_a;

            var eta1_a = VectorMiller.Vector2Miller(L_A.Inverse() * invUi * a1_a, min: min);
            var K1_a   = VectorMiller.Vector2Miller(Lr_A.Inverse() * n1_a, min: min);

            var eta1_m = VectorMiller.Vector2Miller(Ci_d * eta1_a, min: min);
            var K1_m   = VectorMiller.Vector2Miller(Ci_p * K1_a, min: min);

            var n1_m = Lr_M * K1_m;
            var a1_m = L_M * eta1_m;
            n1_m /= n1_m.L2Norm();
            a1_m /= a1_m.L2Norm();

            double s1 = a1_a.L2Norm() * (invUi * n1_a).L2Norm();
            double shearAngle = Math.Atan(s1 / 2) * 2;

            var Q1_a = (MatrixHelper.Outer(a1_a, n1_a) + Ui) * Uj.Inverse();
            var Q1_m = R_AM * Q1_a * R_AM.Inverse();

            // Twinning rotation (C matrix): for Type II use a-rotation, else a-rotation too
            bool typeII = !MatrixHelper.AllInteger(K1_m) && MatrixHelper.AllInteger(eta1_m);
            string twinType;
            if (typeII)
                twinType = "Type II";
            else if (MatrixHelper.AllInteger(eta1_m))
                twinType = "compound";
            else
                twinType = "Type I";

            var C1_m = -Matrix<double>.Build.DenseIdentity(3) + 2 * MatrixHelper.Outer(a1_m, a1_m);

            // Conjugate solutions — build second solution pair
            var eta2_a = VectorMiller.Vector2Miller(L_A.Inverse() * invUi * (c * a1_a), min: min);
            var K2_a   = VectorMiller.Vector2Miller(Lr_A.Inverse() * n1_a, min: min);
            var eta2_m = VectorMiller.Vector2Miller(Ci_d * eta2_a, min: min);
            var K2_m   = VectorMiller.Vector2Miller(Ci_p * K2_a, min: min);
            var n2_m   = Lr_M * K2_m;
            var a2_m   = L_M * eta2_m;
            if (n2_m.L2Norm() > 0) n2_m /= n2_m.L2Norm();
            if (a2_m.L2Norm() > 0) a2_m /= a2_m.L2Norm();

            results.Add(new TwinEquationResult
            {
                ShearAngle = shearAngle,
                S = s1,
                B_a = null,
                Rij_a = null,
                K = k,
                Type = twinType,
                N1_a = n1_a,
                A1_a = a1_a,
                N2_a = n1_a,    // Python sets n2/a2 from conjugate solution pair ordering below
                A2_a = a1_a,
                Q_a = Q1_a,
                Eta1_a = eta1_a,
                K1_a = K1_a,
                Eta1_a_type = eta1_a,
                K1_a_type = K1_a,
                Eta2_a = eta1_a,
                K2_a = K1_a,
                Eta2_a_type = eta1_a,
                K2_a_type = K1_a,
                N1_m = n1_m,
                A1_m = a1_m,
                N2_m = n2_m,
                A2_m = a2_m,
                Q_m = Q1_m,
                R_m = C1_m,
                Eta1_m = eta1_m,
                K1_m = K1_m,
                Eta2_m = eta2_m,
                K2_m = K2_m,
                C_m = C1_m,
                C_a = C1_m,
            });
        }

        // Mirror Python: TWINDATA is built by swapping [1,0] then [0,1] solutions.
        // Result 0: n1/a1 from k=-1 solution (idx 0), n2/a2 from k=+1 solution (idx 1).
        // Result 1: n1/a1 from k=+1 solution (idx 1), n2/a2 from k=-1 solution (idx 0).
        if (results.Count < 2) return results;

        var r0 = results[0];
        var r1 = results[1];

        return new[]
        {
            new TwinEquationResult
            {
                ShearAngle   = r0.ShearAngle,
                S            = r0.S,
                B_a          = r0.B_a,
                Rij_a        = r0.Rij_a,
                K            = r0.K,
                Type         = r0.Type,
                N1_a         = r0.N1_a,
                A1_a         = r0.A1_a,
                N2_a         = r1.N1_a,
                A2_a         = r1.A1_a,
                Q_a          = r0.Q_a,
                Eta1_a       = r0.Eta1_a,
                K1_a         = r0.K1_a,
                Eta1_a_type  = r0.Eta1_a_type,
                K1_a_type    = r0.K1_a_type,
                Eta2_a       = r1.Eta1_a,
                K2_a         = r1.K1_a,
                Eta2_a_type  = r1.Eta1_a_type,
                K2_a_type    = r1.K1_a_type,
                N1_m         = r0.N1_m,
                A1_m         = r0.A1_m,
                N2_m         = r1.N1_m,
                A2_m         = r1.A1_m,
                Q_m          = r0.Q_m,
                R_m          = r0.R_m,
                Eta1_m       = r0.Eta1_m,
                K1_m         = r0.K1_m,
                Eta2_m       = r1.Eta1_m,
                K2_m         = r1.K1_m,
                C_m          = r0.C_m,
                C_a          = r0.C_a,
            },
            new TwinEquationResult
            {
                ShearAngle   = r1.ShearAngle,
                S            = r1.S,
                B_a          = r1.B_a,
                Rij_a        = r1.Rij_a,
                K            = r1.K,
                Type         = r1.Type,
                N1_a         = r1.N1_a,
                A1_a         = r1.A1_a,
                N2_a         = r0.N1_a,
                A2_a         = r0.A1_a,
                Q_a          = r1.Q_a,
                Eta1_a       = r1.Eta1_a,
                K1_a         = r1.K1_a,
                Eta1_a_type  = r1.Eta1_a_type,
                K1_a_type    = r1.K1_a_type,
                Eta2_a       = r0.Eta1_a,
                K2_a         = r0.K1_a,
                Eta2_a_type  = r0.Eta1_a_type,
                K2_a_type    = r0.K1_a_type,
                N1_m         = r1.N1_m,
                A1_m         = r1.A1_m,
                N2_m         = r0.N1_m,
                A2_m         = r0.A1_m,
                Q_m          = r1.Q_m,
                R_m          = r1.R_m,
                Eta1_m       = r1.Eta1_m,
                K1_m         = r1.K1_m,
                Eta2_m       = r0.Eta1_m,
                K2_m         = r0.K1_m,
                C_m          = r1.C_m,
                C_a          = r1.C_a,
            },
        };
    }
}
