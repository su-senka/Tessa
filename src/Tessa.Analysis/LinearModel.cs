using System.Globalization;
using System.Text;
using MathNet.Numerics.Distributions;
using MathNet.Numerics.LinearAlgebra;

namespace Tessa.Analysis;

public sealed record Coefficient(string Name, double Estimate, double StdError, double TValue, double PValue);

// Ordinary least squares fit of a Formula, with the statistics of R's summary(lm(...)).
public sealed class LinearModel
{
    public Formula Formula { get; }
    public IReadOnlyList<Coefficient> Coefficients { get; }

    // Levels of the categorical variables in the fitted data (used for predictions).
    public IReadOnlyDictionary<string, string[]> FactorLevels { get; }
    public double[] Fitted { get; }
    public double[] Residuals { get; }
    public int Observations { get; }
    public int ResidualDf { get; }
    public double Rss { get; }
    public double ResidualStdError => Math.Sqrt(Rss / ResidualDf);

    // R's definitions: centred when the model has an intercept, uncentred otherwise.
    public double RSquared { get; }
    public double AdjustedRSquared { get; }
    public double FStatistic { get; }
    public int FNumeratorDf { get; }
    public double FPValue { get; }

    private LinearModel(Formula formula, DataTable data)
    {
        Formula = formula;
        FactorLevels = formula.FactorLevels(data);
        var columns = formula.DesignColumns(data, FactorLevels);
        var y = Vector<double>.Build.DenseOfArray(Formula.Evaluate(formula.Response, data));
        int n = data.RowCount, p = columns.Count;
        if (p == 0) throw new ArgumentException("The model has no terms.");
        if (n <= p) throw new ArgumentException($"{n} observations are not enough for {p} coefficients.");

        var X = Matrix<double>.Build.Dense(n, p, (i, j) => columns[j].Values[i]);
        var qr = X.QR(MathNet.Numerics.LinearAlgebra.Factorization.QRMethod.Thin);
        if (!qr.IsFullRank)
            throw new ArgumentException("The design matrix is rank deficient (collinear terms).");

        var beta = qr.Solve(y);
        var fitted = X * beta;
        var residuals = y - fitted;

        Observations = n;
        ResidualDf = n - p;
        Rss = residuals.DotProduct(residuals);
        Fitted = fitted.ToArray();
        Residuals = residuals.ToArray();

        // Var(β) = σ² (XᵀX)⁻¹ = σ² R⁻¹ R⁻ᵀ.
        double sigma2 = Rss / ResidualDf;
        var rInverse = qr.R.Inverse();
        var covariance = rInverse * rInverse.Transpose() * sigma2;
        var t = new StudentT(0, 1, ResidualDf);
        Coefficients = columns.Select((c, j) =>
        {
            double se = Math.Sqrt(covariance[j, j]);
            double tValue = beta[j] / se;
            // Upper tail computed directly (no 1 − CDF cancellation for tiny p-values).
            return new Coefficient(c.Name, beta[j], se, tValue, 2 * t.CumulativeDistribution(-Math.Abs(tValue)));
        }).ToList();

        int dfInt = formula.HasIntercept ? 1 : 0;
        double meanFitted = fitted.Average();
        double mss = formula.HasIntercept
            ? fitted.Sum(f => (f - meanFitted) * (f - meanFitted))
            : fitted.Sum(f => f * f);
        RSquared = mss / (mss + Rss);
        AdjustedRSquared = 1 - (1 - RSquared) * ((n - dfInt) / (double)ResidualDf);
        FNumeratorDf = p - dfInt;
        FStatistic = FNumeratorDf > 0 ? mss / FNumeratorDf / sigma2 : double.NaN;
        FPValue = FNumeratorDf > 0 ? FUpperTail(FStatistic, FNumeratorDf, ResidualDf) : double.NaN;
    }

    public static LinearModel Fit(string formula, DataTable data) => new(Formula.Parse(formula), data);

    // Predictions for new data (all variables used by the formula must be present).
    public double[] Predict(DataTable newData)
    {
        var columns = Formula.DesignColumns(newData, FactorLevels);
        if (columns.Count != Coefficients.Count)
            throw new ArgumentException("New data do not produce the fitted model's columns.");
        return Enumerable.Range(0, newData.RowCount)
            .Select(i => columns.Select((c, j) => c.Values[i] * Coefficients[j].Estimate).Sum())
            .ToArray();
    }

