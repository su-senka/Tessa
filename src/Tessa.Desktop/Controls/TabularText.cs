using System.Globalization;
using Avalonia;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Tessa.Desktop.Controls;

// Text drawn in code with tabular figures (OpenType tnum: every digit the same width), so a
// live value doesn't jitter as it changes; in the control's font.
internal static class TabularText
{
    private static readonly FontFeatureCollection Features = [FontFeature.Parse("tnum")];

    public static FormattedText Create(string text, Visual owner, double size, IBrush brush, FontWeight weight = FontWeight.Normal)
    {
        var family = owner.GetValue(TextElement.FontFamilyProperty);
        var formatted = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            new Typeface(family, FontStyle.Normal, weight), size, brush);
        formatted.SetFontFeatures(Features);
        return formatted;
    }
}
