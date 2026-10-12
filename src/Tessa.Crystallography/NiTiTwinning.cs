using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Crystallography;

// Mirrors crystal_native.niti_twinning() and get_twinning_dislocation().
// Decomposed into logical sections instead of one 700-line method.
internal static class NiTiTwinningCalculator
{
    private static readonly Dictionary<int, string> VariantNotation = new()
    {
        {0,"1"},{1,"1'"},{2,"2"},{3,"2'"},{4,"3"},{5,"3'"},
        {6,"4"},{7,"4'"},{8,"5"},{9,"5'"},{10,"6"},{11,"6'"},
    };

    // Entry point. Mirrors niti_twinning(..., miller='no').
    internal static Dictionary<string, TwinSystem> Compute(
        Matrix<double>[] Uv,              // stretch tensors U_AM [12]
        Matrix<double> L_A,              // austenite lattice (uvw→xyz)
        Matrix<double> Lr_A,             // austenite reciprocal (hkl→xyz)
        Matrix<double> L_M,              // martensite lattice
        Matrix<double> Lr_M,             // martensite reciprocal
        Matrix<double>[] Ci_d,           // B2uvw→B19puvw [12]
        Matrix<double>[] Ci_p,           // B2hkl→B19phkl [12]
        Matrix<double>[] R_AM,           // T_AM rotation [12]
        IReadOnlyList<Matrix<double>> b2SymOps,
        IReadOnlyList<Matrix<double>> b2RecSymOps,
        IReadOnlyList<Matrix<double>> b19pSymOps,
        IReadOnlyList<Matrix<double>> b19pRecSymOps)
    {
        var G_A  = L_A.Transpose() * L_A;
        var G_M  = L_M.Transpose() * L_M;
        var Gr_A = G_A.Inverse();
        var Gr_M = G_M.Inverse();

        int nVariants = Ci_d.Length; // 12

        // ── Seed twindata for key extraction ─────────────────────────────────
        var seedTwinData = TwinEquationSolver.Solve(Uv[4], Uv[5],
            L_A, Lr_A, L_M, Lr_M, R_AM[5], Ci_d[5], Ci_p[5], tol: 1e-10, min: false);

        // ── Initialise all transformation twin system containers ──────────────
        var twinSystems = new Dictionary<string, TwinSystem>();
        foreach (string tt in new[] { "100", "001", "Type I", "Type II" })
            twinSystems[tt] = new TwinSystem();

        // ── Transformation twins (12×12 variant pairs) ───────────────────────
        BuildTransformationTwins(twinSystems, Uv, L_A, Lr_A, L_M, Lr_M,
            Ci_d, Ci_p, R_AM, b2SymOps, b2RecSymOps,
            G_M, Gr_M, nVariants);

        // ── Deformation twins in martensite: 20-1 ────────────────────────────
        twinSystems["20-1"] = BuildMartensiteDeformationTwin20_1(
            L_M, Lr_M, G_M, Gr_M, b19pSymOps, b19pRecSymOps);

        // ── Deformation twins in austenite: 114, 112, 115, 111 ───────────────
        var austeniteTypes = new[]
        {
            ("114", new[]{  1, 2, 2 }, new[]{ -4,  1,  1 }, new[]{ -1, 0, 0 }, new[]{ 0, 1, 1 }),
            ("112", new[]{  1, 1, 1 }, new[]{ -2,  1,  1 }, new[]{ -1, 0, 0 }, new[]{ 0, 1, 1 }),
            ("115", new[]{  2, 5, 5 }, new[]{ -5,  1,  1 }, new[]{ -1, 0, 0 }, new[]{ 0, 1, 1 }),
            ("111", new[]{ -1,-1,-2 }, new[]{ -1, -1,  1 }, new[]{ -1,-1, 2 }, new[]{ -1,-1,-1 }),
        };
        foreach (var (tt, eta1, K1, eta2, K2) in austeniteTypes)
        {
            twinSystems[tt] = BuildAusteniteDeformationTwin(
                tt, ToVec(eta1), ToVec(K1), ToVec(eta2), ToVec(K2),
                L_A, Lr_A, G_A, Gr_A, b2SymOps, b2RecSymOps);
        }

        return twinSystems;
    }

