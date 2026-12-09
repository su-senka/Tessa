using System.Text.Json.Nodes;

namespace Tessa.Config;

// Dotted key paths into a config document: "macroscopic_strain", "model.<option>" and
// "model.lamellae.<option>" (the nested group of the model section).
public static class ConfigPath
{
    public static JsonNode? Get(JsonNode? config, string path)
    {
        var node = config;
        foreach (var part in path.Split('.'))
            node = node is JsonObject o ? o[part] : null;
        return node;
    }

    // Sets the value at the path, creating the groups on the way; null removes the key.
    public static void Set(JsonObject config, string path, JsonNode? value)
    {
        var parts = path.Split('.');
        var node = config;
        for (int i = 0; i < parts.Length - 1; i++)
        {
            if (node[parts[i]] is not JsonObject child)
            {
                if (value is null) return;
                node[parts[i]] = child = [];
            }
            node = child;
        }
        if (value is null) node.Remove(parts[^1]);
        else node[parts[^1]] = value;
    }

    // Every leaf key of a JSON object as a dotted path under the prefix.
    public static IEnumerable<string> Leaves(JsonObject json, string prefix) =>
        json.SelectMany(kv => kv.Value is JsonObject child
            ? Leaves(child, prefix + kv.Key + ".")
            : [prefix + kv.Key]);
}
