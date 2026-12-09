using MathNet.Numerics.LinearAlgebra;
using Tessa.Crystallography;
using Xunit;

namespace Tessa.UnitTests;

// Unit tests for Phase 6 (Crystallography) math primitives.
// Numerical parity against Python golden values deferred to Phase 9.
public class CrystallographyTests
{
    // ── MatrixHelper ─────────────────────────────────────────────────────────

    [Fact]
    public void Cross3ReturnsCorrectVector()
    {
        var a = Vector<double>.Build.Dense([1, 0, 0]);
        var b = Vector<double>.Build.Dense([0, 1, 0]);
        var c = MatrixHelper.Cross3(a, b);
        Assert.Equal([0, 0, 1], c.ToArray(), ArrayEqualWithTol(1e-12));
    }

    [Fact]
    public void OuterProductMatchesNumpyOuter()
    {
        var a = Vector<double>.Build.Dense([1, 2, 3]);
        var b = Vector<double>.Build.Dense([4, 5, 6]);
        var m = MatrixHelper.Outer(a, b);
        Assert.Equal(4,  m[0, 0], precision: 12);
        Assert.Equal(10, m[1, 1], precision: 12);
        Assert.Equal(18, m[2, 2], precision: 12);
        Assert.Equal(5,  m[0, 1], precision: 12);
        Assert.Equal(12, m[1, 2], precision: 12);
    }

    [Fact]
    public void SqrtmOfIdentityIsIdentity()
    {
        var I = Matrix<double>.Build.DenseIdentity(3);
        var sq = MatrixHelper.Sqrtm(I);
        AssertMatrixApprox(sq, I);
    }

    [Fact]
    public void SqrtmOfDiagonalIsCorrect()
    {
        var d = Matrix<double>.Build.DenseOfDiagonalArray([4.0, 9.0, 16.0]);
        var sq = MatrixHelper.Sqrtm(d);
        var expected = Matrix<double>.Build.DenseOfDiagonalArray([2.0, 3.0, 4.0]);
        AssertMatrixApprox(sq, expected);
    }

    [Fact]
    public void ArgsortAscending()
    {
        var idx = MatrixHelper.Argsort([3.0, 1.0, 2.0]);
        Assert.Equal([1, 2, 0], idx);
    }

    [Fact]
    public void ArgsortDescending()
    {
        var idx = MatrixHelper.Argsort([3.0, 1.0, 2.0], descending: true);
        Assert.Equal([0, 2, 1], idx);
    }

    // ── CrystalOrientation ───────────────────────────────────────────────────

    [Fact]
    public void Eu2MatOfZeroAnglesIsIdentity()
    {
        var m = CrystalOrientation.Eu2Mat(0, 0, 0);
        AssertMatrixApprox(m, Matrix<double>.Build.DenseIdentity(3));
    }

    [Fact]
    public void Eu2MatAndInverseRoundTrip()
    {
        double phi1 = 0.3, phi = 0.5, phi2 = 0.7;
        var m = CrystalOrientation.Eu2Mat(phi1, phi, phi2);
        var (p1, p, p2) = CrystalOrientation.EulerAnglesFromMatrix(m);
        var m2 = CrystalOrientation.Eu2Mat(p1, p, p2);
        AssertMatrixApprox(m, m2);
    }

    [Fact]
    public void Eu2MatProducesOrthogonalMatrix()
    {
        var m = CrystalOrientation.Eu2Mat(1.0, 0.8, 0.5);
        var I = Matrix<double>.Build.DenseIdentity(3);
        AssertMatrixApprox(m * m.Transpose(), I);
    }

    // ── LatticeVectors ────────────────────────────────────────────────────────

    [Fact]
    public void CubicLatticeMatrixIsScaledIdentity()
    {
        var L = LatticeVectors.AsMatrix(new LatticeParameters("cubic", A: 3.015));
        double a = 3.015;
        Assert.Equal(a, L[0, 0], precision: 12);
        Assert.Equal(a, L[1, 1], precision: 12);
        Assert.Equal(a, L[2, 2], precision: 12);
        Assert.Equal(0, L[0, 1], precision: 12);
    }

    [Fact]
    public void MonoclinicLatticeColumnCHasExpectedZ()
    {
        double beta = 96.8 * Math.PI / 180.0;
        var p = new LatticeParameters("monoclinic", A: 2.889, B: 4.12, C: 4.622, Beta: beta);
        var L = LatticeVectors.AsMatrix(p);
        Assert.Equal(4.622 * Math.Sin(beta), L[2, 2], precision: 10);
    }

