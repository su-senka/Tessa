using System.Text.Json.Nodes;
using Tessa.Design.Localization;

namespace Tessa.Desktop.Services;

// What History shows for a run, read from its run.json (or results.json for older runs).
public sealed record RunSummary(
    string Name,
    string WorkspaceDir,
    string ResultsPath,
    DateTimeOffset Created,
    int? Cells,
    int? Lamellae,
    double? MacroscopicStrain,
    bool? IsReferenceModel,
    double? Kappa = null,
    double? DurationSeconds = null,
    string? SolverStatus = null)
{
    public string CreatedText => Created.ToLocalTime().ToString(L.T("d MMM yyyy, HH:mm"), System.Globalization.CultureInfo.InvariantCulture);

    public string Subtitle
    {
        get
        {
            var parts = new List<string> { CreatedText };
            if (MacroscopicStrain is { } eps) parts.Add(string.Create(System.Globalization.CultureInfo.InvariantCulture, $"ε = {eps:0.###}"));
            if (Lamellae is { } n) parts.Add(L.P(n, "{0} lamella|{0} lamellae"));
            return string.Join(" · ", parts);
        }
    }
}

// Finds run workspaces (<dir>/artifacts/results.json) under the result folders.
public static class RunLibrary
{
    private const int MaxDepth = 4;

    public static List<RunSummary> Discover(IEnumerable<string> folders)
    {
        var found = new Dictionary<string, RunSummary>(StringComparer.Ordinal);
        foreach (var folder in folders.Where(Directory.Exists))
            Scan(folder, 0, found);
        return found.Values.OrderByDescending(r => r.Created).ToList();
    }

    private static void Scan(string dir, int depth, Dictionary<string, RunSummary> found)
    {
        var results = Path.Combine(dir, "artifacts", "results.json");
        if (File.Exists(results))
        {
            if (TryRead(dir, results) is { } run) found[run.WorkspaceDir] = run;
            return;
        }
        if (depth >= MaxDepth) return;
        try
        {
            foreach (var sub in Directory.EnumerateDirectories(dir))
            {
                var name = Path.GetFileName(sub);
                if (name.StartsWith('.') || name is "artifacts" or "logs" or "neper" or "data") continue;
                Scan(sub, depth + 1, found);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            // Skip unreadable folders.
        }
    }

    private static RunSummary? TryRead(string workspace, string resultsPath)
    {
        try
        {
            var manifestPath = Path.Combine(workspace, "run.json");
            if (!File.Exists(manifestPath))
            {
                return new RunSummary(Path.GetFileName(workspace), workspace, resultsPath,
                    File.GetLastWriteTimeUtc(resultsPath), null, null, null, null);
            }

            var m = JsonNode.Parse(File.ReadAllText(manifestPath))!;
            return new RunSummary(
                Name: m["run_id"]?.GetValue<string>() ?? Path.GetFileName(workspace),
                WorkspaceDir: workspace,
                ResultsPath: resultsPath,
                Created: DateTimeOffset.TryParse(m["started_utc"]?.GetValue<string>(), out var t) ? t : File.GetLastWriteTimeUtc(resultsPath),
                Cells: m["counts"]?["cells"]?.GetValue<int>(),
                Lamellae: m["counts"]?["lamellae"]?.GetValue<int>(),
                MacroscopicStrain: m["config"]?["macroscopic_strain"]?.GetValue<double>(),
                IsReferenceModel: m["model"]?["is_reference_model"]?.GetValue<bool>(),
                Kappa: m["config"]?["kappa"]?.GetValue<double>(),
                DurationSeconds: m["duration_seconds"]?.GetValue<double>(),
                SolverStatus: m["solver"]?["status"]?.GetValue<string>());
        }
        catch (Exception ex) when (ex is IOException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
