using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Tessa.RegressionTests.Support;

// Approved-output testing for numerical results.
//
// Numbers are compared with a combined absolute/relative tolerance so the snapshots
// survive libm differences between platforms; everything else must match exactly.
// Set TESSA_UPDATE_SNAPSHOTS=1 to (re)write the committed snapshot files — only do
// this for an intentional, reviewed change in simulation output.
internal static class Snapshot
{
    public const double DefaultTolerance = 1e-12;

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    public static bool UpdateRequested =>
        Environment.GetEnvironmentVariable("TESSA_UPDATE_SNAPSHOTS") == "1";

    public static void Match(string name, JsonNode actual, double tolerance = DefaultTolerance)
    {
        var path = Path.Combine(RepoPaths.Snapshots, name + ".json");

        if (UpdateRequested)
        {
            Directory.CreateDirectory(RepoPaths.Snapshots);
            File.WriteAllText(path, actual.ToJsonString(WriteOptions) + "\n", new UTF8Encoding(false));
            return;
        }

        Assert.True(File.Exists(path),
            $"Snapshot '{name}' is missing. Run the tests with TESSA_UPDATE_SNAPSHOTS=1 to create it.");

        var expected = JsonNode.Parse(File.ReadAllText(path))!;
        AssertEquivalent(expected, actual, tolerance, "$");
    }

    public static void AssertEquivalent(JsonNode? expected, JsonNode? actual, double tolerance, string path)
    {
        switch (expected)
        {
            case null:
                Assert.True(actual is null, $"{path}: expected null, got {actual?.ToJsonString()}");
                return;

            case JsonObject expectedObject:
            {
                var actualObject = Assert.IsType<JsonObject>(actual, exactMatch: false);
                var expectedKeys = expectedObject.Select(p => p.Key).Order().ToList();
                var actualKeys = actualObject.Select(p => p.Key).Order().ToList();
                Assert.True(expectedKeys.SequenceEqual(actualKeys),
                    $"{path}: keys differ. expected [{string.Join(", ", expectedKeys)}], actual [{string.Join(", ", actualKeys)}]");
                foreach (var (key, value) in expectedObject)
                    AssertEquivalent(value, actualObject[key], tolerance, $"{path}.{key}");
                return;
            }

            case JsonArray expectedArray:
            {
                var actualArray = Assert.IsType<JsonArray>(actual, exactMatch: false);
                Assert.True(expectedArray.Count == actualArray.Count,
                    $"{path}: length {actualArray.Count}, expected {expectedArray.Count}");
                for (int i = 0; i < expectedArray.Count; i++)
                    AssertEquivalent(expectedArray[i], actualArray[i], tolerance, $"{path}[{i}]");
                return;
            }

            case JsonValue expectedValue when expectedValue.GetValueKind() == JsonValueKind.Number:
            {
                Assert.True(actual is JsonValue actualValue && actualValue.GetValueKind() == JsonValueKind.Number,
                    $"{path}: expected a number, got {actual?.ToJsonString()}");
                double e = AsDouble(expectedValue);
                double a = AsDouble(actual!);
                Assert.True(NumbersMatch(e, a, tolerance),
                    $"{path}: expected {e:R}, actual {a:R} (|Δ|={Math.Abs(e - a):E3})");
                return;
            }

            default:
                Assert.True(JsonNode.DeepEquals(expected, actual),
                    $"{path}: expected {expected.ToJsonString()}, actual {actual?.ToJsonString()}");
                return;
        }
    }

    // Parsed from the JSON text so in-memory integers and doubles compare alike.
    private static double AsDouble(JsonNode node) =>
        double.Parse(node.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);

    public static bool NumbersMatch(double expected, double actual, double tolerance) =>
        expected.Equals(actual) ||
        Math.Abs(expected - actual) <= tolerance * Math.Max(1.0, Math.Abs(expected));
}
