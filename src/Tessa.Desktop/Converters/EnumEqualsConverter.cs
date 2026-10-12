using System.Globalization;
using Avalonia.Data;
using Avalonia.Data.Converters;

namespace Tessa.Desktop.Converters;

// Two-way glue for segmented controls: each RadioButton binds to the same enum
// property and claims it on check, ignoring the uncheck of its siblings.
public sealed class EnumEqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value?.ToString() == parameter?.ToString();

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true && parameter is not null
            ? Enum.Parse(Nullable.GetUnderlyingType(targetType) ?? targetType, parameter.ToString()!)
            : BindingOperations.DoNothing;
}
