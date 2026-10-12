using System.Globalization;

namespace Tessa.Analysis;

// The subset of R's model formulas used by the thesis regressions:
//   response ~ [0 +] term + term + …
// where a term is one or more factors joined by ':' and a factor is a column name or
// I(expression) with + - * / ^, numbers, column names and parentheses. Categorical
// columns are coded like R: indicator columns for every level when the term's numeric
// part (or, for a categorical main effect, the intercept) is absent from the model,
// treatment contrasts (first level dropped) otherwise.
public sealed class Formula
{
    public string Text { get; }
    public string Response { get; }
    public bool HasIntercept { get; }

    // Terms in R's order: by degree (number of factors), then as written.
    public IReadOnlyList<IReadOnlyList<string>> Terms { get; }

    // Factor names in order of first appearance (used to order names within a term).
    private readonly List<string> _variables;

    private Formula(string text, string response, bool intercept, List<List<string>> terms, List<string> variables)
    {
        Text = text;
        Response = response;
        HasIntercept = intercept;
        Terms = terms.OrderBy(t => t.Count).ToList();
        _variables = variables;
    }

    public static Formula Parse(string text)
    {
        var parts = text.Split('~');
        if (parts.Length != 2) throw new FormatException($"Formula must have the form 'y ~ terms': {text}");
        var response = parts[0].Trim();

        bool intercept = true;
        var terms = new List<List<string>>();
        var variables = new List<string>();
        foreach (var raw in SplitTopLevel(parts[1], '+'))
        {
            var term = raw.Trim();
            if (term is "0" or "-1") { intercept = false; continue; }
            if (term == "1") continue;
            if (term.Length == 0) throw new FormatException($"Empty term in formula: {text}");

            var factors = SplitTopLevel(term, ':').Select(f => f.Trim()).ToList();
            foreach (var f in factors)
            {
                if (f.Contains('*') && !f.StartsWith("I(", StringComparison.Ordinal))
                    throw new FormatException($"'a*b' is not supported; write 'a + b + a:b' ({text}).");
                if (!variables.Contains(f)) variables.Add(f);
            }
            if (!terms.Any(t => t.ToHashSet().SetEquals(factors)))
                terms.Add(factors);
        }
        return new Formula(text, response, intercept, terms, variables);
    }

    // Factor levels of every categorical variable in the formula, as found in `data`.
    public Dictionary<string, string[]> FactorLevels(DataTable data) =>
        Terms.SelectMany(t => t).Distinct()
            .Where(f => IsCategorical(f, data))
            .ToDictionary(f => f, f => data.Levels(f));

    // The design matrix columns: name and values per row. Pass the levels of the fitted
    // data when building columns for new data, so the coding (and column order) matches.
    public List<(string Name, double[] Values)> DesignColumns(
        DataTable data, IReadOnlyDictionary<string, string[]>? levels = null)
    {
        var columns = new List<(string, double[])>();
        if (HasIntercept)
            columns.Add(("(Intercept)", Enumerable.Repeat(1.0, data.RowCount).ToArray()));

        foreach (var term in Terms)
        {
            var ordered = term.OrderBy(f => _variables.IndexOf(f)).ToList();
            var categorical = ordered.Where(f => IsCategorical(f, data)).ToList();
            if (categorical.Count > 1)
                throw new NotSupportedException($"Terms with more than one categorical variable are not supported: {string.Join(':', term)}");

            // Numeric product of the term's numeric factors.
            var numeric = ordered.Where(f => !IsCategorical(f, data)).ToList();
            var product = Enumerable.Repeat(1.0, data.RowCount).ToArray();
            foreach (var f in numeric)
            {
                var values = Evaluate(f, data);
                for (int i = 0; i < product.Length; i++) product[i] *= values[i];
            }

            if (categorical.Count == 0)
            {
                columns.Add((string.Join(':', ordered), product));
                continue;
            }

            var factor = categorical[0];
            var factorLevels = levels is not null && levels.TryGetValue(factor, out var known) ? known : data.Levels(factor);
            var labels = data.Categorical(factor);
            bool marginPresent = numeric.Count == 0
                ? HasIntercept
                : Terms.Any(t => t.ToHashSet().SetEquals(numeric));
            foreach (var level in marginPresent ? factorLevels.Skip(1) : factorLevels)
            {
                var values = product.Select((p, i) => labels[i] == level ? p : 0.0).ToArray();
                var name = string.Join(':', ordered.Select(f => f == factor ? factor + level : f));
                columns.Add((name, values));
            }
        }
        return columns;
    }