    [Fact]
    public void ReciprocalLatticeIsInverseTranspose()
    {
        var L = LatticeVectors.AsMatrix(new LatticeParameters("cubic", A: 3.015));
        var Lr = LatticeVectors.ReciprocalMatrix(L);
        var I = Matrix<double>.Build.DenseIdentity(3);
        AssertMatrixApprox(Lr * L.Transpose(), I);
    }

    // ── VectorMiller ──────────────────────────────────────────────────────────

    [Fact]
    public void FlipVectorLeavesPositiveVectorUnchanged()
    {
        var v = Vector<double>.Build.Dense([1.0, 2.0, 3.0]);
        var (vm, c) = VectorMiller.FlipVector(v);
        Assert.Equal(1.0, c, precision: 12);
        Assert.Equal(1.0, vm[0], precision: 9);
    }

    [Fact]
    public void FlipVectorFlipsAllNegativeVector()
    {
        var v = Vector<double>.Build.Dense([-1.0, -2.0, -3.0]);
        var (vm, c) = VectorMiller.FlipVector(v);
        Assert.Equal(-1.0, c, precision: 12);
        Assert.True(vm.All(x => x > 0));
    }

    [Fact]
    public void Vector2MillerReducesSimpleRatios()
    {
        // [2, 2, 2] → [1, 1, 1]
        var v = Vector<double>.Build.Dense([2.0, 2.0, 2.0]);
        var m = VectorMiller.Vector2Miller(v);
        Assert.Equal(1.0, Math.Abs(m[0]), precision: 3);
        Assert.Equal(1.0, Math.Abs(m[1]), precision: 3);
        Assert.Equal(1.0, Math.Abs(m[2]), precision: 3);
    }

    // ── NiTiSymmetry ──────────────────────────────────────────────────────────

    [Fact]
    public void B2Has48SymmetryOperations()
    {
        Assert.Equal(48, NiTiSymmetry.B2SymOps.Count);
    }

    [Fact]
    public void B19pHas4SymmetryOperations()
    {
        Assert.Equal(4, NiTiSymmetry.B19pSymOps.Count);
    }

    [Fact]
    public void B2LastOpIsIdentity()
    {
        var I = Matrix<double>.Build.DenseIdentity(3);
        AssertMatrixApprox(NiTiSymmetry.B2SymOps[47], I);
    }

    // The crystals-ordered tables hold the same operations as the CIF tables, in the order
    // of the Python `crystals` package: identity first, then the inversion.
    [Fact]
    public void CrystalsOrderIsAPermutationOfTheCifOrder()
    {
        foreach (var (cif, crystals) in new[]
                 {
                     (NiTiSymmetry.B2SymOps, NiTiSymmetry.B2SymOpsCrystals),
                     (NiTiSymmetry.B19pSymOps, NiTiSymmetry.B19pSymOpsCrystals),
                 })
        {
            Assert.Equal(cif.Count, crystals.Count);
            var cifKeys = cif.Select(m => string.Join(",", m.ToRowMajorArray())).Order().ToList();
            var crystalsKeys = crystals.Select(m => string.Join(",", m.ToRowMajorArray())).Order().ToList();
            Assert.Equal(cifKeys, crystalsKeys);
            Assert.Equal(crystalsKeys.Count, crystalsKeys.Distinct().Count());
            AssertMatrixApprox(crystals[0], Matrix<double>.Build.DenseIdentity(3));
            AssertMatrixApprox(crystals[1], -Matrix<double>.Build.DenseIdentity(3));
        }
    }

    // The order changes only the signs of the {114} variants, not which variants exist.
    [Fact]
    public void SymmetryOrderOnlyChangesVariantSigns()
    {
        var cif = TwinningService.CatalogFor(SymmetryOrder.Cif)["114"];
        var crystals = TwinningService.CatalogFor(SymmetryOrder.Crystals)["114"];
        Assert.Equal(cif.N1_a.Count, crystals.N1_a.Count);

        string Key(Vector<double> n, Vector<double> a)
        {
            // (n, a) and (−n, −a) are the same variant: fix the sign by n's first non-zero component.
            double sign = n.First(c => Math.Abs(c) > 1e-12) > 0 ? 1 : -1;
            return string.Join(",", n.Concat(a).Select(c => Math.Round(sign * c, 9) + 0.0));
        }
        var cifKeys = cif.N1_a.Zip(cif.A1_a, Key).Order().ToList();
        var crystalsKeys = crystals.N1_a.Zip(crystals.A1_a, Key).Order().ToList();
        Assert.Equal(cifKeys, crystalsKeys);

        // …but some variants carry the opposite sign.
        string Signed(Vector<double> n) => string.Join(",", n.Select(c => Math.Round(c, 9) + 0.0));
        Assert.NotEqual(cif.N1_a.Select(Signed).Order(), crystals.N1_a.Select(Signed).Order());
    }