    // Layout of R's print(summary(model)).
    public string Summary()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Call:").AppendLine(CultureInfo.InvariantCulture, $"lm(formula = {Formula.Text})").AppendLine();
        sb.AppendLine("Coefficients:");
        int width = Math.Max(12, Coefficients.Max(c => c.Name.Length) + 1);
        sb.Append("".PadRight(width)).AppendLine(CultureInfo.InvariantCulture, $"{"Estimate",14}{"Std. Error",14}{"t value",10}{"Pr(>|t|)",12}");
        foreach (var c in Coefficients)
            sb.Append(c.Name.PadRight(width))
              .AppendLine(CultureInfo.InvariantCulture, $"{G(c.Estimate),14}{G(c.StdError),14}{c.TValue.ToString("F3", CultureInfo.InvariantCulture),10}{P(c.PValue),12} {Stars(c.PValue)}");
        sb.AppendLine("---").AppendLine("Signif. codes:  0 '***' 0.001 '**' 0.01 '*' 0.05 '.' 0.1 ' ' 1").AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Residual standard error: {G(ResidualStdError)} on {ResidualDf} degrees of freedom");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Multiple R-squared:  {G(RSquared)},\tAdjusted R-squared:  {G(AdjustedRSquared)} ");
        sb.AppendLine(CultureInfo.InvariantCulture, $"F-statistic: {G(FStatistic)} on {FNumeratorDf} and {ResidualDf} DF,  p-value: {P(FPValue)}");
        return sb.ToString();
    }

    // R's anova(reduced, full): F-test of the extra terms of the larger model.
    public static AnovaComparison Compare(LinearModel reduced, LinearModel full)
    {
        if (full.ResidualDf >= reduced.ResidualDf)
            (reduced, full) = (full, reduced);
        int df = reduced.ResidualDf - full.ResidualDf;
        double sumOfSquares = reduced.Rss - full.Rss;
        double f = sumOfSquares / df / (full.Rss / full.ResidualDf);
        double p = FUpperTail(f, df, full.ResidualDf);
        return new AnovaComparison(reduced, full, df, sumOfSquares, f, p);
    }

    // P(F > f) for F(d1, d2) = I_{d2/(d2 + d1 f)}(d2/2, d1/2), as R's pf(lower.tail = FALSE).
    internal static double FUpperTail(double f, int d1, int d2) =>
        MathNet.Numerics.SpecialFunctions.BetaRegularized(d2 / 2.0, d1 / 2.0, d2 / (d2 + d1 * f));

    internal static string G(double v) => v.ToString("G6", CultureInfo.InvariantCulture).Replace('E', 'e');
    internal static string P(double p) => p < 2.2e-16 ? "< 2.2e-16" : p.ToString("G3", CultureInfo.InvariantCulture).Replace('E', 'e');

    private static string Stars(double p) => p < 0.001 ? "***" : p < 0.01 ? "**" : p < 0.05 ? "*" : p < 0.1 ? "." : "";
}

public sealed record AnovaComparison(
    LinearModel Reduced, LinearModel Full, int Df, double SumOfSquares, double F, double PValue)
{
    // Layout of R's print(anova(reduced, full)).
    public override string ToString()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Analysis of Variance Table").AppendLine();
        sb.AppendLine(CultureInfo.InvariantCulture, $"Model 1: {Reduced.Formula.Text}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"Model 2: {Full.Formula.Text}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"  {"Res.Df",7}{"RSS",14}{"Df",4}{"Sum of Sq",14}{"F",10}{"Pr(>F)",12}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"1 {Reduced.ResidualDf,7}{LinearModel.G(Reduced.Rss),14}");
        sb.AppendLine(CultureInfo.InvariantCulture, $"2 {Full.ResidualDf,7}{LinearModel.G(Full.Rss),14}{Df,4}{LinearModel.G(SumOfSquares),14}{F.ToString("F4", CultureInfo.InvariantCulture),10}{LinearModel.P(PValue),12}");
        return sb.ToString();
    }
}
