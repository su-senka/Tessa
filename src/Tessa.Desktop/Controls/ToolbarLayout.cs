using Avalonia;
using Avalonia.Controls;

namespace Tessa.Desktop.Controls;

// Where a toolbar item goes (ToolbarLayout.Role).
public enum ToolbarRole { Leading, Title, Center, Fill, Flexible, Trailing }

// The window toolbar's layout: fixed items on the leading and trailing edges, a centred item
// (the Setup | Run | Analyze switch) or one filling the middle (a page's own items), and two
// items that give way when the window is narrow or the text large: the title and the run's
// progress, which shrink (and trim) before anything overlaps. Items never draw over each other;
// with no room left at all the middle item is cut at the trailing edge.
public sealed class ToolbarLayout : Panel
{
    public static readonly AttachedProperty<ToolbarRole> RoleProperty =
        AvaloniaProperty.RegisterAttached<ToolbarLayout, Control, ToolbarRole>("Role");

    public static ToolbarRole GetRole(Control control) => control.GetValue(RoleProperty);
    public static void SetRole(Control control, ToolbarRole value) => control.SetValue(RoleProperty, value);

    static ToolbarLayout() => AffectsParentMeasure<ToolbarLayout>(RoleProperty);

    public ToolbarLayout() => ClipToBounds = true;

    private readonly record struct Slots(double Leading, double Title, double Middle, double MiddleX, double Flexible, double Trailing);

    private Control? Find(ToolbarRole role) =>
        Children.FirstOrDefault(c => c.IsVisible && GetRole(c) == role);

    private Control? Middle => Find(ToolbarRole.Center) ?? Find(ToolbarRole.Fill);

    private static double Natural(Control? c, double height)
    {
        if (c is null) return 0;
        c.Measure(new Size(double.PositiveInfinity, height));
        return c.DesiredSize.Width;
    }

    private Slots Layout(double width, double height)
    {
        double leading = Natural(Find(ToolbarRole.Leading), height);
        double trailing = Natural(Find(ToolbarRole.Trailing), height);
        double title = Natural(Find(ToolbarRole.Title), height);
        // The progress takes its MaxWidth when there is room (its own width depends on the text).
        var flex = Find(ToolbarRole.Flexible);
        double flexible = flex is null ? 0 : double.IsFinite(flex.MaxWidth) ? flex.MaxWidth : Natural(flex, height);
        var middle = Middle;
        double middleWidth = Natural(middle, height);

        double spare = Math.Max(0, width - leading - trailing - middleWidth);
        // The title and the progress share what is left, each up to its natural width.
        double wanted = title + flexible;
        double titleSlot = wanted <= spare ? title : wanted > 0 ? spare * title / wanted : 0;
        double flexSlot = Math.Min(flexible, spare - titleSlot);
        titleSlot = Math.Min(title, spare - flexSlot);

        double left = leading + titleSlot, right = width - trailing - flexSlot;
        double x, w;
        if (middle is not null && GetRole(middle) == ToolbarRole.Fill)
        {
            x = left;
            w = Math.Max(0, right - left);
        }
        else
        {
            w = Math.Min(middleWidth, Math.Max(0, width - leading - trailing));
            x = Math.Clamp((width - w) / 2, left, Math.Max(left, right - w));
        }
        return new Slots(leading, titleSlot, w, x, flexSlot, trailing);
    }

    private Slots _slots;
    private double _measuredWidth = double.NaN;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = double.IsInfinity(availableSize.Width) ? 1280 : availableSize.Width;
        var s = _slots = Layout(width, availableSize.Height);
        _measuredWidth = width;
        double height = 0;
        void Fit(Control? c, double w)
        {
            if (c is null) return;
            c.Measure(new Size(w, availableSize.Height));
            height = Math.Max(height, c.DesiredSize.Height);
        }
        Fit(Find(ToolbarRole.Leading), s.Leading);
        Fit(Find(ToolbarRole.Title), s.Title);
        Fit(Middle, s.Middle);
        Fit(Find(ToolbarRole.Flexible), s.Flexible);
        Fit(Find(ToolbarRole.Trailing), s.Trailing);
        // Hidden centre/fill candidates still need a measure pass.
        foreach (var c in Children.Where(c => !c.IsVisible)) c.Measure(default);
        return new Size(width, double.IsInfinity(availableSize.Height) ? height : availableSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (finalSize.Width != _measuredWidth) MeasureOverride(finalSize);
        var s = _slots;
        double h = finalSize.Height;
        void Put(Control? c, double x, double w)
        {
            if (c is null) return;
            c.Arrange(new Rect(x, 0, w, h));
        }
        Put(Find(ToolbarRole.Leading), 0, s.Leading);
        Put(Find(ToolbarRole.Title), s.Leading, s.Title);
        Put(Middle, s.MiddleX, s.Middle);
        Put(Find(ToolbarRole.Flexible), finalSize.Width - s.Trailing - s.Flexible, s.Flexible);
        Put(Find(ToolbarRole.Trailing), finalSize.Width - s.Trailing, s.Trailing);
        foreach (var c in Children.Where(c => !c.IsVisible)) c.Arrange(default);
        return finalSize;
    }
}