    [Fact]
    public void B2FirstOpMatchesCifEntry1()
    {
        // CIF op 1: 'z, y, -x' → [[0,0,1],[0,1,0],[-1,0,0]]
        var expected = Matrix<double>.Build.DenseOfArray(new double[,]
        {
            {  0, 0, 1 },
            {  0, 1, 0 },
            { -1, 0, 0 },
        });
        AssertMatrixApprox(NiTiSymmetry.B2SymOps[0], expected);
    }

    [Fact]
    public void AllB2OpsAreOrthogonal()
    {
        var I = Matrix<double>.Build.DenseIdentity(3);
        foreach (var op in NiTiSymmetry.B2SymOps)
            AssertMatrixApprox(op * op.Transpose(), I, tol: 1e-10);
    }

    [Fact]
    public void B19pOp2IsNegativeMirror()
    {
        // -x, y+1/2, -z → [[-1,0,0],[0,1,0],[0,0,-1]]
        var expected = Matrix<double>.Build.DenseOfArray(new double[,]
        {
            { -1, 0, 0 },
            {  0, 1, 0 },
            {  0, 0,-1 },
        });
        AssertMatrixApprox(NiTiSymmetry.B19pSymOps[1], expected);
    }

    // ── LatticeCorrespondence ─────────────────────────────────────────────────

    [Fact]
    public void LatticeCorrespondenceReturns12Variants()
    {
        var (Cd, CiD, Cp, CiP) = LatticeCorrespondence.B19pB2LatticeCorrespondence();
        Assert.Equal(12, Cd.Length);
        Assert.Equal(12, CiD.Length);
        Assert.Equal(12, Cp.Length);
        Assert.Equal(12, CiP.Length);
    }

    [Fact]
    public void CdAndCiDAreInverse()
    {
        var (Cd, CiD, _, _) = LatticeCorrespondence.B19pB2LatticeCorrespondence();
        var I = Matrix<double>.Build.DenseIdentity(3);
        for (int v = 0; v < 12; v++)
            AssertMatrixApprox(Cd[v] * CiD[v], I, tol: 1e-10);
    }

    // ── DefGradient ───────────────────────────────────────────────────────────

    [Fact]
    public void DefGradientReturns12Variants()
    {
        var L_A = LatticeVectors.AsMatrix(new LatticeParameters("cubic", A: 3.015));
        var L_M = LatticeVectors.AsMatrix(new LatticeParameters(
            "monoclinic", A: 2.889, B: 4.12, C: 4.622, Beta: 96.8 * Math.PI / 180.0));
        var (Cd, _, _, _) = LatticeCorrespondence.B19pB2LatticeCorrespondence();
        var (F_AM, U_AM, Q_M, T_MA, T_AM) = DefGradient.Compute(Cd, L_A, L_M);
        Assert.Equal(12, U_AM.Length);
    }

    [Fact]
    public void StretchTensorsAreSymmetric()
    {
        var L_A = LatticeVectors.AsMatrix(new LatticeParameters("cubic", A: 3.015));
        var L_M = LatticeVectors.AsMatrix(new LatticeParameters(
            "monoclinic", A: 2.889, B: 4.12, C: 4.622, Beta: 96.8 * Math.PI / 180.0));
        var (Cd, _, _, _) = LatticeCorrespondence.B19pB2LatticeCorrespondence();
        var (_, U_AM, _, _, _) = DefGradient.Compute(Cd, L_A, L_M);
        foreach (var u in U_AM)
            AssertMatrixApprox(u, u.Transpose(), tol: 1e-8);
    }

    [Fact]
    public void RotationMatricesAreOrthogonal()
    {
        var L_A = LatticeVectors.AsMatrix(new LatticeParameters("cubic", A: 3.015));
        var L_M = LatticeVectors.AsMatrix(new LatticeParameters(
            "monoclinic", A: 2.889, B: 4.12, C: 4.622, Beta: 96.8 * Math.PI / 180.0));
        var (Cd, _, _, _) = LatticeCorrespondence.B19pB2LatticeCorrespondence();
        var (_, _, Q_M, _, _) = DefGradient.Compute(Cd, L_A, L_M);
        var I = Matrix<double>.Build.DenseIdentity(3);
        foreach (var q in Q_M)
            AssertMatrixApprox(q * q.Transpose(), I, tol: 1e-8);
    }

    // ── TwinEquationSolver ────────────────────────────────────────────────────

