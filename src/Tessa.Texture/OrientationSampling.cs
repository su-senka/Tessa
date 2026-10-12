using System.Globalization;
using Tessa.Infra;

namespace Tessa.Texture;

public sealed record SamplingRequest
{
    // Texture components; leave empty (or κ = 0) for a uniformly random sample.
    public IReadOnlyList<TextureComponent> Components { get; init; } = [];

    // Neighbour matrix M (n × n): n is the number of grains; used by the moving average.
    public required int[,] Neighbors { get; init; }

    public bool MovingAverage { get; init; }

    // Moving average of an existing orientation sample instead of a new one.
    public IReadOnlyList<double[]>? InputSample { get; init; }

    // The original osamp.py seeds NumPy with 42 when it is imported.
    public uint Seed { get; init; } = 42;
}

// Port of osamp.main(): one orientation per grain, either sampled preferentially or
// averaged over each grain's neighbours.
public static class OrientationSampling
{
    public static List<double[]> Run(SamplingRequest request)
    {
        int n = request.Neighbors.GetLength(0);
        var random = new NumpyRandom(request.Seed);

        if (!request.MovingAverage)
            return OrientationSampler.PreferentialSample(request.Components, n, random);

        var sample = request.InputSample is { } given
            ? given.ToList()
            : OrientationSampler.PreferentialSample(request.Components, n, random);
        return OrientationSampler.MovingAverage(sample, request.Neighbors);
    }

    // np.loadtxt(path, dtype=int): whitespace-separated integers, one matrix row per line.
    public static int[,] ReadNeighborMatrix(string path)
    {
        var rows = File.ReadLines(path)
            .Select(l => l.Trim())
            .Where(l => l.Length > 0 && !l.StartsWith('#'))
            .Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
                .Select(v => int.Parse(v, NumberStyles.Integer, CultureInfo.InvariantCulture))
                .ToArray())
            .ToList();

        int n = rows.Count;
        if (n == 0 || rows.Any(r => r.Length != n))
            throw new FormatException($"Neighbour matrix in {path} must be square (got {n} rows).");

        var m = new int[n, n];
        for (int i = 0; i < n; i++)
        for (int j = 0; j < n; j++)
            m[i, j] = rows[i][j];
        return m;
    }

    // Orientation file: "phi1 Phi phi2" per line, numbers as Python writes them.
    public static string Format(IEnumerable<double[]> sample) =>
        string.Concat(sample.Select(eu =>
            $"{PythonFloat.Repr(eu[0])} {PythonFloat.Repr(eu[1])} {PythonFloat.Repr(eu[2])}\n"));

    public static List<double[]> ReadSample(string path) =>
        File.ReadLines(path)
            .Select(l => l.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            .Where(p => p.Length >= 3)
            .Select(p => p.Take(3).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray())
            .ToList();
}
