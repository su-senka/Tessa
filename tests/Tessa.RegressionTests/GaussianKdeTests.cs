using System.Globalization;
using Tessa.Analysis;
using Tessa.RegressionTests.Support;

namespace Tessa.RegressionTests;

// The KDE behind the lamella density plots (lam_kde.py → seaborn → scipy), checked
// against scipy.stats.gaussian_kde on the same points.
public class GaussianKdeTests
{
    [Fact]
    public void MatchesScipyGaussianKde()
    {
        var data = DataTable.LoadCsv(RepoPaths.Fixture("stats", "kde_points.csv"));
        var kde = new GaussianKde2D(data.Numeric("x"), data.Numeric("y"));

        var lines = File.ReadAllLines(RepoPaths.Fixture("stats", "kde_scipy.txt")).Skip(1)
            .Select(l => l.Split(' ').Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray())
            .ToList();

        AssertClose(lines[0][0], kde.BandwidthFactor);
        AssertClose(lines[0][1], kde.CovarianceXX);
        AssertClose(lines[0][2], kde.CovarianceXY);
        AssertClose(lines[0][3], kde.CovarianceYY);
        foreach (var p in lines.Skip(1))
            AssertClose(p[2], kde.Evaluate(p[0], p[1]));
    }

    private static void AssertClose(double expected, double actual) =>
        Assert.True(Math.Abs(expected - actual) <= 1e-12 * Math.Abs(expected), $"scipy {expected:R}, Tessa {actual:R}");
}
