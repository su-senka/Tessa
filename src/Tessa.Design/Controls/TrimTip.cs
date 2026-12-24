using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Tessa.Design.Controls;

// Text cut with an ellipsis shows all of itself as a tooltip, and only then. Styles.axaml turns
// it on for every TextBlock; a tooltip a view sets itself is left alone.
public static class TrimTip
{
    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, bool>("IsEnabled", typeof(TrimTip));

    // Marks a tooltip this class set (so it can take it away again).
    private static readonly AttachedProperty<bool> OwnsTipProperty =
        AvaloniaProperty.RegisterAttached<TextBlock, bool>("OwnsTip", typeof(TrimTip));

    public static bool GetIsEnabled(TextBlock block) => block.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(TextBlock block, bool value) => block.SetValue(IsEnabledProperty, value);

    static TrimTip()
    {
        IsEnabledProperty.Changed.AddClassHandler<TextBlock>((block, e) =>
        {
            if (e.NewValue is true)
            {
                block.SizeChanged += OnSizeChanged;
                block.PropertyChanged += OnPropertyChanged;
                Update(block);
            }
            else
            {
                block.SizeChanged -= OnSizeChanged;
                block.PropertyChanged -= OnPropertyChanged;
            }
        });
    }

    private static void OnSizeChanged(object? sender, SizeChangedEventArgs e)
    {
        if (sender is TextBlock block) Update(block);
    }

    private static void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (sender is TextBlock block && (e.Property == TextBlock.TextProperty || e.Property == TextBlock.TextTrimmingProperty))
            Update(block);
    }

    private static void Update(TextBlock block)
    {
        if (block.TextTrimming == TextTrimming.None && !block.GetValue(OwnsTipProperty)) return;
        bool own = block.GetValue(OwnsTipProperty);
        if (ToolTip.GetTip(block) is not null && !own) return; // the view's own tooltip
        bool trimmed = block.TextTrimming != TextTrimming.None && block.Text is { Length: > 0 }
            && block.TextLayout.TextLines.Any(line => line.HasCollapsed);
        if (trimmed)
        {
            ToolTip.SetTip(block, block.Text);
            block.SetValue(OwnsTipProperty, true);
        }
        else if (own)
        {
            block.ClearValue(ToolTip.TipProperty);
            block.SetValue(OwnsTipProperty, false);
        }
    }
}