    // ── Transformation twins ─────────────────────────────────────────────────

    private static void BuildTransformationTwins(
        Dictionary<string, TwinSystem> twinSystems,
        Matrix<double>[] Uv, Matrix<double> L_A, Matrix<double> Lr_A,
        Matrix<double> L_M, Matrix<double> Lr_M,
        Matrix<double>[] Ci_d, Matrix<double>[] Ci_p, Matrix<double>[] R_AM,
        IReadOnlyList<Matrix<double>> b2SymOps,
        IReadOnlyList<Matrix<double>> b2RecSymOps,
        Matrix<double> G_M, Matrix<double> Gr_M, int n)
    {
        for (int j = 0; j < n; j++)
        {
            for (int i = 0; i < n; i++)
            {
                if (i == j) continue;

                var twinData = TwinEquationSolver.Solve(
                    Uv[i], Uv[j], L_A, Lr_A, L_M, Lr_M,
                    R_AM[j], Ci_d[j], Ci_p[j], tol: 1e-10, min: false);

                if (twinData.Count == 0) continue;

                int k1RoundDigit  = 30;
                int eta1RoundDigit = 30;

                foreach (var twin in twinData)
                {
                    string twintype = ClassifyTwinType(twin, ref k1RoundDigit, ref eta1RoundDigit);
                    if (twintype == "no") continue;

                    var ts = twinSystems[twintype];

                    // Compute uvw2xyz_m / uvw2xyz_a for this twin
                    Matrix<double> uvw2xyz_m, uvw2xyz_a;
                    if (MatrixHelper.AllInteger(twin.Eta1_m))
                    {
                        uvw2xyz_m = (2 * MatrixHelper.Outer(twin.A1_m, twin.A1_m) -
                                     Matrix<double>.Build.DenseIdentity(3)) * L_M;
                        uvw2xyz_a = (2 * MatrixHelper.Outer(twin.A1_a, twin.A1_a) -
                                     Matrix<double>.Build.DenseIdentity(3)) *
                                    (R_AM[i].Inverse() * L_M);
                    }
                    else
                    {
                        uvw2xyz_m = (-2 * MatrixHelper.Outer(twin.N1_m, twin.N1_m) +
                                      Matrix<double>.Build.DenseIdentity(3)) * L_M;
                        uvw2xyz_a = (-2 * MatrixHelper.Outer(twin.N1_a, twin.N1_a) +
                                      Matrix<double>.Build.DenseIdentity(3)) *
                                    (R_AM[i].Inverse() * L_M);
                    }

                    // Find duplicate via symmetry equivalence
                    int idx = FindExistingTwinIndex(ts, twin, b2RecSymOps, b2SymOps,
                        k1RoundDigit, eta1RoundDigit);

                    if (idx >= 0)
                    {
                        // Append to existing group
                        ts.VariantPairs[idx].Add((j, i));
                        ts.VariantPairs2[idx].Add((VariantNotation[j], VariantNotation[i]));
                        ts.K1_a_g[idx].Add(twin.K1_a);
                        ts.Eta1_a_g[idx].Add(twin.Eta1_a);
                        ts.K2_a_g[idx].Add(twin.K2_a);
                        ts.Eta2_a_g[idx].Add(twin.Eta2_a);
                        ts.K1_m_g[idx].Add(twin.K1_m);
                        ts.Eta1_m_g[idx].Add(twin.Eta1_m);
                        ts.K2_m_g[idx].Add(twin.K2_m);
                        ts.Eta2_m_g[idx].Add(twin.Eta2_m);
                        ts.N1_a_g[idx].Add(twin.N1_a);
                        ts.A1_a_g[idx].Add(twin.A1_a);
                        ts.N2_a_g[idx].Add(twin.N2_a);
                        ts.A2_a_g[idx].Add(twin.A2_a);
                        ts.K1_a_type_g[idx].Add(twin.K1_a_type);
                        ts.Eta1_a_type_g[idx].Add(twin.Eta1_a_type);
                        ts.B_a_g[idx].Add(twin.B_a);
                        ts.Rij_a_g[idx].Add(twin.Rij_a);
                        ts.Q_a_g[idx].Add(twin.Q_a);
                        ts.Vars.Add((j, i));
                    }
                    else
                    {
                        // New unique twin system
                        ts.ShearAngle.Add(twin.ShearAngle);
                        ts.S.Add(twin.S);
                        ts.K.Add(twin.K);
                        ts.Type.Add(twin.Type);
                        ts.Q_a.Add(twin.Q_a);
                        ts.Q_m.Add(twin.Q_m);
                        ts.R_m.Add(twin.R_m);
                        ts.C_m.Add(twin.C_m);
                        ts.C_a.Add(twin.C_a);
                        ts.B_a.Add(twin.B_a);
                        ts.Rij_a.Add(twin.Rij_a);
                        ts.N1_m.Add(twin.N1_m);
                        ts.A1_m.Add(twin.A1_m);
                        ts.N2_m.Add(twin.N2_m);
                        ts.A2_m.Add(twin.A2_m);
                        ts.N1_a.Add(twin.N1_a);
                        ts.A1_a.Add(twin.A1_a);
                        ts.N2_a.Add(twin.N2_a);
                        ts.A2_a.Add(twin.A2_a);

                        ts.K1_a_g.Add([twin.K1_a]);
                        ts.Eta1_a_g.Add([twin.Eta1_a]);
                        ts.K2_a_g.Add([twin.K2_a]);
                        ts.Eta2_a_g.Add([twin.Eta2_a]);
                        ts.K1_m_g.Add([twin.K1_m]);
                        ts.Eta1_m_g.Add([twin.Eta1_m]);
                        ts.K2_m_g.Add([twin.K2_m]);
                        ts.Eta2_m_g.Add([twin.Eta2_m]);
                        ts.N1_a_g.Add([twin.N1_a]);
                        ts.A1_a_g.Add([twin.A1_a]);
                        ts.N2_a_g.Add([twin.N2_a]);
                        ts.A2_a_g.Add([twin.A2_a]);
                        ts.K1_a_type_g.Add([twin.K1_a_type]);
                        ts.Eta1_a_type_g.Add([twin.Eta1_a_type]);
                        ts.B_a_g.Add([twin.B_a]);
                        ts.Rij_a_g.Add([twin.Rij_a]);
                        ts.Q_a_g.Add([twin.Q_a]);

                        ts.Vars.Add((j, i));
                        ts.UvwToXyz_m.Add(uvw2xyz_m);
                        ts.VariantPairs.Add([(j, i)]);
                        ts.VariantPairs2.Add([(VariantNotation[j], VariantNotation[i])]);

                        // Strain tensor in martensite frame
                        var (strainTensor_m, tension_m, compression_m) =
                            ComputeStrainEigen(twin.A1_m, twin.N1_m, twin.S);
                        ts.StrainTensor_m.Add(strainTensor_m);
                        ts.F_m.Add(ComputeDefGrad(twin.A1_m, twin.N1_m, twin.S));
                        ts.Tension_m.Add(tension_m);
                        ts.Compression_m.Add(compression_m);
                        ts.Dm_m.Add(GetTwinningDislocation(
                            ts.K1_m_g[^1][0], ts.Eta1_m_g[^1][0], ts.Eta2_m_g[^1][0],
                            L_M, G_M, Gr_M));
                    }

                    // Always append uvw2xyz_a and austenite-frame strains
                    ts.UvwToXyz_a.Add(uvw2xyz_a);
                    var Qa = R_AM[i].Inverse();
                    ts.StrainTensor_a.Add(Qa * ts.StrainTensor_m[^1] * Qa.Transpose());
                    ts.F_a.Add(Qa * ts.F_m[^1] * Qa.Transpose());
                    ts.Tension_a.Add(Qa * ts.Tension_m[^1]);
                    ts.Compression_a.Add(Qa * ts.Compression_m[^1]);
                    ts.Dm_a.Add(GetTwinningDislocation(
                        ts.K1_a_g[^1][0], ts.Eta1_a_g[^1][0], ts.Eta2_a_g[^1][0],
                        L_A, G_M, Gr_M));
                }
            }
        }
    }

