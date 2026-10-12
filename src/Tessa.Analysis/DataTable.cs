using System.Globalization;

namespace Tessa.Analysis;

// A small column table read from CSV (like R's read.csv): a column whose values all parse
// as numbers is numeric, any other column is categorical.
public sealed class DataTable
{
    private readonly Dictionary<string, double[]> _numeric = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string[]> _categorical = new(StringComparer.Ordinal);

    public int RowCount { get; }
    public IReadOnlyList<string> Columns { get; }

    public DataTable(IReadOnlyDictionary<string, string[]> columns)
    {
        Columns = [.. columns.Keys];
        RowCount = columns.Count == 0 ? 0 : columns.Values.First().Length;
        foreach (var (name, values) in columns)
        {
            if (values.Length != RowCount)
                throw new ArgumentException($"Column '{name}' has {values.Length} rows, expected {RowCount}.");
            var parsed = new double[values.Length];
            bool numeric = true;
            for (int i = 0; i < values.Length && numeric; i++)
                numeric = TryParse(values[i], out parsed[i]);
            if (numeric) _numeric[name] = parsed;
            else _categorical[name] = values;
        }
    }

    public DataTable(IReadOnlyDictionary<string, double[]> numericColumns)
        : this(numericColumns.ToDictionary(kv => kv.Key,
            kv => kv.Value.Select(v => v.ToString("R", CultureInfo.InvariantCulture)).ToArray()))
    {
    }

    public static DataTable LoadCsv(string path)
    {
        var lines = File.ReadAllLines(path).Where(l => l.Trim().Length > 0).ToList();
        var header = SplitCsv(lines[0]);
        var rows = lines.Skip(1).Select(SplitCsv).ToList();
        var columns = new Dictionary<string, string[]>(StringComparer.Ordinal);
        for (int c = 0; c < header.Count; c++)
            columns[header[c]] = rows.Select(r => c < r.Count ? r[c] : "").ToArray();
        return new DataTable(columns);
    }

    public bool IsNumeric(string column) => _numeric.ContainsKey(column);
    public bool IsCategorical(string column) => _categorical.ContainsKey(column);

    public double[] Numeric(string column) =>
        _numeric.TryGetValue(column, out var v) ? v
        : throw new KeyNotFoundException($"No numeric column '{column}' (columns: {string.Join(", ", Columns)}).");

    public string[] Categorical(string column) =>
        _categorical.TryGetValue(column, out var v) ? v
        : throw new KeyNotFoundException($"No categorical column '{column}'.");

    // Factor levels in R's default (sorted) order.
    public string[] Levels(string column) => [.. Categorical(column).Distinct().Order(StringComparer.Ordinal)];

    private static bool TryParse(string value, out double result) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out result);

    // Comma-separated with optional double quotes (R's write.csv quotes strings).
    private static List<string> SplitCsv(string line)
    {
        var fields = new List<string>();
        var current = new System.Text.StringBuilder();
        bool quoted = false;
        for (int i = 0; i < line.Length; i++)
        {
            char ch = line[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else current.Append(ch);
            }
            else if (ch == '"') quoted = true;
            else if (ch == ',') { fields.Add(current.ToString().Trim()); current.Clear(); }
            else current.Append(ch);
        }
        fields.Add(current.ToString().Trim());
        return fields;
    }
}