    [Fact]
    public void TwinEquationOnIdenticalStretchesReturnsEmpty()
    {
        var L_A = LatticeVectors.AsMatrix(new LatticeParameters("cubic", A: 3.015));
        var L_M = LatticeVectors.AsMatrix(new LatticeParameters(
            "monoclinic", A: 2.889, B: 4.12, C: 4.622, Beta: 96.8 * Math.PI / 180.0));
        var (Cd, CiD, Cp, CiP) = LatticeCorrespondence.B19pB2LatticeCorrespondence();
        var Lr_A = LatticeVectors.ReciprocalMatrix(L_A);
        var Lr_M = LatticeVectors.ReciprocalMatrix(L_M);
        var (_, U_AM, _, _, T_AM) = DefGradient.Compute(Cd, L_A, L_M);

        // Uj == Ui → eigenvalue 1 everywhere → no solution (Lambda[1] - 1 >= tol expected)
        var result = TwinEquationSolver.Solve(
            U_AM[0], U_AM[0], L_A, Lr_A, L_M, Lr_M,
            T_AM[0], CiD[0], CiP[0], tol: 1e-10, min: false);

        Assert.Empty(result);
    }

    [Fact]
    public void TwinEquationOnDifferentStretchesMayProduceSolutions()
    {
        var L_A = LatticeVectors.AsMatrix(new LatticeParameters("cubic", A: 3.015));
        var L_M = LatticeVectors.AsMatrix(new LatticeParameters(
            "monoclinic", A: 2.889, B: 4.12, C: 4.622, Beta: 96.8 * Math.PI / 180.0));
        var Lr_A = LatticeVectors.ReciprocalMatrix(L_A);
        var Lr_M = LatticeVectors.ReciprocalMatrix(L_M);
        var (Cd, CiD, Cp, CiP) = LatticeCorrespondence.B19pB2LatticeCorrespondence();
        var (_, U_AM, _, _, T_AM) = DefGradient.Compute(Cd, L_A, L_M);

        // Variant pair (4,5) used in Python as the seed pair
        var result = TwinEquationSolver.Solve(
            U_AM[4], U_AM[5], L_A, Lr_A, L_M, Lr_M,
            T_AM[5], CiD[5], CiP[5], tol: 1e-10, min: false);

        // Result count is 0 or 2 (even if no real twin, count must be even or zero)
        Assert.True(result.Count == 0 || result.Count == 2);
    }

    // ── GetTwinningDislocation ────────────────────────────────────────────────

    [Fact]
    public void TwinningDislocationIsPositive()
    {
        var L = LatticeVectors.AsMatrix(new LatticeParameters("cubic", A: 3.015));
        var G = L.Transpose() * L;
        var Gr = G.Inverse();
        var K1   = Vector<double>.Build.Dense([-1, -1, 1]);
        var eta1 = Vector<double>.Build.Dense([-1, -1, -2]);
        var eta2 = Vector<double>.Build.Dense([-1, -1,  2]);

        double dm = NiTiTwinningCalculator.GetTwinningDislocation(K1, eta1, eta2, L, G, Gr);
        Assert.True(dm > 0, $"Expected positive dm but got {dm}");
    }

    // ── NiTiTwinning integration smoke test ───────────────────────────────────

    [Fact]
    public void NiTiTwinningProducesExpectedTwinTypes()
    {
        var L_A = LatticeVectors.AsMatrix(new LatticeParameters("cubic", A: 3.015));
        var Lr_A = LatticeVectors.ReciprocalMatrix(L_A);
        var L_M = LatticeVectors.AsMatrix(new LatticeParameters(
            "monoclinic", A: 2.889, B: 4.12, C: 4.622, Beta: 96.8 * Math.PI / 180.0));
        var Lr_M = LatticeVectors.ReciprocalMatrix(L_M);
        var (Cd, CiD, Cp, CiP) = LatticeCorrespondence.B19pB2LatticeCorrespondence();
        var (_, U_AM, _, _, T_AM) = DefGradient.Compute(Cd, L_A, L_M);

        var systems = NiTiTwinningCalculator.Compute(
            U_AM, L_A, Lr_A, L_M, Lr_M, CiD, CiP, T_AM,
            NiTiSymmetry.B2SymOps, NiTiSymmetry.B2RecSymOps,
            NiTiSymmetry.B19pSymOps, NiTiSymmetry.B19pRecSymOps);

        foreach (string tt in new[] { "100", "001", "Type I", "Type II", "20-1", "114", "112", "115", "111" })
            Assert.True(systems.ContainsKey(tt), $"Missing twin type '{tt}'");
    }