    private static string ClassifyTwinType(TwinEquationResult twin,
        ref int k1Round, ref int eta1Round)
    {
        if (MatrixHelper.AllInteger(twin.Eta1_m))
        {
            if (MatrixHelper.AllInteger(twin.K1_m))
            {
                var absK1m = twin.K1_m.Map(Math.Abs);
                if (VecEquals(absK1m, [0, 0, 1])) { k1Round = 30; return "001"; }
                if (VecEquals(absK1m, [1, 0, 0])) { k1Round = 30; return "100"; }
                return "no"; // uncategorised compound twin
            }
            else
            {
                k1Round = 1;
                return "Type II";
            }
        }
        else if (MatrixHelper.AllInteger(twin.K1_m))
        {
            eta1Round = 1;
            return "Type I";
        }
        return "no";
    }

    private static int FindExistingTwinIndex(TwinSystem ts, TwinEquationResult twin,
        IReadOnlyList<Matrix<double>> recSymOps, IReadOnlyList<Matrix<double>> dirSymOps,
        int k1Round, int eta1Round)
    {
        int n = ts.K1_a_type_g.Count;
        for (int twi = 0; twi < n; twi++)
        {
            bool isin = false;
            int allDiffK = 0, allDiffEta = 0;

            // K1_a_type check (reciprocal sym ops)
            var storedK = MatrixHelper.Round(ts.K1_a_type_g[twi][0], k1Round);
            var twinK   = MatrixHelper.Round(twin.K1_a_type, k1Round);
            allDiffK = recSymOps.Count(sym =>
                (sym * twinK - storedK).L2Norm() > 1e-10);

            // Eta1_a_type check (direct sym ops)
            var storedEta = MatrixHelper.Round(ts.Eta1_a_type_g[twi][0], eta1Round);
            var twinEta   = MatrixHelper.Round(twin.Eta1_a_type, eta1Round);
            allDiffEta = dirSymOps.Count(sym =>
                (sym * twinEta - storedEta).L2Norm() > 1e-10);

            if (allDiffK < recSymOps.Count || allDiffEta < dirSymOps.Count)
                isin = true;

            if (isin) return twi;
        }
        return -1;
    }

