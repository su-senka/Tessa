using System.Globalization;
using Tessa.Analysis;
using Tessa.RegressionTests.Support;

namespace Tessa.RegressionTests;

// The regression port of uni/article/linreg.R, checked against R itself:
// Fixtures/stats/r_reference.txt holds R 4's summary(lm(...)) and anova(...) results
// (17 significant digits) for the models of linreg.R on a synthetic dataset.
public class LinearModelTests
{
    private sealed record RModel(string Formula, List<(string Name, double[] Values)> Coefficients,
        double[] Stats, int ResidualDf, (string Reduced, int Df, double[] Values)? Anova);

    private static readonly DataTable Data = DataTable.LoadCsv(RepoPaths.Fixture("stats", "synthetic.csv"));

    private static List<RModel> ReadReference()
    {
        var models = new List<RModel>();
        foreach (var line in File.ReadLines(RepoPaths.Fixture("stats", "r_reference.txt")))
        {
            var parts = line.Split(' ');
            switch (parts[0])
            {
                case "model":
                    models.Add(new RModel(string.Join(' ', parts[2..]), [], [], 0, null));
                    break;
                case "coef":
                    // name (may contain spaces) followed by four numbers
                    models[^1].Coefficients.Add((string.Join(' ', parts[1..^4]), parts[^4..].Select(Parse).ToArray()));
                    break;
                case "stats":
                    models[^1] = models[^1] with
                    {
                        Stats = [Parse(parts[1]), .. parts[3..].Select(Parse)],
                        ResidualDf = int.Parse(parts[2], CultureInfo.InvariantCulture),
                    };
                    break;
                case "anova":
                    var bar = Array.IndexOf(parts, "|");
                    models[^1] = models[^1] with
                    {
                        Anova = (string.Join(' ', parts[1..bar]), int.Parse(parts[bar + 1], CultureInfo.InvariantCulture),
                            parts[(bar + 2)..].Select(Parse).ToArray()),
                    };
                    break;
            }
        }
        return models;
    }

    public static TheoryData<int> ModelIndices() => new() { 0, 1, 2, 3 };

    [Theory]
    [MemberData(nameof(ModelIndices))]
    public void FitMatchesR(int index)
    {
        var r = ReadReference()[index];
        var model = LinearModel.Fit(r.Formula, Data);

        Assert.Equal(r.Coefficients.Select(c => Squeeze(c.Name)), model.Coefficients.Select(c => Squeeze(c.Name)));
        for (int i = 0; i < r.Coefficients.Count; i++)
        {
            var (name, v) = r.Coefficients[i];
            var c = model.Coefficients[i];
            AssertClose(v[0], c.Estimate, $"{name} estimate");
            AssertClose(v[1], c.StdError, $"{name} std error");
            AssertClose(v[2], c.TValue, $"{name} t");
            AssertClose(v[3], c.PValue, $"{name} p");
        }

        Assert.Equal(r.ResidualDf, model.ResidualDf);
        AssertClose(r.Stats[0], model.ResidualStdError, "sigma");
        AssertClose(r.Stats[1], model.RSquared, "R²");
        AssertClose(r.Stats[2], model.AdjustedRSquared, "adjusted R²");
        AssertClose(r.Stats[3], model.FStatistic, "F");
        AssertClose(r.Stats[4], model.FPValue, "F p-value");

        if (r.Anova is { } anova)
        {
            var comparison = LinearModel.Compare(LinearModel.Fit(anova.Reduced, Data), model);
            Assert.Equal(anova.Df, comparison.Df);
            AssertClose(anova.Values[0], comparison.SumOfSquares, "anova sum of squares");
            AssertClose(anova.Values[1], comparison.F, "anova F");
            AssertClose(anova.Values[2], comparison.PValue, "anova p");
        }
    }

    [Fact]
    public void PredictionsReproduceFittedValues()
    {
        var model = LinearModel.Fit("TSED ~ 0 + epsilon:model + I(epsilon^2):model", Data);
        var predicted = model.Predict(Data);
        for (int i = 0; i < predicted.Length; i++)
            Assert.Equal(model.Fitted[i], predicted[i], 9);
    }

    // Predicting for one group must use the fitted coding of the categorical variable.
    [Fact]
    public void PredictionsForASingleGroupUseTheFittedLevels()
    {
        var model = LinearModel.Fit("TSED ~ 0 + epsilon:model + I(epsilon^2):model + I(epsilon^3)", Data);
        var rs = Enumerable.Range(0, Data.RowCount).Where(i => Data.Categorical("model")[i] == "RS").ToArray();
        var newData = new DataTable(new Dictionary<string, string[]>
        {
            ["epsilon"] = rs.Select(i => Data.Numeric("epsilon")[i].ToString("R", CultureInfo.InvariantCulture)).ToArray(),
            ["model"] = rs.Select(_ => "RS").ToArray(),
        });
        var predicted = model.Predict(newData);
        for (int k = 0; k < rs.Length; k++)
            Assert.Equal(model.Fitted[rs[k]], predicted[k], 9);
    }

    [Fact]
    public void UnsupportedFormulasAreRejected()
    {
        Assert.Throws<FormatException>(() => LinearModel.Fit("TSED ~ epsilon*model", Data));
        Assert.Throws<KeyNotFoundException>(() => LinearModel.Fit("TSED ~ strain", Data));
    }

    private static double Parse(string s) => double.Parse(s, CultureInfo.InvariantCulture);

    private static string Squeeze(string s) => s.Replace(" ", "", StringComparison.Ordinal);

    private static void AssertClose(double expected, double actual, string what) =>
        Assert.True(Math.Abs(expected - actual) <= 1e-10 * Math.Max(Math.Abs(expected), 1e-300),
            $"{what}: R {expected:R}, Tessa {actual:R}");
}
