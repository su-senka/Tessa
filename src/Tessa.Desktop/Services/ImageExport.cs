using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Tessa.Desktop.Controls;
using Tessa.Design.Localization;
using Tessa.Desktop.ViewModels;

namespace Tessa.Desktop.Services;

// Saving what is on screen as a PNG at a chosen pixel scale (1× screen size, 2× and 3× for
// slides, e-mail on high-density screens and print): charts, the section and 3D views, figures.
public static class ImageExport
{
    public static IReadOnlyList<double> Scales { get; } = [1, 2, 3];

    // A menu of the scales; choosing one asks where to save and calls save(path, scale).
    public static MenuFlyout Flyout(Control anchor, Func<string> suggestedName, Func<string, double, Task> save)
    {
        var flyout = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var scale in Scales)
        {
            var item = new MenuItem { Header = L.F("Save Image at {0}×…", scale) };
            item.Click += async (_, _) => await SaveAsync(anchor, suggestedName(), scale, save);
            flyout.Items.Add(item);
        }
        return flyout;
    }

    // A small "Save Image" button with the scale menu.
    public static Button Button(Func<string> suggestedName, Func<string, double, Task> save)
    {
        var icon = new PathIcon { Data = (Avalonia.Media.Geometry)Application.Current!.FindResource("IconShare")! };
        icon.Bind(Layoutable.WidthProperty, icon.GetResourceObservable("Icon14Size"));
        icon.Bind(Layoutable.HeightProperty, icon.GetResourceObservable("Icon14Size"));
        var button = new Button { Classes = { "more" }, Content = icon };
        ToolTip.SetTip(button, L.T("Save Image"));
        Avalonia.Automation.AutomationProperties.SetName(button, L.T("Save Image"));
        button.Flyout = Flyout(button, suggestedName, save);
        return button;
    }

    public static async Task SaveAsync(Control anchor, string suggestedName, double scale, Func<string, double, Task> save)
    {
        var dialogs = (TopLevel.GetTopLevel(anchor)?.DataContext as MainWindowViewModel)?.Dialogs;
        if (dialogs is null) return;
        if (await dialogs.SaveFileAsync(L.T("Save Image"), suggestedName, ["*.png"]) is not { } path) return;
        if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) path += ".png";
        await save(path, scale);
    }

    // The control as drawn, on the window's background, at scale × its size in pixels. The 3D
    // view renders itself again at that scale (not a magnified screen bitmap).
    public static void SaveControl(Control control, string path, double scale)
    {
        var size = control.Bounds.Size;
        var pixels = new PixelSize((int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale));
        if (pixels.Width <= 0 || pixels.Height <= 0) return;
        var dpi = new Vector(96 * scale, 96 * scale);
        var scenes = control.GetSelfAndVisualDescendantsOf<SceneView>().ToList();
        using var content = new RenderTargetBitmap(pixels, dpi);
        try
        {
            foreach (var s in scenes) s.ExportScale = scale;
            content.Render(control);
        }
        finally
        {
            foreach (var s in scenes)
            {
                s.ExportScale = null;
                s.InvalidateVisual();
            }
        }
        using var image = new RenderTargetBitmap(pixels, dpi);
        using (var context = image.CreateDrawingContext())
        {
            var rect = new Rect(size);
            context.FillRectangle(Background(control), rect);
            context.DrawImage(content, rect);
        }
#pragma warning disable CS0618 // the replacement overload's options type isn't in this Avalonia version
        image.Save(path);
#pragma warning restore CS0618
    }

    // A ScottPlot chart at its on-screen size × scale.
    public static void SavePlot(ScottPlot.Plot plot, Size size, string path, double scale)
    {
        var previous = plot.ScaleFactor;
        try
        {
            plot.ScaleFactor = scale;
            plot.SavePng(path, (int)Math.Ceiling(size.Width * scale), (int)Math.Ceiling(size.Height * scale));
        }
        finally
        {
            plot.ScaleFactor = previous;
        }
    }

    private static IBrush Background(Control control)
    {
        for (Visual? v = control; v is not null; v = Avalonia.VisualTree.VisualExtensions.GetVisualParent(v))
            if (v is Panel { Background: ISolidColorBrush p } && p.Color.A == 255) return p;
            else if (v is Border { Background: ISolidColorBrush b } && b.Color.A == 255) return b;
            else if (v is TopLevel { Background: ISolidColorBrush t } && t.Color.A == 255) return t;
        return control.ActualThemeVariant == Avalonia.Styling.ThemeVariant.Dark ? Brushes.Black : Brushes.White;
    }
}

internal static class VisualSearch
{
    public static IEnumerable<T> GetSelfAndVisualDescendantsOf<T>(this Visual visual) where T : Visual
    {
        if (visual is T self) yield return self;
        foreach (var d in Avalonia.VisualTree.VisualExtensions.GetVisualDescendants(visual))
            if (d is T t) yield return t;
    }
}
