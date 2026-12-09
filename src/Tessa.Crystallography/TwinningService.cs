using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Crystallography;

// Entry point — mirrors parameters.generate_twin_parameters().
public static class TwinningService
{
    // NiTi lattice parameters (no config override exists).
    private static readonly LatticeParameters ParentParams =
        new("cubic", A: 3.015);
    private static readonly LatticeParameters ProductParams =
        new("monoclinic", A: 2.889, B: 4.12, C: 4.622, Beta: 96.8 * Math.PI / 180.0);

    // The twin systems depend only on the lattice constants and the order of the symmetry
    // operations, so they are computed once per order and process and shared (read-only).
    private static readonly Lazy<IReadOnlyDictionary<string, TwinSystem>> TwinSystemsCif =
        new(() => ComputeTwinSystems(SymmetryOrder.Cif));
    private static readonly Lazy<IReadOnlyDictionary<string, TwinSystem>> TwinSystemsCrystals =
        new(() => ComputeTwinSystems(SymmetryOrder.Crystals));

    internal static IReadOnlyDictionary<string, TwinSystem> Catalog => TwinSystemsCif.Value;

    internal static IReadOnlyDictionary<string, TwinSystem> CatalogFor(SymmetryOrder order) =>
        order == SymmetryOrder.Crystals ? TwinSystemsCrystals.Value : TwinSystemsCif.Value;

    public static TwinningParameters GenerateTwinParameters(
        double epsilon,
        IReadOnlyList<IReadOnlyList<double>> orientationSample,
        string strainKey,
        Action<string>? logInfo = null,
        bool canonicalNormalSign = false,
        SymmetryOrder symmetryOrder = SymmetryOrder.Cif,
        int variantRank = 0)
    {
        logInfo?.Invoke("Computing twinning parameters from crystallography model");

        var orientationMatrices = orientationSample
            .Select(eu => CrystalOrientation.Eu2Mat(eu[0], eu[1], eu[2]))
            .ToList();

        var twinSystem114 = CatalogFor(symmetryOrder)["114"];
        double epsTw = twinSystem114.S[0];

        var eusList = orientationSample
            .Select(eu => (eu[0], eu[1], eu[2]))
            .ToList();

        var td = TwinningDataCalculator.Compute(
            orientationMatrices, eusList, [0, 0, 1], twinSystem114, "a", variantRank);

        td.EpsTw = epsTw;

        // twin_volfrac = epsilon / StrainLdirSymGl, clamped to [0, 1]
        for (int i = 0; i < td.StrainLdirSymGl.Count; i++)
        {
            double frac = td.StrainLdirSymGl[i] == 0
                ? 0.0
                : Math.Clamp(epsilon / td.StrainLdirSymGl[i], 0.0, 1.0);
            td.TwinVolFrac.Add(frac);
        }

        return BuildTwinningParameters(td, strainKey, canonicalNormalSign) with
        {
            LamellaEigenstrains = orientationMatrices.Select((g, i) =>
            {
                var e = g.Transpose() * td.StrainSymGL[i] * g;
                return (IReadOnlyList<double>)[e[0, 0], e[1, 1], e[2, 2], e[1, 2], e[2, 0], e[0, 1]];
            }).ToList(),
            Variants = td.Twsimax.ToList(),
        };
    }

    // K1 and −K1 describe the same twinning plane; which one a variant carries depends on
    // the order of the symmetry operations that generated it. Canonical form: the first
    // non-zero component is positive.
    internal static double[] CanonicalSign(double[] normal)
    {
        foreach (double component in normal)
        {
            if (component > 0) return normal;
            if (component < 0) return normal.Select(c => -c).ToArray();
        }
        return normal;
    }

    private static IReadOnlyDictionary<string, TwinSystem> ComputeTwinSystems(SymmetryOrder order)
    {
        var L_A  = LatticeVectors.AsMatrix(ParentParams);
        var Lr_A = LatticeVectors.ReciprocalMatrix(L_A);
        var L_M  = LatticeVectors.AsMatrix(ProductParams);
        var Lr_M = LatticeVectors.ReciprocalMatrix(L_M);

        var (Cd, CiD, _, CiP) = LatticeCorrespondence.B19pB2LatticeCorrespondence();
        var (_, Uv, _, _, T_AM) = DefGradient.Compute(Cd, L_A, L_M);

        return NiTiTwinningCalculator.Compute(
            Uv, L_A, Lr_A, L_M, Lr_M, CiD, CiP, T_AM,
            // Reciprocal operations equal the direct ones for both lattices (see NiTiSymmetry).
            NiTiSymmetry.B2(order), NiTiSymmetry.B2(order),
            NiTiSymmetry.B19p(order), NiTiSymmetry.B19p(order));
    }

    private static TwinningParameters BuildTwinningParameters(
        TwinningData td, string strainKey, bool canonicalNormalSign)
    {
        var strainMatrices = SelectStrainMatrices(td, strainKey);

        var lamellaOrientations = td.Neweus
            .Select(eu => (IReadOnlyList<double>)new[] { eu.phi1, eu.phi, eu.phi2 })
            .ToList();

        var normals = td.N_css
            .Select(n => new[] { n[0], n[1], n[2] })
            .Select(n => (IReadOnlyList<double>)(canonicalNormalSign ? CanonicalSign(n) : n))
            .ToList();

        var propensities = td.SF.ToList();
        var volumeFractions = td.TwinVolFrac.ToList();

        var strains = strainMatrices
            .Select(m => (IReadOnlyDictionary<string, double>)new Dictionary<string, double>
            {
                ["xx"] = m[0, 0], ["yy"] = m[1, 1], ["zz"] = m[2, 2],
                ["xy"] = m[0, 1], ["yz"] = m[1, 2], ["zx"] = m[2, 0],
            })
            .ToList();

        return new TwinningParameters(
            LamellaOrientations: lamellaOrientations,
            VolumeFractions: volumeFractions,
            Normals: normals,
            Propensities: propensities,
            Strains: strains);
    }

    // Selects the correct per-grain strain matrix from the twinning data.
    // strain_key selects which computed strain field to use.
    private static List<Matrix<double>> SelectStrainMatrices(
        TwinningData td, string strainKey)
    {
        return strainKey switch
        {
            "StrainNonSym"     => td.StrainNonSym,
            "DefGrad"          => td.DefGrad,
            "StrainSymEng"     => td.StrainSymEng,
            "StrainSymGL"      => td.StrainSymGL,
            "DefGradTwin"      => td.DefGradTwin,
            "StrainSymEngTwin" => td.StrainSymEngTwin,
            "StrainSymGLTwin"  => td.StrainSymGLTwin,
            _ => throw new ArgumentException($"Unknown strain key: {strainKey}", nameof(strainKey)),
        };
    }
}