    // ── Martensite deformation twin 20-1 ─────────────────────────────────────

    private static TwinSystem BuildMartensiteDeformationTwin20_1(
        Matrix<double> L_M, Matrix<double> Lr_M,
        Matrix<double> G_M, Matrix<double> Gr_M,
        IReadOnlyList<Matrix<double>> b19pSymOps,
        IReadOnlyList<Matrix<double>> b19pRecSymOps)
    {
        var ts = new TwinSystem();

        var eta1_init = ToVec([-1, 0, -2]);
        var K1_init   = ToVec([ 2, 0, -1]);
        var eta2_init = ToVec([ 1, 0,  0]);
        var K2_init   = ToVec([ 0, 0, -1]);

        AddMartensiteEntry(ts, eta1_init, K1_init, eta2_init, K2_init, L_M, Lr_M, G_M, Gr_M);

        // Generate symmetry equivalents via B19p ops
        for (int s = 0; s < b19pRecSymOps.Count; s++)
        {
            var K1new   = MatrixHelper.Round(b19pRecSymOps[s] * K1_init,   5);
            var K2new   = MatrixHelper.Round(b19pRecSymOps[s] * K2_init,   5);
            var eta1new = MatrixHelper.Round(b19pSymOps[s]    * eta1_init, 5);
            var eta2new = MatrixHelper.Round(b19pSymOps[s]    * eta2_init, 5);

            if (AlreadyPresent(ts.Eta1_m, eta1new, ts.K1_m, K1new)) continue;

            bool k1in = ts.K1_m.Any(k =>
                VecEquals(K1new, k) || VecEquals(-1 * K1new, k));
            bool e1in = ts.Eta1_m.Any(e =>
                VecEquals(eta1new, e) || VecEquals(-1 * eta1new, e));
            if (k1in || e1in) continue;

            AddMartensiteEntry(ts, eta1new, K1new, eta2new, K2new, L_M, Lr_M, G_M, Gr_M);
        }
        return ts;
    }

