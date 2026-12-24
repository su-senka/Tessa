using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Tessa.Crystallography;

namespace Tessa.Desktop.Controls;

// The colour key of the cubic IPF colouring: the standard triangle [001]–[101]–[111] in
// stereographic projection, with its corners labelled.
public sealed class IpfKey : Control
{
    private const int Pixels = 96;
    private static WriteableBitmap? _bitmap;

    // Stereographic projection of the corners (x right, y up): [001] at the origin.
    private static readonly double Edge = Math.Sqrt(2) - 1;                 // [101]
    private static readonly double Top = 1 / (Math.Sqrt(3) + 1);            // [111] = (Top, Top)

    // Its size follows the text size, so the corner labels keep their place.
    public IpfKey()
    {
        Resize();
        Tessa.Design.Theme.TextSize.OnLookChanged(this, () => { Resize(); InvalidateVisual(); });
    }

    private void Resize()
    {
        Width = 130 * Tessa.Design.Theme.TextSize.Scale;
        Height = 104 * Tessa.Design.Theme.TextSize.Scale;
    }

    private static WriteableBitmap Bitmap()
    {
        if (_bitmap is not null) return _bitmap;
        var bitmap = new WriteableBitmap(new PixelSize(Pixels, Pixels), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        using (var buffer = bitmap.Lock())
        {
            var row = new byte[buffer.RowBytes];
            for (int py = 0; py < Pixels; py++)
            {
                Array.Clear(row);
                for (int px = 0; px < Pixels; px++)
                {
                    // Pixel → projection plane (x ∈ [0, Edge], y ∈ [0, Edge], y up).
                    double x = (px + 0.5) / Pixels * Edge, y = (Pixels - py - 0.5) / Pixels * Edge;
                    double r2 = x * x + y * y;
                    var d = (X: 2 * x / (1 + r2), Y: 2 * y / (1 + r2), Z: (1 - r2) / (1 + r2));
                    // Inside the triangle: z ≥ x ≥ y ≥ 0.
                    if (!(d.Y >= 0 && d.X >= d.Y && d.Z >= d.X)) continue;
                    var (r, g, b) = IpfColoring.Reduced(d.X, d.Y, d.Z);
                    int o = px * 4;
                    row[o] = (byte)(255 * b);
                    row[o + 1] = (byte)(255 * g);
                    row[o + 2] = (byte)(255 * r);
                    row[o + 3] = 255;
                }
                System.Runtime.InteropServices.Marshal.Copy(row, 0, buffer.Address + py * buffer.RowBytes, row.Length);
            }
        }
        return _bitmap = bitmap;
    }

    public override void Render(DrawingContext context)
    {
        double k = Tessa.Design.Theme.TextSize.Scale;
        double size = 84 * k, left = 14 * k, top = 6 * k;
        context.DrawImage(Bitmap(), new Rect(0, 0, Pixels, Pixels), new Rect(left, top, size, size));
        var brush = this.TryFindResource("TextSecondaryBrush", ActualThemeVariant, out var value) && value is IBrush b ? b : Brushes.Gray;
        void Label(string text, double x, double y)
        {
            var formatted = new FormattedText(text, System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                Typeface.Default, 10 * k, brush);
            context.DrawText(formatted, new Point(x, y));
        }
        Label("001", 0, top + size + 1);
        Label("101", left + size - 10 * k, top + size + 1);
        Label("111", left + size * Top / Edge + 2 * k, top + size * (1 - Top / Edge) - 12 * k);
    }
}
