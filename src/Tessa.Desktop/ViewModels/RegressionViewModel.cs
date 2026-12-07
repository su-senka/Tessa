using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Tessa.Analysis;
using Tessa.Desktop.Localization;

namespace Tessa.Desktop.ViewModels;

// Least-squares regression with R formulas (port of linreg.R).
public sealed partial class RegressionViewModel : ObservableObject, IPage
{
    public string Title => L.T("Regression");
    public string? Subtitle => L.T("Least squares with R-style formulas");

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _dataPath = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _formula = "TSED ~ 0 + epsilon:model + I(epsilon^2):model";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Inspector))] private string _compareFormula = "";
    [ObservableProperty] private string _curveVariable = "";
    [ObservableProperty] private string? _error;
    [ObservableProperty] private string? _summary;
    [ObservableProperty] private string? _anova;
    [ObservableProperty] private LinearModel? _model;
    [ObservableProperty] private DataTable? _data;
    [ObservableProperty] private IReadOnlyList<string> _columns = [];

    public object? Inspector => new InfoSection[]
    {
        new(L.T("Formulas"), [
            new InfoRow("0 +", L.T("No intercept")),
            new InfoRow("a:b", L.T("Interaction (a categorical column gives one term per level)")),
            new InfoRow("I(expr)", L.T("Arithmetic, e.g. I(epsilon^2), I(kappa*epsilon)")),
        ]),
        new(L.T("Data"), Columns.Count == 0
            ? [new InfoRow(L.T("Columns"), L.T("Choose a CSV file"))]
            : Columns.Select(c => new InfoRow(c, Data!.IsNumeric(c) ? "numeric" : "categorical")).ToList()),
        new(L.T("Command"), [new InfoRow("tessa", CommandLine)]),
    };

    public string CommandLine =>
        $"tessa fit --data {(DataPath.Length == 0 ? "<csv>" : DataPath)} --formula \"{Formula}\"" +
        (CompareFormula.Trim().Length > 0 ? $" --compare \"{CompareFormula}\"" : "");

    partial void OnDataPathChanged(string value)
    {
        try
        {
            Data = File.Exists(value) ? DataTable.LoadCsv(value) : null;
            Columns = Data?.Columns ?? [];
            Error = null;
        }
        catch (Exception ex) when (ex is IOException or FormatException or ArgumentException)
        {
            Data = null;
            Columns = [];
            Error = ex.Message;
        }
        OnPropertyChanged(nameof(Inspector));
    }

    [RelayCommand]
    private void Fit()
    {
        Error = null;
        Summary = null;
        Anova = null;
        Model = null;
        try
        {
            if (Data is null) throw new ArgumentException(L.T("Choose a CSV file with the data."));
            var model = LinearModel.Fit(Formula, Data);
            Summary = model.Summary();
            if (CompareFormula.Trim().Length > 0)
                Anova = LinearModel.Compare(LinearModel.Fit(CompareFormula, Data), model).ToString();
            Model = model;

            if (CurveVariable.Length == 0)
            {
                CurveVariable = model.Formula.Terms.SelectMany(t => t).FirstOrDefault(Data.IsNumeric) ?? "";
            }
        }
        catch (Exception ex) when (ex is ArgumentException or FormatException or KeyNotFoundException or NotSupportedException)
        {
            Error = ex.Message;
        }
    }

    // The categorical variable of the formula, if any (curves are drawn per level).
    public string? GroupVariable =>
        Model is null || Data is null ? null : Model.Formula.Terms.SelectMany(t => t).FirstOrDefault(Data.IsCategorical);

    public (double From, double To)? CurveRange =>
        Data is not null && CurveVariable.Length > 0 && Data.IsNumeric(CurveVariable)
            ? (Data.Numeric(CurveVariable).Min(), Data.Numeric(CurveVariable).Max())
            : null;

    public static string FormatNumber(double v) => v.ToString("G6", CultureInfo.InvariantCulture);
}
