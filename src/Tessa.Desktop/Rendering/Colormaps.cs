using Avalonia.Media;

namespace Tessa.Desktop.Rendering;

// The colour map for scalars (propensity, densities): viridis, or cividis for readers with a
// red–green colour vision deficiency. A setting (AppSettings.ScalarColormap).
public enum ScalarColormap { Viridis, Cividis }

// A colour at a position (0–1) of a colour map.
public readonly record struct ColorStop(double Offset, Color Color);

// The colour maps of the app, in one place: the views colour with them and the legends are
// drawn from the same stops, so a legend can't disagree with the picture.
public static class Colormaps
{
    // Matplotlib's viridis and cividis sampled at nine evenly spaced points (linear
    // interpolation between them is within a few levels of the 256-entry tables).
    public static readonly IReadOnlyList<ColorStop> Viridis = Even(
        "#440154", "#472D7B", "#3B528B", "#2C728E", "#21918C", "#27AD81", "#5CC863", "#AADC32", "#FDE725");

    public static readonly IReadOnlyList<ColorStop> Cividis = Even(
        "#00224E", "#1A386F", "#434E6C", "#61656F", "#7D7C78", "#9A9376", "#BBAD6D", "#DDC858", "#FEE838");

    // Signed errors: ColorBrewer RdBu, blue below zero, its light grey at zero, red above.
    public static readonly IReadOnlyList<ColorStop> Diverging = Even("#2166AC", "#92C5DE", "#F7F7F7", "#F4A582", "#B2182B");

    // Smallest dihedral angle of a mesh element: dark red at 0°, through orange (5°, 10°) and
    // yellow (20°) to a pale neutral from 40° on, so the elements that matter stand out.
    public const double QualityMaxDegrees = 40;

    public static readonly IReadOnlyList<(double Degrees, Color Color)> QualityStops =
    [
        (0, Color.Parse("#B2182B")), (5, Color.Parse("#E34A33")), (10, Color.Parse("#FC8D59")),
        (20, Color.Parse("#FDCC8A")), (QualityMaxDegrees, Color.Parse("#DCE3EA")),
    ];

    public static readonly IReadOnlyList<ColorStop> Quality =
        QualityStops.Select(s => new ColorStop(s.Degrees / QualityMaxDegrees, s.Color)).ToArray();

    // Phases, and the grey of "no value" (an untwinned grain in the twin fraction error).
    public static readonly Color Matrix = Color.Parse("#C9CDD6");
    public static readonly Color Lamella = Color.Parse("#E8833A");
    public static readonly Color NoValue = Color.Parse("#B8B8BE");

    // The scalar colour map in use (set at startup from the settings and by the setting).
    public static ScalarColormap Scalar
    {
        get => s_scalar;
        set
        {
            if (s_scalar == value) return;
            s_scalar = value;
            ScalarChanged?.Invoke(null, EventArgs.Empty);
        }
    }

    private static ScalarColormap s_scalar = ScalarColormap.Viridis;

    // Views subscribe while attached (and unsubscribe when detached).
    public static event EventHandler? ScalarChanged;

    public static IReadOnlyList<ColorStop> ScalarStops => Stops(Scalar);

    public static IReadOnlyList<ColorStop> Stops(ScalarColormap map) => map == ScalarColormap.Cividis ? Cividis : Viridis;

    public static string Name(ScalarColormap map) => map == ScalarColormap.Cividis ? "cividis" : "viridis";

    // The colour at t (clamped to 0–1), interpolated linearly between the stops in sRGB.
    public static Color Sample(IReadOnlyList<ColorStop> stops, double t)
    {
        if (double.IsNaN(t)) t = 0;
        t = Math.Clamp(t, stops[0].Offset, stops[^1].Offset);
        for (int i = 1; i < stops.Count; i++)
        {
            var (o1, c1) = (stops[i].Offset, stops[i].Color);
            if (t > o1 && i < stops.Count - 1) continue;
            var (o0, c0) = (stops[i - 1].Offset, stops[i - 1].Color);
            double f = o1 > o0 ? Math.Clamp((t - o0) / (o1 - o0), 0, 1) : 1;
            byte Mix(byte a, byte b) => (byte)Math.Round(a + f * (b - a));
            return Color.FromRgb(Mix(c0.R, c1.R), Mix(c0.G, c1.G), Mix(c0.B, c1.B));
        }
        return stops[^1].Color;
    }

    // A left-to-right gradient of the stops (for legends).
    public static LinearGradientBrush Brush(IReadOnlyList<ColorStop> stops)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Avalonia.RelativePoint(0, 0, Avalonia.RelativeUnit.Relative),
            EndPoint = new Avalonia.RelativePoint(1, 0, Avalonia.RelativeUnit.Relative),
        };
        foreach (var s in stops) brush.GradientStops.Add(new GradientStop(s.Color, s.Offset));
        return brush;
    }

    private static ColorStop[] Even(params string[] colors) =>
        colors.Select((c, i) => new ColorStop((double)i / (colors.Length - 1), Color.Parse(c))).ToArray();
}