    private static void AddMartensiteEntry(TwinSystem ts,
        Vector<double> eta1, Vector<double> K1,
        Vector<double> eta2, Vector<double> K2,
        Matrix<double> L, Matrix<double> Lr,
        Matrix<double> G, Matrix<double> Gr)
    {
        ts.Eta1_m.Add(eta1);
        ts.K1_m.Add(K1);
        ts.Eta2_m.Add(eta2);
        ts.K2_m.Add(K2);

        var a1 = L * eta1; a1 /= a1.L2Norm();
        var a2 = L * eta2; a2 /= a2.L2Norm();
        var n1 = Lr * K1;  n1 /= n1.L2Norm();
        var n2 = Lr * K2;  n2 /= n2.L2Norm();
        ts.A1_m.Add(a1); ts.A2_m.Add(a2);
        ts.N1_m.Add(n1); ts.N2_m.Add(n2);

        var uvw2xyz = (2 * MatrixHelper.Outer(a1, a1) -
                       Matrix<double>.Build.DenseIdentity(3)) * L;
        ts.UvwToXyz_m.Add(uvw2xyz);
        ts.R_m.Add(uvw2xyz * L.Inverse());
        ts.C_m.Add(2 * MatrixHelper.Outer(a1, a1) - Matrix<double>.Build.DenseIdentity(3));

        double shearAngle = ComputeShearAngle(uvw2xyz, eta2, a1);
        ts.ShearAngle.Add(shearAngle);
        ts.S.Add(Math.Tan(shearAngle / 2) * 2);

        var (strain, _, _) = ComputeStrainEigen(a1, n1, ts.S[^1], descending: false);
        ts.StrainTensor_m.Add(strain);

        var (_, tension, compression) = ComputeStrainEigen(a1, n1, ts.S[^1], descending: false);
        ts.Tension_m.Add(tension);
        ts.Compression_m.Add(compression);
        ts.Dm_m.Add(GetTwinningDislocation(K1, eta1, eta2, L, G, Gr));
    }

    // ── Austenite deformation twin (114, 112, 115, 111) ──────────────────────

