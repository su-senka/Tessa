using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Tessa.Desktop.Rendering;

namespace Tessa.Desktop.Views;

// Settings: the scalar colour map. Kept in step with Colormaps.Scalar while shown (another
// copy of the control may change it).
public partial class ColormapSetting : UserControl
{
    public ColormapSetting()
    {
        InitializeComponent();
        ViridisButton.IsCheckedChanged += (_, _) => Choose(ViridisButton, ScalarColormap.Viridis);
        CividisButton.IsCheckedChanged += (_, _) => Choose(CividisButton, ScalarColormap.Cividis);
        Show();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Colormaps.ScalarChanged += OnScalarChanged;
        Show();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Colormaps.ScalarChanged -= OnScalarChanged;
    }

    private void OnScalarChanged(object? sender, EventArgs e) => Show();

    private void Show()
    {
        ViridisButton.IsChecked = Colormaps.Scalar == ScalarColormap.Viridis;
        CividisButton.IsChecked = Colormaps.Scalar == ScalarColormap.Cividis;
    }

    private static void Choose(RadioButton button, ScalarColormap map)
    {
        if (button.IsChecked != true || Colormaps.Scalar == map) return;
        Colormaps.Scalar = map;
        if (Application.Current is App app && app.Settings is { } settings)
            settings.Update(s => s with { ScalarColormap = map });
    }
}