    [Fact]
    public void TwinSystem114HasNonZeroS()
    {
        var L_A = LatticeVectors.AsMatrix(new LatticeParameters("cubic", A: 3.015));
        var Lr_A = LatticeVectors.ReciprocalMatrix(L_A);
        var L_M = LatticeVectors.AsMatrix(new LatticeParameters(
            "monoclinic", A: 2.889, B: 4.12, C: 4.622, Beta: 96.8 * Math.PI / 180.0));
        var Lr_M = LatticeVectors.ReciprocalMatrix(L_M);
        var (Cd, CiD, Cp, CiP) = LatticeCorrespondence.B19pB2LatticeCorrespondence();
        var (_, U_AM, _, _, T_AM) = DefGradient.Compute(Cd, L_A, L_M);

        var systems = NiTiTwinningCalculator.Compute(
            U_AM, L_A, Lr_A, L_M, Lr_M, CiD, CiP, T_AM,
            NiTiSymmetry.B2SymOps, NiTiSymmetry.B2RecSymOps,
            NiTiSymmetry.B19pSymOps, NiTiSymmetry.B19pRecSymOps);

        var ts114 = systems["114"];
        Assert.True(ts114.S.Count > 0);
        Assert.True(ts114.S[0] > 0, $"s[0] = {ts114.S[0]}");
        Assert.True(ts114.N1_a.Count > 0);
        Assert.True(ts114.A1_a.Count > 0);
        Assert.True(ts114.C_a.Count > 0);
    }

    // ── TwinningService smoke test ─────────────────────────────────────────────

    [Fact]
    public void GenerateTwinParametersReturnsSameLengthAsInput()
    {
        var orientations = new List<IReadOnlyList<double>>
        {
            new double[] { 0.1, 0.5, 0.2 },
            new double[] { 0.3, 0.8, 0.4 },
            new double[] { 1.2, 0.3, 0.7 },
        };
        var result = TwinningService.GenerateTwinParameters(0.03, orientations, "StrainSymGLTwin");
        Assert.Equal(3, result.LamellaOrientations.Count);
        Assert.Equal(3, result.Normals.Count);
        Assert.Equal(3, result.Propensities.Count);
        Assert.Equal(3, result.VolumeFractions.Count);
        Assert.Equal(3, result.Strains.Count);
    }

    [Fact]
    public void GenerateTwinParametersIsDeterministicAcrossCalls()
    {
        var orientations = new List<IReadOnlyList<double>> { new double[] { 0.1, 0.5, 0.2 } };
        var r1 = TwinningService.GenerateTwinParameters(0.03, orientations, "StrainSymGLTwin");
        var r2 = TwinningService.GenerateTwinParameters(0.03, orientations, "StrainSymGLTwin");
        Assert.Equal(r1.Normals[0], r2.Normals[0]);
        Assert.Equal(r1.VolumeFractions, r2.VolumeFractions);
        Assert.Equal(r1.Propensities, r2.Propensities);
    }

    // The sample-frame lamella eigenstrain is sym(b ⊗ n) with n the grain's twinning normal: no
    // in-plane strain on the twinning plane (compatible across it), and its zz component (the
    // loading direction) is the twinning strain that sets the volume fraction, ε / E (Eq. 3.5).
    [Fact]
    public void LamellaEigenstrainIsCompatibleAcrossTheTwinningPlane()
    {
        var orientations = new List<IReadOnlyList<double>>
        {
            new double[] { 0.1, 0.5, 0.2 },
            new double[] { 0.3, 0.8, 0.4 },
            new double[] { 1.2, 0.3, 0.7 },
            new double[] { 2.5, 1.1, 5.9 },
        };
        const double epsilon = 0.03;
        var result = TwinningService.GenerateTwinParameters(epsilon, orientations, "StrainSymGLTwin");
        Assert.Equal(orientations.Count, result.LamellaEigenstrains.Count);
        for (int i = 0; i < orientations.Count; i++)
        {
            var e = result.LamellaEigenstrains[i];
            var E = Matrix<double>.Build.DenseOfArray(new[,]
            {
                { e[0], e[5], e[4] },
                { e[5], e[1], e[3] },
                { e[4], e[3], e[2] },
            });
            var n = Vector<double>.Build.DenseOfEnumerable(result.Normals[i]).Normalize(2);
            var P = Matrix<double>.Build.DenseIdentity(3) - n.OuterProduct(n);
            Assert.True((P * E * P).FrobeniusNorm() < 1e-12, $"grain {i}: in-plane eigenstrain {(P * E * P).FrobeniusNorm()}");
            Assert.True(E.FrobeniusNorm() > 0.01);
            double fraction = result.VolumeFractions[i];
            if (fraction is > 0 and < 1)
                Assert.Equal(epsilon, fraction * e[2], 12);
        }
    }

    [Fact]
    public void TwinSystemCatalogIsComputedOnce()
    {
        Assert.Same(TwinningService.Catalog, TwinningService.Catalog);
    }

