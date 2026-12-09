// Renders the Tessa app icon into an .iconset folder (run by packaging/macos/make-icon.sh).
//
//   dotnet run packaging/macos/icon/render-icon.cs -- <out.iconset>
//
// The icon is Tessa's logo, the "Mirror" mark of assets/logo (make-logos.py, mirror.svg, in the
// "midnight" scheme): lattice lines reflected across a twin boundary, white on a navy gradient,
// the twin plane in light blue. A full-bleed square (macOS applies the rounded mask and its own
// light), drawn as vectors at every size.
#:package SkiaSharp@3.119.0
#:property ManagePackageVersionsCentrally=false
#:property TreatWarningsAsErrors=false
#:property AnalysisLevel=none

using SkiaSharp;

var outDir = args.Length > 0 ? args[0] : "Tessa.iconset";
Directory.CreateDirectory(outDir);

// (file name, pixel size)
var sizes = new (string Name, int Size)[]
{
    ("icon_16x16", 16), ("icon_16x16@2x", 32), ("icon_32x32", 32), ("icon_32x32@2x", 64),
    ("icon_128x128", 128), ("icon_128x128@2x", 256), ("icon_256x256", 256), ("icon_256x256@2x", 512),
    ("icon_512x512", 512), ("icon_512x512@2x", 1024),
};

// The mark on a 100-unit square, as in assets/logo/make-logos.py.
var top = SKColor.Parse("#1A3A9C");
var bottom = SKColor.Parse("#071645");
var lattice = SKColor.Parse("#FFFFFF");
var plane = SKColor.Parse("#6F92FF");

foreach (var (name, size) in sizes)
{
    using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
    var canvas = surface.Canvas;
    canvas.Scale(size / 100f);

    using (var fill = new SKPaint
    {
        IsAntialias = true,
        Shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, 100), [top, bottom], SKShaderTileMode.Clamp),
    })
        canvas.DrawRect(0, 0, 100, 100, fill);

    // Lattice lines: chevrons meeting at the twin plane (x = 50), inside a circle.
    canvas.Save();
    using (var circle = new SKPath())
    {
        circle.AddCircle(50, 50, 36);
        canvas.ClipPath(circle, antialias: true);
    }
    using (var line = new SKPaint
    {
        Color = lattice, IsAntialias = true, Style = SKPaintStyle.Stroke,
        StrokeWidth = 7, StrokeJoin = SKStrokeJoin.Miter, StrokeCap = SKStrokeCap.Butt,
    })
        for (int y = -40; y < 100; y += 14)
        {
            using var chevron = new SKPath();
            chevron.MoveTo(0, y);
            chevron.LineTo(50, y + 24);
            chevron.LineTo(100, y);
            canvas.DrawPath(chevron, line);
        }
    canvas.Restore();

    // The twin plane.
    using (var paint = new SKPaint { Color = plane, IsAntialias = true })
        canvas.DrawRoundRect(46, 12, 8, 76, 4, 4, paint);

    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    using var file = File.Create(Path.Combine(outDir, name + ".png"));
    data.SaveTo(file);
}
Console.WriteLine($"Wrote {sizes.Length} images to {outDir}");
