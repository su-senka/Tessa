using System.Collections.Concurrent;
using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Crystallography;

// Entry point — mirrors parameters.generate_twin_parameters().
// Thread-safe via ConcurrentDictionary cache.
public static class TwinningService
{
    private static readonly ConcurrentDictionary<CacheKey, TwinningParameters> Cache = new();

    // NiTi lattice parameters — hardcoded (no config override exists).
    private static readonly LatticeParameters ParentParams  =
        new("cubic", A: 3.015);
    private static readonly LatticeParameters ProductParams =
        new("monoclinic", A: 2.889, B: 4.12, C: 4.622, Beta: 3.015 * Math.PI / 180.0 * (96.8 / 3.015));

    // Corrected: deg2rad(96.8)
    private static readonly double Beta96_8 = 96.8 * Math.PI / 180.0;

    public static TwinningParameters GenerateTwinParameters(
        double epsilon,
        IReadOnlyList<IReadOnlyList<double>> orientationSample,
        string strainKey,
        Action<string>? logInfo = null)
    {
        var key = new CacheKey(epsilon, strainKey, HashOrientations(orientationSample));
        if (Cache.TryGetValue(key, out var cached))
            return cached;

        logInfo?.Invoke("Computing twinning parameters from crystallography model");

        var orientationMatrices = orientationSample
            .Select(eu => CrystalOrientation.Eu2Mat(eu[0], eu[1], eu[2]))
            .ToList();

        var L_A  = LatticeVectors.AsMatrix(ParentParams);
        var Lr_A = LatticeVectors.ReciprocalMatrix(L_A);

        var productParamsCorrected = new LatticeParameters(
            "monoclinic", A: 2.889, B: 4.12, C: 4.622, Beta: Beta96_8);
        var L_M  = LatticeVectors.AsMatrix(productParamsCorrected);
        var Lr_M = LatticeVectors.ReciprocalMatrix(L_M);

        var (Cd, CiD, Cp, CiP) = LatticeCorrespondence.B19pB2LatticeCorrespondence();
        var (_, Uv, _, T_MA, T_AM) = DefGradient.Compute(Cd, L_A, L_M);

        var twinSystems = NiTiTwinningCalculator.Compute(
            Uv, L_A, Lr_A, L_M, Lr_M, CiD, CiP, T_AM,
            NiTiSymmetry.B2SymOps, NiTiSymmetry.B2RecSymOps,
            NiTiSymmetry.B19pSymOps, NiTiSymmetry.B19pRecSymOps);

        var twinSystem114 = twinSystems["114"];
        double epsTw = twinSystem114.S[0];

        var eusList = orientationSample
            .Select(eu => (eu[0], eu[1], eu[2]))
            .ToList();

        var td = TwinningDataCalculator.Compute(
            orientationMatrices, eusList, [0, 0, 1], twinSystem114, "a");

        td.EpsTw = epsTw;

        // twin_volfrac = epsilon / StrainLdirSymGl, clamped to [0, 1]
        for (int i = 0; i < td.StrainLdirSymGl.Count; i++)
        {
            double frac = td.StrainLdirSymGl[i] == 0
                ? 0.0
                : Math.Clamp(epsilon / td.StrainLdirSymGl[i], 0.0, 1.0);
            td.TwinVolFrac.Add(frac);
        }

        var result = BuildTwinningParameters(td, orientationSample, strainKey, twinSystems);
        Cache[key] = result;
        return result;
    }

    private static TwinningParameters BuildTwinningParameters(
        TwinningData td,
        IReadOnlyList<IReadOnlyList<double>> orientationSample,
        string strainKey,
        Dictionary<string, TwinSystem> twinSystems)
    {
        var strainMatrices = SelectStrainMatrices(td, strainKey);

        var lamellaOrientations = td.Neweus
            .Select(eu => (IReadOnlyList<double>)new[] { eu.phi1, eu.phi, eu.phi2 })
            .ToList();

        var normals = td.N_css
            .Select(n => (IReadOnlyList<double>)new[] { n[0], n[1], n[2] })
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
    private static IReadOnlyList<Matrix<double>> SelectStrainMatrices(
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

    private static int HashOrientations(IReadOnlyList<IReadOnlyList<double>> sample)
    {
        var h = new HashCode();
        foreach (var row in sample)
            foreach (var v in row)
                h.Add(v);
        return h.ToHashCode();
    }

    private sealed record CacheKey(double Epsilon, string StrainKey, int OrientationHash);
}