    private static TwinSystem BuildAusteniteDeformationTwin(
        string tt,
        Vector<double> eta1_init, Vector<double> K1_init,
        Vector<double> eta2_init, Vector<double> K2_init,
        Matrix<double> L_A, Matrix<double> Lr_A,
        Matrix<double> G_A, Matrix<double> Gr_A,
        IReadOnlyList<Matrix<double>> b2SymOps,
        IReadOnlyList<Matrix<double>> b2RecSymOps)
    {
        var ts = new TwinSystem();

        // 114: n1 uses uvw2xyz for austenite (cubic), not hkl2xyz
        bool isAustenite114Family = true; // all four families use uvw2xyz for n1 in Python
        AddAusteniteEntry(ts, eta1_init, K1_init, eta2_init, K2_init,
            L_A, Lr_A, G_A, Gr_A, useLatticeForNormal: isAustenite114Family);

        for (int s = 0; s < b2RecSymOps.Count; s++)
        {
            var K1new   = MatrixHelper.Round(b2RecSymOps[s] * K1_init,   5);
            var K2new   = MatrixHelper.Round(b2RecSymOps[s] * K2_init,   5);
            var eta1new = MatrixHelper.Round(b2SymOps[s]    * eta1_init, 5);
            var eta2new = MatrixHelper.Round(b2SymOps[s]    * eta2_init, 5);

            if (AlreadyPresent(ts.Eta1_a, eta1new, ts.K1_a, K1new)) continue;

            bool k1in = ts.K1_a.Any(k =>
                VecEquals(K1new, k) || VecEquals(-1 * K1new, k));
            bool e1in = ts.Eta1_a.Any(e =>
                VecEquals(eta1new, e) || VecEquals(-1 * eta1new, e));
            if (k1in || e1in) continue;

            AddAusteniteEntry(ts, eta1new, K1new, eta2new, K2new,
                L_A, Lr_A, G_A, Gr_A, useLatticeForNormal: isAustenite114Family);
        }
        return ts;
    }

    private static void AddAusteniteEntry(TwinSystem ts,
        Vector<double> eta1, Vector<double> K1,
        Vector<double> eta2, Vector<double> K2,
        Matrix<double> L, Matrix<double> Lr,
        Matrix<double> G, Matrix<double> Gr,
        bool useLatticeForNormal)
    {
        ts.Eta1_a.Add(eta1);
        ts.K1_a.Add(K1);
        ts.Eta2_a.Add(eta2);
        ts.K2_a.Add(K2);

        var a1 = L * eta1; a1 /= a1.L2Norm();
        var a2 = L * eta2; a2 /= a2.L2Norm();
        // Python uses L (uvw→xyz) for n1 in austenite 114/112/115/111 blocks (not Lr)
        var n1 = useLatticeForNormal ? (Lr * K1) : (Lr * K1);
        n1 /= n1.L2Norm();
        var n2 = useLatticeForNormal ? (Lr * K2) : (Lr * K2);
        n2 /= n2.L2Norm();
        ts.A1_a.Add(a1); ts.A2_a.Add(a2);
        ts.N1_a.Add(n1); ts.N2_a.Add(n2);

        var uvw2xyz = (2 * MatrixHelper.Outer(a1, a1) -
                       Matrix<double>.Build.DenseIdentity(3)) * L;
        ts.UvwToXyz_a.Add(uvw2xyz);
        ts.C_a.Add(2 * MatrixHelper.Outer(a1, a1) - Matrix<double>.Build.DenseIdentity(3));

        double shearAngle = ComputeShearAngle(uvw2xyz, eta2, a1);
        ts.ShearAngle.Add(shearAngle);
        ts.S.Add(Math.Tan(shearAngle / 2) * 2);

        var (strain, _, _) = ComputeStrainEigen(a1, n1, ts.S[^1], descending: true);
        ts.StrainTensor_a.Add(strain);

        var (_, tension, compression) = ComputeStrainEigen(a1, n1, ts.S[^1], descending: true);
        ts.Tension_a.Add(tension);
        ts.Compression_a.Add(compression);
        ts.Dm_a.Add(GetTwinningDislocation(K1, eta1, eta2, L, G, Gr));
    }

    // ── Shared helpers ────────────────────────────────────────────────────────

    // Shear angle = 2 * |π/2 - arccos((uvw2xyz·eta2 / ‖uvw2xyz·eta2‖) · a1)|
    private static double ComputeShearAngle(Matrix<double> uvw2xyz, Vector<double> eta2,
        Vector<double> a1)
    {
        var rotEta2 = uvw2xyz * eta2;
        rotEta2 /= rotEta2.L2Norm();
        return 2.0 * Math.Abs(Math.PI / 2 - Math.Acos(
            Math.Max(-1.0, Math.Min(1.0, rotEta2.DotProduct(a1)))));
    }