    // Each austenite deformation-twin family {K1}<η1> has 12 crystallographically
    // distinct variants in the cubic B2 lattice. The original code keeps a symmetry-
    // equivalent variant when either K1 or η1 is new (up to sign).
    [Theory]
    [InlineData("114")]
    [InlineData("112")]
    [InlineData("115")]
    [InlineData("111")]
    public void AusteniteDeformationTwinFamiliesHaveTwelveVariants(string family)
    {
        var ts = TwinningService.Catalog[family];
        Assert.Equal(12, ts.N1_a.Count);
        Assert.Equal(12, ts.A1_a.Count);
        Assert.Equal(12, ts.C_a.Count);
    }

    [Fact]
    public void AusteniteVariantsAreDistinctTwinningSystems()
    {
        foreach (var family in new[] { "114", "112", "115", "111" })
        {
            var ts = TwinningService.Catalog[family];
            for (int i = 0; i < ts.N1_a.Count; i++)
            {
                // Shear direction lies in the twinning plane.
                Assert.True(Math.Abs(ts.N1_a[i].DotProduct(ts.A1_a[i])) < 1e-12, $"{family}[{i}]");
                for (int j = 0; j < i; j++)
                {
                    bool samePlane = Math.Abs(Math.Abs(ts.N1_a[i].DotProduct(ts.N1_a[j])) - 1) < 1e-12;
                    bool sameDirection = Math.Abs(Math.Abs(ts.A1_a[i].DotProduct(ts.A1_a[j])) - 1) < 1e-12;
                    Assert.False(samePlane && sameDirection, $"{family}: variants {j} and {i} coincide");
                }
            }
        }
    }

    [Theory]
    [InlineData(new[] { 0.5, -0.6, 0.6 }, new[] { 0.5, -0.6, 0.6 })]
    [InlineData(new[] { -0.5, 0.6, 0.6 }, new[] { 0.5, -0.6, -0.6 })]
    [InlineData(new[] { 0.0, -1.0, 0.0 }, new[] { 0.0, 1.0, 0.0 })]
    [InlineData(new[] { 0.0, 0.0, 0.0 }, new[] { 0.0, 0.0, 0.0 })]
    public void CanonicalSignMakesFirstNonZeroComponentPositive(double[] normal, double[] expected)
    {
        Assert.Equal(expected, TwinningService.CanonicalSign(normal));
    }

    [Fact]
    public void StrainDictionaryHasExpectedKeys()
    {
        var orientations = new List<IReadOnlyList<double>> { new double[] { 0.0, 0.0, 0.0 } };
        var result = TwinningService.GenerateTwinParameters(0.03, orientations, "StrainSymGLTwin");
        var strain = result.Strains[0];
        foreach (var key in new[] { "xx", "yy", "zz", "xy", "yz", "zx" })
            Assert.True(strain.ContainsKey(key), $"Missing strain key: {key}");
    }

    [Fact]
    public void VolumeFractionsClampedToUnitInterval()
    {
        var orientations = new List<IReadOnlyList<double>> { new double[] { 0.1, 0.5, 0.2 } };
        var result = TwinningService.GenerateTwinParameters(0.03, orientations, "StrainSymGLTwin");
        foreach (double vf in result.VolumeFractions)
            Assert.InRange(vf, 0.0, 1.0);
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static void AssertMatrixApprox(Matrix<double> actual, Matrix<double> expected,
        double tol = 1e-12)
    {
        for (int r = 0; r < 3; r++)
        for (int c = 0; c < 3; c++)
            Assert.True(Math.Abs(actual[r, c] - expected[r, c]) <= tol,
                $"M[{r},{c}]: expected {expected[r, c]}, got {actual[r, c]}");
    }

    private static EqualityComparer<double[]> ArrayEqualWithTol(double tol) =>
        EqualityComparer<double[]>.Create(
            (a, b) => a != null && b != null && a.Length == b.Length &&
                      a.Zip(b, (x, y) => Math.Abs(x - y) <= tol).All(ok => ok),
            obj => obj?.GetHashCode() ?? 0);
}

public sealed class IpfColoringTests
{
    [Theory]
    [InlineData(0, 0, 1, 1, 0, 0)]
    [InlineData(1, 0, 1, 0, 1, 0)]
    [InlineData(1, 1, 1, 0, 0, 1)]
    [InlineData(0, -1, 0, 1, 0, 0)]
    [InlineData(-1, 1, 0, 0, 1, 0)]
    public void CornersOfTheStandardTriangle(double x, double y, double z, double r, double g, double b)
    {
        var (cr, cg, cb) = Tessa.Crystallography.IpfColoring.Reduced(x, y, z);
        Assert.Equal(r, cr, 12);
        Assert.Equal(g, cg, 12);
        Assert.Equal(b, cb, 12);
    }