    private static bool IsCategorical(string factor, DataTable data) =>
        !factor.StartsWith("I(", StringComparison.Ordinal) && data.IsCategorical(factor);

    // Column name or I(expression).
    public static double[] Evaluate(string factor, DataTable data)
    {
        string expression = factor.StartsWith("I(", StringComparison.Ordinal) && factor.EndsWith(')')
            ? factor[2..^1]
            : factor;
        var parser = new ExpressionParser(expression);
        var node = parser.ParseExpression();
        parser.ExpectEnd();
        return Enumerable.Range(0, data.RowCount).Select(i => node(name => data.Numeric(name)[i])).ToArray();
    }

    private static List<string> SplitTopLevel(string text, char separator)
    {
        var parts = new List<string>();
        int depth = 0, start = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')') depth--;
            else if (text[i] == separator && depth == 0)
            {
                parts.Add(text[start..i]);
                start = i + 1;
            }
        }
        parts.Add(text[start..]);
        return parts;
    }

    // Recursive-descent parser for + - * / ^, unary minus, numbers, names and parentheses.
    private sealed class ExpressionParser(string text)
    {
        private int _pos;

        public Func<Func<string, double>, double> ParseExpression()
        {
            var left = ParseTerm();
            while (Peek() is '+' or '-')
            {
                char op = text[_pos++];
                var l = left; var r = ParseTerm();
                left = op == '+' ? v => l(v) + r(v) : v => l(v) - r(v);
            }
            return left;
        }

        public void ExpectEnd()
        {
            SkipSpaces();
            if (_pos != text.Length) throw new FormatException($"Unexpected '{text[_pos..]}' in '{text}'.");
        }

        private Func<Func<string, double>, double> ParseTerm()
        {
            var left = ParsePower();
            while (Peek() is '*' or '/')
            {
                char op = text[_pos++];
                var l = left; var r = ParsePower();
                left = op == '*' ? v => l(v) * r(v) : v => l(v) / r(v);
            }
            return left;
        }

        private Func<Func<string, double>, double> ParsePower()
        {
            var baseValue = ParseUnary();
            if (Peek() != '^') return baseValue;
            _pos++;
            var exponent = ParsePower(); // right-associative
            return v => Power(baseValue(v), exponent(v));
        }

        // R's R_pow: x*x for 2, repeated squaring (R_pow_di) for other integers.
        private static double Power(double x, double e)
        {
            if (e == 2) return x * x;
            if (e != Math.Floor(e) || Math.Abs(e) > int.MaxValue) return Math.Pow(x, e);
            int n = (int)Math.Abs(e);
            double result = 1;
            for (; ; )
            {
                if ((n & 1) != 0) result *= x;
                if ((n >>= 1) != 0) x *= x;
                else break;
            }
            return e < 0 ? 1 / result : result;
        }

        private Func<Func<string, double>, double> ParseUnary()
        {
            if (Peek() == '-') { _pos++; var inner = ParseUnary(); return v => -inner(v); }
            return ParsePrimary();
        }

        private Func<Func<string, double>, double> ParsePrimary()
        {
            SkipSpaces();
            if (Peek() == '(')
            {
                _pos++;
                var inner = ParseExpression();
                if (Peek() != ')') throw new FormatException($"Missing ')' in '{text}'.");
                _pos++;
                return inner;
            }
            int start = _pos;
            if (_pos < text.Length && (char.IsDigit(text[_pos]) || text[_pos] == '.'))
            {
                while (_pos < text.Length && (char.IsDigit(text[_pos]) || text[_pos] is '.' or 'e' or 'E'))
                    _pos++;
                double number = double.Parse(text[start.._pos], CultureInfo.InvariantCulture);
                return _ => number;
            }
            while (_pos < text.Length && (char.IsLetterOrDigit(text[_pos]) || text[_pos] is '_' or '.'))
                _pos++;
            if (start == _pos) throw new FormatException($"Unexpected '{text[_pos..]}' in '{text}'.");
            string name = text[start.._pos];
            return v => v(name);
        }

        private char Peek()
        {
            SkipSpaces();
            return _pos < text.Length ? text[_pos] : '\0';
        }

        private void SkipSpaces()
        {
            while (_pos < text.Length && text[_pos] == ' ') _pos++;
        }
    }
}
