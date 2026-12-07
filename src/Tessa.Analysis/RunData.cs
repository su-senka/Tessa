using System.Text.Json.Nodes;

namespace Tessa.Analysis;

public sealed record LamellaRecord(double Center, double Width, double Volume);

// The per-grain fields of results.json that the analyses use.
public sealed record CellRecord(
    int Cid,
    bool IsInner,
    double A,
    double B,
    double Volume,
    double VolumeFraction,
    double TwinningPropensity,
    double TwinningThreshold,
    IReadOnlyList<double> Orientation,
    IReadOnlyDictionary<string, double> TwinningStrain,
    IReadOnlyList<LamellaRecord> Lamellae)
{
    // Length of the Feret interval, |b − a|.
    public double Rho => Math.Abs(B - A);
}

// One simulation run: its results and (for runs made by Tessa ≥ 0.2) its manifest.
public sealed record RunData(string Name, string ResultsPath, IReadOnlyList<CellRecord> Cells, JsonNode? Manifest)
{
    public double? MacroscopicStrain => ConfigValue("macroscopic_strain");
    public double? Kappa => ConfigValue("kappa");
    public int? Seed => Manifest?["seed"]?.GetValue<int>();

    private double? ConfigValue(string key) => Manifest?["config"]?[key]?.GetValue<double>();

    // Several runs as one: their cells together (for histograms pooled over realizations).
    public static RunData Pool(string name, IEnumerable<RunData> runs) =>
        new(name, "", runs.SelectMany(r => r.Cells).ToList(), null);

    // The share of inner grains with exactly k = 1 … kMax lamellae (the paper's p̂_k).
    public double[] LamellaCountShares(int kMax)
    {
        var inner = Cells.Where(c => c.IsInner).ToList();
        return Enumerable.Range(1, kMax)
            .Select(k => inner.Count == 0 ? double.NaN : inner.Count(c => c.Lamellae.Count == k) / (double)inner.Count)
            .ToArray();
    }

    public static RunData Load(string resultsPath, string? name = null)
    {
        var cells = JsonNode.Parse(File.ReadAllText(resultsPath))!.AsArray()
            .Select(node => ParseCell(node!))
            .ToList();

        // Tessa run layout: <workspace>/artifacts/results.json with <workspace>/run.json.
        var dir = Path.GetDirectoryName(Path.GetFullPath(resultsPath))!;
        var workspace = Path.GetFileName(dir) == "artifacts" ? Path.GetDirectoryName(dir)! : dir;
        var manifestPath = Path.Combine(workspace, "run.json");
        var manifest = File.Exists(manifestPath) ? JsonNode.Parse(File.ReadAllText(manifestPath)) : null;

        return new RunData(name ?? Path.GetFileName(workspace), resultsPath, cells, manifest);
    }

    private static CellRecord ParseCell(JsonNode c) => new(
        Cid: c["cid"]!.GetValue<int>(),
        IsInner: c["is_inner"]!.GetValue<bool>(),
        A: c["a"]!.GetValue<double>(),
        B: c["b"]!.GetValue<double>(),
        Volume: c["volume"]!.GetValue<double>(),
        VolumeFraction: c["volume_fraction"]!.GetValue<double>(),
        TwinningPropensity: c["twinning_propensity"]!.GetValue<double>(),
        TwinningThreshold: c["twinning_threshold"]?.GetValue<double>() ?? double.NaN,
        Orientation: c["orientation"]?.AsArray().Select(v => v!.GetValue<double>()).ToArray() ?? [],
        TwinningStrain: c["twinning_strain"]?.AsObject().ToDictionary(kv => kv.Key, kv => kv.Value!.GetValue<double>())
                        ?? new Dictionary<string, double>(),
        Lamellae: c["lamellae"]!.AsArray()
            .Select(l => new LamellaRecord(l!["center"]!.GetValue<double>(), l["width"]!.GetValue<double>(), l["volume"]!.GetValue<double>()))
            .ToList());
}

public static class RunDiscovery
{
    // Every results.json under the given files or directories (recursively), in path order.
    public static List<RunData> Find(IEnumerable<string> paths)
    {
        var files = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var path in paths)
        {
            if (File.Exists(path))
                files.Add(Path.GetFullPath(path));
            else if (Directory.Exists(path))
                foreach (var f in Directory.EnumerateFiles(path, "results.json", SearchOption.AllDirectories))
                    files.Add(Path.GetFullPath(f));
            else
                throw new FileNotFoundException($"No such file or directory: {path}");
        }
        return files.Select(f => RunData.Load(f)).ToList();
    }
}