    [Fact]
    public void OrientationRotatesTheSampleDirection()
    {
        // Identity: z in the sample is [001] in the crystal (red); Φ = 45° about x makes it
        // [011] (green); the symmetric equivalents of a direction get the same colour.
        Assert.Equal((1.0, 0.0, 0.0), Tessa.Crystallography.IpfColoring.Cubic([0, 0, 0], [0, 0, 1]));
        var (r, g, b) = Tessa.Crystallography.IpfColoring.Cubic([0, Math.PI / 4, 0], [0, 0, 1]);
        Assert.Equal(0, r, 12);
        Assert.Equal(1, g, 12);
        Assert.Equal(0, b, 12);
        Assert.Equal(
            Tessa.Crystallography.IpfColoring.Cubic([0.3, 0.7, 1.1], [0, 0, 1]),
            Tessa.Crystallography.IpfColoring.Cubic([0.3, 0.7, 1.1], [0, 0, -1]));
    }

    // ── Cubic disorientation ─────────────────────────────────────────────────

    private static double[,] Mul(double[,] a, double[,] b)
    {
        var c = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                for (int k = 0; k < 3; k++)
                    c[i, j] += a[i, k] * b[k, j];
        return c;
    }

    // Rotation by angle t about the unit axis n (Rodrigues).
    private static double[,] AxisAngle(double[] n, double t)
    {
        double c = Math.Cos(t), s = Math.Sin(t);
        double[,] k = { { 0, -n[2], n[1] }, { n[2], 0, -n[0] }, { -n[1], n[0], 0 } };
        var r = new double[3, 3];
        for (int i = 0; i < 3; i++)
            for (int j = 0; j < 3; j++)
                r[i, j] = (i == j ? c : 0) + (1 - c) * n[i] * n[j] + s * k[i, j];
        return r;
    }

    [Fact]
    public void CubeHasTwentyFourDistinctRotations()
    {
        var rs = CubicDisorientation.Rotations;
        Assert.Equal(24, rs.Count);
        string Key(double[,] m) => string.Join(",", m.Cast<double>());
        Assert.Equal(24, rs.Select(Key).Distinct().Count());
        // Closed under multiplication.
        var keys = rs.Select(Key).ToHashSet();
        Assert.All(rs, a => Assert.All(rs, b => Assert.Contains(Key(Mul(a, b)), keys)));
    }

    [Fact]
    public void DisorientationIgnoresCrystalSymmetryAndFindsKnownAngles()
    {
        var g = CubicDisorientation.Matrix([0.3, 0.7, 1.1]);
        Assert.Equal(0, CubicDisorientation.Angle(g, g), 7);
        Assert.All(CubicDisorientation.Rotations, s => Assert.Equal(0, CubicDisorientation.Angle(g, Mul(s, g)), 7));
        double u = 1 / Math.Sqrt(3);
        // Σ3: 60° about <111>; 45° about <001>; 90° about <001> is a symmetry (0°).
        Assert.Equal(60, CubicDisorientation.Angle(g, Mul(AxisAngle([u, u, u], Math.PI / 3), g)) * 180 / Math.PI, 9);
        Assert.Equal(45, CubicDisorientation.Angle(g, Mul(AxisAngle([0, 0, 1], Math.PI / 4), g)) * 180 / Math.PI, 9);
        Assert.Equal(0, CubicDisorientation.Angle(g, Mul(AxisAngle([0, 0, 1], Math.PI / 2), g)), 7);
        // Symmetric in its arguments.
        var h = CubicDisorientation.Matrix([2.0, 0.4, 5.0]);
        Assert.Equal(CubicDisorientation.Angle(g, h), CubicDisorientation.Angle(h, g), 12);
        // inn: 6/5 for equal orientations, invariant under symmetry.
        Assert.Equal(1.2, CubicDisorientation.InnerProduct(g, g), 12);
        Assert.Equal(CubicDisorientation.InnerProduct(g, h), CubicDisorientation.InnerProduct(Mul(CubicDisorientation.Rotations[7], g), h), 12);
    }

    [Fact]
    public void UniformPairsFollowMackenzie()
    {
        // Mackenzie (1958), cubic: mean ≈ 40.7°, maximum ≈ 62.8°.
        var a = CubicDisorientation.MackenzieSample(50_000, 3).Select(x => x * 180 / Math.PI).ToArray();
        Assert.InRange(a.Average(), 40.5, 41.0);
        Assert.True(a.Max() <= CubicDisorientation.MaxDegrees);
        Assert.Contains(a, x => x > 60);
    }

