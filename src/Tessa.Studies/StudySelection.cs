using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tessa.Studies;

// Finished runs of a study chosen by grid values and grouped for a figure:
//   --where macroscopic_strain=0.1   keep the runs with that value (repeatable)
//   --by kappa                       one group per value of that key, in the grid's order
// Keys can be given as in study.json or by their short name (eps, zeta1, zeta2, lmax).
public static class StudySelection
{
    public sealed record Group(string Label, IReadOnlyList<JsonNode> Values, IReadOnlyList<PlannedRun> Runs)
    {
        public IEnumerable<string> Directories(StudyDefinition d) => Runs.Select(r => StudyRunner.RunDirectory(d, r));
    }

    // Loads a study from study.json or its folder.
    public static StudyPlan LoadPlan(string path)
    {
        if (Directory.Exists(path)) path = Path.Combine(path, "study.json");
        return StudyRunner.Plan(StudyDefinition.Load(path));
    }

    public static int AxisIndex(StudyDefinition d, string key)
    {
        for (int i = 0; i < d.Grid.Count; i++)
            if (d.Grid[i].Key == key || d.Grid[i].Label == key) return i;
        throw new StudyException(
            $"'{key}' is not a grid key of the study ({string.Join(", ", d.Grid.Select(a => a.Key))}).");
    }

    // The grid value of axis that the text names: numerically equal, or the same text.
    public static int ValueIndex(GridAxis axis, string text)
    {
        for (int i = 0; i < axis.Values.Count; i++)
        {
            var v = axis.Values[i];
            if (StudyDefinition.Display(v) == text) return i;
            if (v.GetValueKind() == JsonValueKind.Number
                && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                && Math.Abs(v.GetValue<double>() - x) <= 1e-12 * Math.Max(1, Math.Abs(x)))
                return i;
        }
        throw new StudyException(
            $"{axis.Key} has no value {text} (values: {string.Join(", ", axis.Values.Select(StudyDefinition.Display))}).");
    }

    // where: (key, value) pairs; by: grid keys to group by (none: one group of everything
    // selected). Only finished runs are included; groups keep the grid's order.
    public static IReadOnlyList<Group> Select(StudyPlan plan, IEnumerable<(string Key, string Value)> where,
        IReadOnlyList<string> by)
    {
        var d = plan.Definition;
        var filters = where.Select(w =>
        {
            int a = AxisIndex(d, w.Key);
            return (Axis: a, Value: d.Grid[a].Values[ValueIndex(d.Grid[a], w.Value)]);
        }).ToList();
        var byAxes = by.Select(k => AxisIndex(d, k)).ToList();

        var runs = plan.Runs
            .Where(r => filters.All(f => JsonNode.DeepEquals(r.Values[f.Axis], f.Value)))
            .Where(r => StudyRunner.StateOf(d, r) == StudyRunState.Done)
            .ToList();
        return runs
            .GroupBy(r => string.Join("\u001f", byAxes.Select(a => r.Values[a].ToJsonString())))
            .Select(g =>
            {
                var first = g.First();
                var values = byAxes.Select(a => first.Values[a]).ToList();
                var label = byAxes.Count == 0
                    ? "all"
                    : string.Join(", ", byAxes.Select((a, i) => $"{d.Grid[a].Key} = {StudyDefinition.Display(values[i])}"));
                return new Group(label, values, g.ToList());
            })
            .OrderBy(g => g.Runs[0].Point)
            .ToList();
    }

    // What a figure was made from: the study, its manifest's hash and every run's run.json
    // and results.json hashes, so the figure can be traced to exact runs.
    public static JsonObject Provenance(StudyPlan plan, IEnumerable<PlannedRun> runs, IReadOnlyList<string> command,
        IReadOnlyList<string> outputs)
    {
        var d = plan.Definition;
        string? Hash(string path) => File.Exists(path)
            ? Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)))
            : null;
        return new JsonObject
        {
            ["tessa_version"] = StudyRunner.TessaVersion,
            ["created_utc"] = DateTime.UtcNow.ToString("o", CultureInfo.InvariantCulture),
            ["command"] = new JsonArray(command.Select(c => (JsonNode)JsonValue.Create(c)!).ToArray()),
            ["outputs"] = new JsonArray(outputs.Select(o => (JsonNode)JsonValue.Create(Path.GetFileName(o))!).ToArray()),
            ["study"] = new JsonObject
            {
                ["file"] = d.FilePath,
                ["seed"] = plan.Seed,
                ["study_json_sha256"] = Hash(d.FilePath),
                ["manifest_sha256"] = Hash(Path.Combine(d.Directory, StudyRunner.ManifestFile)),
            },
            ["runs"] = new JsonArray(runs.Select(r =>
            {
                var dir = StudyRunner.RunDirectory(d, r);
                return (JsonNode)new JsonObject
                {
                    ["id"] = r.Id,
                    ["run_json_sha256"] = Hash(Path.Combine(dir, "run.json")),
                    ["results_sha256"] = Hash(Path.Combine(dir, "artifacts", "results.json")),
                };
            }).ToArray()),
        };
    }
}
