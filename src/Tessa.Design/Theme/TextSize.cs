using Avalonia;
using Avalonia.Controls;

namespace Tessa.Design.Theme;

// Settings ▸ General ▸ Text size (View ▸ Bigger ⌘+, Smaller ⌘−, Actual Size ⌘0): every font
// size of the type ramp times one scale, applied at once. Styles and views take their sizes
// from these resources ({DynamicResource BodyFontSize}), never as numbers; text drawn in code
// multiplies by Scale. Panels that hold text (sidebar, inspector) grow with it, less steeply.
public static class TextSize
{
    // The steps offered: 100 % to 200 % (WCAG 1.4.4 asks for 200 %).
    public static readonly IReadOnlyList<int> Steps = [100, 115, 130, 150, 175, 200];

    // The ramp at 100 %; Tokens.axaml declares the same values for the designer.
    public static readonly IReadOnlyDictionary<string, double> Ramp = new Dictionary<string, double>
    {
        ["LeadFontSize"] = 34,
        ["LargeTitleFontSize"] = 26,
        ["Title1FontSize"] = 22,
        ["Title2FontSize"] = 17,
        ["Title3FontSize"] = 15,
        ["BodyFontSize"] = 13,
        ["ControlFontSize"] = 12.5,
        ["CalloutFontSize"] = 12,
        ["SmallFontSize"] = 11.5,
        ["SubheadlineFontSize"] = 11,
        ["MiniFontSize"] = 10.5,
        ["FootnoteFontSize"] = 10,
        ["TinyFontSize"] = 9,
        // Fluent's own controls (check boxes, combo boxes, menus, tooltips).
        ["ControlContentThemeFontSize"] = 14,
        ["ToolTipContentThemeFontSize"] = 12,
    };

    // Icon sizes at 100 % (IconNSize, N px); they grow with the text they sit beside.
    public static readonly IReadOnlyList<int> Icons = [9, 10, 12, 13, 14, 15, 16];

    // Panel widths at 100 %; they follow the text at half its growth (200 % text: 150 %).
    public static readonly IReadOnlyDictionary<string, double> Panels = new Dictionary<string, double>
    {
        ["SidebarWidth"] = 216,
        ["InspectorWidth"] = 288,
        ["SummaryWidth"] = 230,
        ["SectionControlsWidth"] = 270,
        ["SettingsWidth"] = 560,
        ["AlertWidth"] = 380,
        ["StepperWidth"] = 96,
    };

    public static double Scale { get; private set; } = 1;

    public static double PanelScale => 1 + (Scale - 1) / 2;

    // Raised after a change, for text drawn in code (charts, legends, labels in the 3D view).
    public static event EventHandler? Changed;

    public static int Clamp(int percent) => Steps.MinBy(s => Math.Abs(s - percent));

    public static int Bigger(int percent) => Steps.FirstOrDefault(s => s > Clamp(percent), Steps[^1]);

    public static int Smaller(int percent) => Steps.LastOrDefault(s => s < Clamp(percent), Steps[0]);

    public static void Apply(Application app, int percent)
    {
        Scale = Clamp(percent) / 100.0;
        foreach (var (key, size) in Ramp) app.Resources[key] = Math.Round(size * Scale * 2) / 2;
        foreach (var (key, width) in Panels) app.Resources[key] = Math.Round(width * PanelScale);
        foreach (var size in Icons) app.Resources[$"Icon{size}Size"] = Math.Round(size * Scale * 2) / 2;
        Changed?.Invoke(null, EventArgs.Empty);
    }

    // A size of the ramp at the current scale (for text drawn in code).
    public static double Of(double size) => size * Scale;

    // Runs action when the control's look changes (appearance or text size) while it is in a
    // window, e.g. to redraw a chart.
    public static void OnLookChanged(Control control, Action action)
    {
        void OnChanged(object? sender, EventArgs e) => action();
        control.ActualThemeVariantChanged += (_, _) => action();
        control.AttachedToVisualTree += (_, _) => Changed += OnChanged;
        control.DetachedFromVisualTree += (_, _) => Changed -= OnChanged;
    }
}