    [Fact]
    public void RandomLabellingDetectsAlikeNeighboursOnly()
    {
        // A chain of 200 grains: neighbours are i, i + 1.
        var pairs = Enumerable.Range(0, 199).Select(i => (i, i + 1)).ToList();
        var random = new Random(5);
        var independent = Enumerable.Range(0, 200).Select(_ => CubicDisorientation.RandomRotation(random)).ToList();
        // Slowly turning orientations: neighbours 1° apart.
        var turning = Enumerable.Range(0, 200).Select(i => AxisAngle([0.6, 0, 0.8], i * Math.PI / 180)).ToList();

        var free = OrientationStatistics.RandomLabelling(independent, pairs, 199, 1);
        var alike = OrientationStatistics.RandomLabelling(turning, pairs, 199, 1);
        Assert.Equal(2, free.Count);
        Assert.True(free[0].PValue > 0.05);
        Assert.Equal(0.01, alike[0].PValue, 12);   // the smallest possible with 199 permutations, two-sided
        Assert.True(alike[0].Observed < alike[0].NullMean);
        Assert.True(alike[1].Observed > alike[1].NullMean); // inn: larger for alike orientations
        var randomPairs = OrientationStatistics.RandomPairAngles(independent, 1000, 2);
        Assert.Equal(1000, randomPairs.Length);
    }

    // One orientation written by Neper 4.10 in every descriptor (neper -T -n 12 -id 9 -ori random
    // -oricrysym cubic -oridescriptor …; cells 1 and 2): all give Neper's own rotmat.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void NeperDescriptorsGiveTheSameMatrix(int cell)
    {
        var rows = new (string Descriptor, double[] Values)[][]
        {
            [
                ("rotmat:passive", [0.689487737073, 0.118533584794, 0.714532329361, -0.455793854590, 0.837699092516, 0.300852443094, -0.562901965305, -0.533113514810, 0.631610131159]),
                ("euler-bunge:passive", [-46.556850660250, 50.830984753785, 67.166568854953]),
                ("euler-bunge:active", [112.833431145047, 50.830984753785, -133.443149339750]),
                ("euler-kocks:passive", [223.443149339750, 50.830984753785, 22.833431145047]),
                ("euler-roe:passive", [223.443149339750, 50.830984753785, 157.166568854953]),
                ("axis-angle:passive", [0.511607674978, -0.783659312754, 0.352328920808, 54.591753932451]),
                ("rodrigues:passive", [0.264013790145, -0.404405319664, 0.181818409515]),
                ("rodrigues:active", [-0.264013790145, 0.404405319664, -0.181818409515]),
                ("quaternion:passive", [0.888650235012, 0.234615916658, -0.359374882360, 0.161572972345]),
            ],
            [
                ("rotmat:passive", [0.976039304720, -0.034035948261, 0.214915866952, -0.072075884876, 0.881361414762, 0.466912329445, -0.205310356439, -0.471215036681, 0.857790211383]),
                ("euler-bunge:passive", [-23.542957753503, 30.930633955884, 24.716222708538]),
                ("euler-bunge:active", [155.283777291462, 30.930633955884, -156.457042246497]),
                ("euler-kocks:passive", [246.457042246497, 30.930633955884, 65.283777291462]),
                ("euler-roe:passive", [246.457042246497, 30.930633955884, 114.716222708538]),
                ("axis-angle:passive", [0.911998930062, -0.408522211328, 0.036980459951, 30.952335506228]),
                ("rodrigues:passive", [0.252511212366, -0.113110263029, 0.010239026021]),
                ("rodrigues:active", [-0.252511212366, 0.113110263029, -0.010239026021]),
                ("quaternion:passive", [0.963741527961, 0.243355541633, -0.109009057719, 0.009867774582]),
            ],
        };
        var expected = NeperOrientation.Matrix(rows[cell][0].Descriptor, rows[cell][0].Values);
        foreach (var (descriptor, values) in rows[cell])
        {
            var g = NeperOrientation.Matrix(descriptor, values);
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    Assert.True(Math.Abs(g[i, j] - expected[i, j]) < 1e-9, $"{descriptor}: g[{i},{j}] = {g[i, j]}, rotmat {expected[i, j]}");
            // Back to Bunge angles and forward again.
            var e = NeperOrientation.EulerBunge(g);
            var again = NeperOrientation.Matrix("euler-bunge", e.Select(a => a * 180 / Math.PI).ToArray());
            for (int i = 0; i < 3; i++)
                for (int j = 0; j < 3; j++)
                    Assert.Equal(g[i, j], again[i, j], 9);
        }
        Assert.Throws<FormatException>(() => NeperOrientation.Matrix("miller", [1, 0, 0]));
        Assert.Throws<FormatException>(() => NeperOrientation.Matrix("rotmat", [1, 0, 0]));
    }
}
