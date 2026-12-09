using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Crystallography;

// Return type of GetTwinningData — replaces the Python dict with typed lists.
// Key names mirror TwinnigData (typo intentional in Python; fixed here).
internal sealed class TwinningData
{
    public List<Vector<double>> N_csl    { get; } = [];
    public List<Vector<double>> N_css    { get; } = [];
    public List<double> Angle_n_css      { get; } = [];
    public List<double> SF               { get; } = [];
    public List<Matrix<double>> Neworim  { get; } = [];
    public List<(double phi1, double phi, double phi2)> Neweus { get; } = [];
    public List<(double phi1, double phi, double phi2)> Eus    { get; } = [];
    public List<int> Twsimax             { get; } = [];
    public List<Vector<double>> N1       { get; } = [];
    public List<Vector<double>> A1       { get; } = [];

    // Strain outputs (mirror Python's exec-dispatched appends)
    public List<Matrix<double>> StrainNonSym     { get; } = [];
    public List<Matrix<double>> DefGrad           { get; } = [];
    public List<Matrix<double>> StrainSymEng      { get; } = [];
    public List<Matrix<double>> StrainSymGL       { get; } = [];
    public List<Matrix<double>> DefGradTwin       { get; } = [];
    public List<Matrix<double>> StrainSymEngTwin  { get; } = [];
    public List<Matrix<double>> StrainSymGLTwin   { get; } = [];
    public List<double> StrainLdirSymGl           { get; } = [];
    public List<double> StrainLdirSymEng          { get; } = [];

    // Shear parameter used by the pipeline
    public double EpsTw { get; set; }
    public List<double> TwinVolFrac { get; } = [];
}

// Mirrors crystal_native.get_twinningdata().
internal static class TwinningDataCalculator
{
    // phase: "a" for austenite, "m" for martensite.
    internal static TwinningData Compute(
        IReadOnlyList<Matrix<double>> orim,     // orientation matrices
        IReadOnlyList<(double phi1, double phi, double phi2)> eus,
        double[] ldirCss,                        // loading direction in sample frame
        TwinSystem twinSystem,                   // the chosen twin system (e.g. "114")
        string phase,
        int variantRank = 0)                     // 0: the variant with the largest Schmid factor (reference), 1: the second, …
    {
        var I = Matrix<double>.Build.DenseIdentity(3);
        var V = Vector<double>.Build;
        var ldir = V.Dense(ldirCss);

        var (n1Phase, a1Phase, c_Phase, sPhase) = GetPhaseLists(twinSystem, phase);

        var td = new TwinningData();

        for (int gi = 0; gi < orim.Count; gi++)
        {
            var ldirCsl = orim[gi] * ldir;

            // Schmid factors for each twin system in this family
            int nSystems = n1Phase.Count;
            var sfGi = new double[nSystems];
            for (int twsi = 0; twsi < nSystems; twsi++)
                sfGi[twsi] = n1Phase[twsi].DotProduct(ldirCsl) *
                              a1Phase[twsi].DotProduct(ldirCsl);

            int twsimax = variantRank == 0 ? ArgMax(sfGi) : Ranked(sfGi, variantRank);

            var n1 = n1Phase[twsimax];
            var a1 = a1Phase[twsimax];
            double s  = sPhase[twsimax];

            td.N_csl.Add(n1);
            td.N_css.Add(orim[gi].Transpose() * n1);
            td.Angle_n_css.Add(Math.Acos(
                Math.Max(-1.0, Math.Min(1.0, n1.DotProduct(ldirCsl)))) * 180.0 / Math.PI);
            td.SF.Add(sfGi[twsimax]);
            td.Neworim.Add(c_Phase[twsimax] * orim[gi]);
            td.Neweus.Add(CrystalOrientation.EulerAnglesFromMatrix(td.Neworim[^1]));
            td.Eus.Add(eus[gi]);
            td.Twsimax.Add(twsimax);
            td.N1.Add(n1);
            td.A1.Add(a1);

            // Strain computations (mirrors the exec-dispatched block)
            var Tij = 2 * MatrixHelper.Outer(a1, a1) - I;
            var strainNonSym = s * MatrixHelper.Outer(a1, n1);
            var defGrad = I + strainNonSym;
            var strainSymEng = 0.5 * (strainNonSym + strainNonSym.Transpose());
            var strainSymGl  = 0.5 * (defGrad.Transpose() * defGrad - I);
            double strainLdirSymGl  = ldirCsl.DotProduct(strainSymGl  * ldirCsl);
            double strainLdirSymEng = ldirCsl.DotProduct(strainSymEng * ldirCsl);
            var defGradTwin      = Tij * defGrad * Tij.Transpose();
            var strainSymEngTwin = 0.5 * (defGradTwin + defGradTwin.Transpose()) - I;
            var strainSymGlTwin  = 0.5 * (defGradTwin.Transpose() * defGradTwin - I);

            td.StrainNonSym.Add(strainNonSym);
            td.DefGrad.Add(defGrad);
            td.StrainSymEng.Add(strainSymEng);
            td.StrainSymGL.Add(strainSymGl);
            td.DefGradTwin.Add(defGradTwin);
            td.StrainSymEngTwin.Add(strainSymEngTwin);
            td.StrainSymGLTwin.Add(strainSymGlTwin);
            td.StrainLdirSymGl.Add(strainLdirSymGl);
            td.StrainLdirSymEng.Add(strainLdirSymEng);
        }

        return td;
    }

    // Retrieve the n1, a1, C, s lists for the chosen phase ('a' or 'm').
    private static (IReadOnlyList<Vector<double>> n1, IReadOnlyList<Vector<double>> a1,
                    IReadOnlyList<Matrix<double>> c, IReadOnlyList<double> s)
        GetPhaseLists(TwinSystem ts, string phase)
    {
        return phase == "a"
            ? (ts.N1_a, ts.A1_a, ts.C_a, ts.S)
            : (ts.N1_m, ts.A1_m, ts.C_m, ts.S);
    }

    // Index of the variant with the (rank + 1)-th largest value (ties in index order).
    private static int Ranked(double[] arr, int rank) =>
        Enumerable.Range(0, arr.Length).OrderByDescending(i => arr[i]).ThenBy(i => i).ElementAt(Math.Min(rank, arr.Length - 1));

    private static int ArgMax(double[] arr)
    {
        int idx = 0;
        for (int i = 1; i < arr.Length; i++)
            if (arr[i] > arr[idx]) idx = i;
        return idx;
    }
}