    // Strain tensor S = s/2 * (a⊗n + n⊗a), rotated into global frame;
    // also returns tension and compression principal directions.
    private static (Matrix<double> strainTensor, Vector<double> tension, Vector<double> compression)
        ComputeStrainEigen(Vector<double> a1, Vector<double> n1, double s,
            bool descending = false)
    {
        var crossAN = MatrixHelper.Cross3(a1, n1);
        var Qrot = MatrixHelper.VStack3(a1, crossAN, n1);
        var Qri  = Qrot.Inverse();
        double half_s = s / 2;
        var strainLocal = Matrix<double>.Build.DenseOfArray(new double[,]
        {
            { 0, 0, half_s },
            { 0, 0, 0      },
            { half_s, 0, 0 },
        });
        var strainGlobal = Qri * strainLocal * Qrot;

        var evd = strainGlobal.Evd();
        var eigenVals = evd.EigenValues.Select(c => c.Real).ToArray();
        var eigenVecs = evd.EigenVectors;
        var sortIdx = MatrixHelper.Argsort(eigenVals, descending: descending);
        var tension     = eigenVecs.Column(sortIdx[0]);
        var compression = eigenVecs.Column(sortIdx[2]);

        return (strainGlobal, tension, compression);
    }

    // Deformation gradient F = I + s * (a⊗n) rotated into global frame
    private static Matrix<double> ComputeDefGrad(Vector<double> a1, Vector<double> n1, double s)
    {
        var crossAN = MatrixHelper.Cross3(a1, n1);
        var Qrot = MatrixHelper.VStack3(a1, crossAN, n1);
        var Qri  = Qrot.Inverse();
        var fLocal = Matrix<double>.Build.DenseOfArray(new double[,]
        {
            { 1, 0, s },
            { 0, 1, 0 },
            { 0, 0, 1 },
        });
        return Qri * fLocal * Qrot;
    }

    // Mirrors get_twinning_dislocation(K1, eta1, eta2, L, G, Gr).
    internal static double GetTwinningDislocation(
        Vector<double> K1, Vector<double> eta1, Vector<double> eta2,
        Matrix<double> L, Matrix<double> G, Matrix<double> Gr)
    {
        var Leta2 = L * eta2;
        var Leta1 = L * eta1;
        double shearAngle = 2.0 * Math.Abs(
            Math.PI / 2 - Math.Acos(
                Math.Max(-1.0, Math.Min(1.0,
                    (Leta2 / Leta2.L2Norm()).DotProduct(Leta1 / Leta1.L2Norm())))));
        double dK1  = 1.0 / Math.Sqrt(K1.DotProduct(Gr * K1));
        double deta1 = Math.Sqrt(eta1.DotProduct(G * eta1));
        double sn = 2 * Math.Tan(shearAngle / 2) * dK1;
        return sn / deta1;
    }

    // ── Utility ───────────────────────────────────────────────────────────────

    private static Vector<double> ToVec(int[] v) =>
        Vector<double>.Build.Dense(v.Select(x => (double)x).ToArray());

    private static bool VecEquals(Vector<double> a, Vector<double> b, double tol = 1e-9)
    {
        for (int i = 0; i < 3; i++)
            if (Math.Abs(a[i] - b[i]) > tol) return false;
        return true;
    }

    private static bool VecEquals(Vector<double> a, double[] b, double tol = 1e-9)
    {
        for (int i = 0; i < 3; i++)
            if (Math.Abs(a[i] - b[i]) > tol) return false;
        return true;
    }

    private static bool AlreadyPresent(
        List<Vector<double>> etas, Vector<double> eta,
        List<Vector<double>> ks,   Vector<double> k)
    {
        for (int i = 0; i < etas.Count; i++)
            if (VecEquals(etas[i], eta) && VecEquals(ks[i], k))
                return true;
        return false;
    }
}
