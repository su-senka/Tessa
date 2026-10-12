namespace Tessa.Analysis;

// Two-dimensional Gaussian kernel density estimate with the definitions of
// scipy.stats.gaussian_kde (which seaborn's kdeplot uses): kernel covariance = data
// covariance (unbiased) × Scott's factor², Scott's factor = n^(−1/6).
public sealed class GaussianKde2D
{
    private readonly double[] _x, _y;
    private readonly double _i11, _i12, _i22, _norm;

    public double BandwidthFactor { get; }
    public double CovarianceXX { get; }
    public double CovarianceXY { get; }
    public double CovarianceYY { get; }

    public GaussianKde2D(IReadOnlyList<double> x, IReadOnlyList<double> y)
    {
        if (x.Count != y.Count) throw new ArgumentException("x and y must have the same length.");
        if (x.Count < 3) throw new ArgumentException("A 2D KDE needs at least 3 points.");
        _x = [.. x];
        _y = [.. y];
        int n = _x.Length;

        double mx = _x.Average(), my = _y.Average();
        double sxx = 0, sxy = 0, syy = 0;
        for (int i = 0; i < n; i++)
        {
            double dx = _x[i] - mx, dy = _y[i] - my;
            sxx += dx * dx; sxy += dx * dy; syy += dy * dy;
        }
        BandwidthFactor = Math.Pow(n, -1.0 / 6.0);
        double f2 = BandwidthFactor * BandwidthFactor;
        CovarianceXX = sxx / (n - 1) * f2;
        CovarianceXY = sxy / (n - 1) * f2;
        CovarianceYY = syy / (n - 1) * f2;

        double det = CovarianceXX * CovarianceYY - CovarianceXY * CovarianceXY;
        if (!(det > 0)) throw new ArgumentException("The data are degenerate (singular covariance).");
        _i11 = CovarianceYY / det;
        _i12 = -CovarianceXY / det;
        _i22 = CovarianceXX / det;
        _norm = n * 2 * Math.PI * Math.Sqrt(det);
    }

    public double Evaluate(double x, double y)
    {
        double sum = 0;
        for (int i = 0; i < _x.Length; i++)
        {
            double dx = x - _x[i], dy = y - _y[i];
            sum += Math.Exp(-0.5 * (_i11 * dx * dx + 2 * _i12 * dx * dy + _i22 * dy * dy));
        }
        return sum / _norm;
    }

    // Density on a regular grid: result[row = y index, column = x index].
    public double[,] Grid(double xMin, double xMax, double yMin, double yMax, int size)
    {
        var grid = new double[size, size];
        for (int r = 0; r < size; r++)
        {
            double y = yMin + (yMax - yMin) * r / (size - 1);
            for (int c = 0; c < size; c++)
                grid[r, c] = Evaluate(xMin + (xMax - xMin) * c / (size - 1), y);
        }
        return grid;
    }
}
