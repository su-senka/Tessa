using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using ScottPlot;
using ScottPlot.Avalonia;

namespace Tessa.Desktop.Charts;

// A legend entry drawn as native text next to a coloured swatch (dot or line).
public sealed record LegendEntry(string Label, ScottPlot.Color Color, bool IsLine = false);

// What a chart drawing returns: a description of the data under the pointer, and its legend.
public sealed record ChartContent(Func<Coordinates, string?> Describe, IReadOnlyList<LegendEntry> Legend)
{
    public static implicit operator ChartContent(Func<Coordinates, string?> describe) => new(describe, []);
}

// A chart card: title, caption, a hover readout (what is under the pointer) and the plot.
public static class ChartCard
{
    public static Border Create(string title, string caption, Func<Plot, ChartContent> draw, double height = 300)
    {
        var readout = new TextBlock { Classes = { "callout", "secondary" }, Text = " ", TextTrimming = TextTrimming.CharacterEllipsis };
        var avaPlot = new AvaPlot { Height = height };
        var content = draw(avaPlot.Plot);
        var describe = content.Describe;
        avaPlot.Refresh();
        AutomationProperties.SetName(avaPlot, title);

        avaPlot.PointerMoved += (_, e) =>
        {
            var position = e.GetPosition(avaPlot);
            var scale = avaPlot.DisplayScale;
            var coordinates = avaPlot.Plot.GetCoordinates(new Pixel(position.X * scale, position.Y * scale));
            readout.Text = describe(coordinates) ?? " ";
        };
        avaPlot.PointerExited += (_, _) => readout.Text = " ";

        return new Border
        {
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top,
            Classes = { "group" },
            Padding = new Thickness(14, 12),
            Margin = new Thickness(0, 0, 10, 10),
            Child = new StackPanel
            {
                Spacing = 2,
                Children =
                {
                    Header(title, avaPlot),
                    new TextBlock { Classes = { "subheadline", "secondary" }, Text = caption, TextWrapping = TextWrapping.Wrap },
                    Legend(content.Legend),
                    readout,
                    avaPlot,
                },
            },
        };
    }

    private static Grid Header(string title, AvaPlot avaPlot)
    {
        var save = Tessa.Desktop.Services.ImageExport.Button(() => FileName(title) + ".png", (path, scale) =>
        {
            Tessa.Desktop.Services.ImageExport.SavePlot(avaPlot.Plot, avaPlot.Bounds.Size, path, scale);
            return Task.CompletedTask;
        });
        save.VerticalAlignment = Avalonia.Layout.VerticalAlignment.Top;
        Grid.SetColumn(save, 1);
        return new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { new TextBlock { Classes = { "headline" }, Text = title, TextWrapping = TextWrapping.Wrap }, save },
        };
    }

    // A file name from a title: letters, digits and dashes.
    public static string FileName(string title)
    {
        var chars = title.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray();
        var name = string.Join('-', new string(chars).Split('-', StringSplitOptions.RemoveEmptyEntries));
        return name.Length == 0 ? "chart" : name[..Math.Min(name.Length, 60)];
    }

    // Text wears text colours; only the swatch carries the series colour.
    private static Control Legend(IReadOnlyList<LegendEntry> entries)
    {
        var panel = new WrapPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        panel.IsVisible = entries.Count > 0;
        foreach (var e in entries)
        {
            var color = Avalonia.Media.Color.FromArgb(e.Color.A, e.Color.R, e.Color.G, e.Color.B);
            Control swatch = e.IsLine
                ? new Border { Width = 14, Height = 2, Background = new SolidColorBrush(color), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }
                : new Avalonia.Controls.Shapes.Ellipse { Width = 9, Height = 9, Fill = new SolidColorBrush(color), VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            panel.Children.Add(new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                Spacing = 6,
                Margin = new Thickness(0, 0, 16, 0),
                Children = { swatch, new TextBlock { Classes = { "callout" }, Text = e.Label } },
            });
        }
        return panel;
    }
}
