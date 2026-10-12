using Tessa.Voronoi;

namespace Tessa.Microstructure;

// The Jacobian of the cell volumes with respect to the weights: a symmetric weighted graph
// Laplacian in compressed rows. Each shared face contributes area / (2 |pᵢ − pⱼ|); the two
// cells compute the face separately, so the two values are averaged.
internal sealed class Laplacian
{
    private readonly double[] _diagonal;
    private readonly int[] _rowStart;
    private readonly int[] _columns;
    private readonly double[] _values; // off-diagonal entries, stored as positive couplings

    private Laplacian(double[] diagonal, int[] rowStart, int[] columns, double[] values)
    {
        _diagonal = diagonal;
        _rowStart = rowStart;
        _columns = columns;
        _values = values;
    }

    public static Laplacian Build(IReadOnlyList<double[]> generators, LaguerreCells cells)
    {
        int n = cells.Count;
        var rows = new Dictionary<int, double>[n];
        for (int i = 0; i < n; i++) rows[i] = [];

        for (int i = 0; i < n; i++)
        {
            var neighbors = cells.NeighborsOf(i);
            var areas = cells.FaceAreasOf(i);
            for (int k = 0; k < neighbors.Length; k++)
            {
                int j = neighbors[k];
                if (j < 0 || j == i) continue;
                double distance = Distance(generators[i], generators[j]);
                if (distance == 0)
                    throw new MicrostructureException($"Generators {i + 1} and {j + 1} coincide.");
                double coupling = areas[k] / (2 * distance) / 2;
                rows[i][j] = rows[i].GetValueOrDefault(j) + coupling;
                rows[j][i] = rows[j].GetValueOrDefault(i) + coupling;
            }
        }

        var diagonal = new double[n];
        var rowStart = new int[n + 1];
        var columns = new List<int>();
        var values = new List<double>();
        for (int i = 0; i < n; i++)
        {
            rowStart[i] = columns.Count;
            foreach (var (j, c) in rows[i])
            {
                columns.Add(j);
                values.Add(c);
                diagonal[i] += c;
            }
        }
        rowStart[n] = columns.Count;
        return new Laplacian(diagonal, rowStart, [.. columns], [.. values]);
    }

    // Solves L x = b for x with x[pinned] = 0 (the row and column of `pinned` removed),
    // which is symmetric positive definite for a connected tessellation.
    public double[] SolvePinned(double[] b, int pinned, double relativeTolerance = 1e-12)
    {
        int n = b.Length;
        var x = new double[n];
        var r = (double[])b.Clone();
        r[pinned] = 0;
        var z = Precondition(r, pinned);
        var p = (double[])z.Clone();
        var ap = new double[n];
        double rz = Dot(r, z);
        double stop = relativeTolerance * Math.Sqrt(Dot(r, r));

        for (int iteration = 0; iteration < 10 * n && Math.Sqrt(Dot(r, r)) > stop; iteration++)
        {
            Multiply(p, ap, pinned);
            double alpha = rz / Dot(p, ap);
            for (int i = 0; i < n; i++)
            {
                x[i] += alpha * p[i];
                r[i] -= alpha * ap[i];
            }
            z = Precondition(r, pinned);
            double rzNext = Dot(r, z);
            double beta = rzNext / rz;
            rz = rzNext;
            for (int i = 0; i < n; i++)
                p[i] = z[i] + beta * p[i];
        }
        return x;
    }

    private void Multiply(double[] x, double[] y, int pinned)
    {
        for (int i = 0; i < x.Length; i++)
        {
            if (i == pinned) { y[i] = 0; continue; }
            double sum = _diagonal[i] * x[i];
            for (int k = _rowStart[i]; k < _rowStart[i + 1]; k++)
            {
                int j = _columns[k];
                if (j != pinned) sum -= _values[k] * x[j];
            }
            y[i] = sum;
        }
    }

    private double[] Precondition(double[] r, int pinned)
    {
        var z = new double[r.Length];
        for (int i = 0; i < r.Length; i++)
            z[i] = i == pinned || _diagonal[i] == 0 ? 0 : r[i] / _diagonal[i];
        return z;
    }

    private static double Dot(double[] a, double[] b)
    {
        double sum = 0;
        for (int i = 0; i < a.Length; i++) sum += a[i] * b[i];
        return sum;
    }

    private static double Distance(double[] a, double[] b)
    {
        double dx = a[0] - b[0], dy = a[1] - b[1], dz = a[2] - b[2];
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }
}
