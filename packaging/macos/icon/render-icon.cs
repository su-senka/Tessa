// Renders the Tessa app icon into an .iconset folder (run by packaging/macos/make-icon.sh).
//
//   dotnet run packaging/macos/icon/render-icon.cs -- <out.iconset>
//
// The icon is a full-bleed square (macOS applies the rounded mask): a small Laguerre-like
// tessellation of grains in blues, with the central grain in the accent orange crossed by
// twin lamellae — the thing Tessa simulates. Drawn as vectors at every size.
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

// Generators of the tessellation on a 1024 canvas; index 0 is the twinned grain.
var seeds = new SKPoint[]
{
    new(500, 530), new(170, 180), new(560, 120), new(930, 260), new(150, 600),
    new(890, 700), new(300, 960), new(700, 950), new(980, 1000), new(40, 1000), new(1000, -20),
};
var blues = new[]
{
    SKColor.Parse("#3A86E8"), SKColor.Parse("#2A6FCF"), SKColor.Parse("#4B95EE"), SKColor.Parse("#2563BF"),
    SKColor.Parse("#3479DA"), SKColor.Parse("#1F58B0"), SKColor.Parse("#4590EB"), SKColor.Parse("#2B6BC8"),
    SKColor.Parse("#3C82E2"), SKColor.Parse("#2766C4"),
};
var boundary = SKColor.Parse("#0F2E66");
var grain = SKColor.Parse("#EB6834");
var lamella = SKColor.Parse("#FFC9A6");

foreach (var (name, size) in sizes)
{
    using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
    var canvas = surface.Canvas;
    canvas.Scale(size / 1024f);

    using (var fill = new SKPaint { Color = boundary, IsAntialias = true })
        canvas.DrawRect(0, 0, 1024, 1024, fill);

    for (int i = 0; i < seeds.Length; i++)
    {
        using var cell = VoronoiCell(seeds, i);
        using var paint = new SKPaint
        {
            Color = i == 0 ? grain : blues[(i - 1) % blues.Length],
            IsAntialias = true,
        };
        canvas.Save();
        canvas.ClipPath(cell, antialias: true);
        canvas.DrawRect(0, 0, 1024, 1024, paint);
        if (i == 0)
        {
            // Twin lamellae: three parallel bands across the grain.
            using var band = new SKPaint { Color = lamella, IsAntialias = true };
            canvas.RotateDegrees(-32, seeds[0].X, seeds[0].Y);
            foreach (var (offset, width) in new[] { (-120f, 46f), (10f, 66f), (130f, 40f) })
                canvas.DrawRect(seeds[0].X - 600, seeds[0].Y + offset - width / 2, 1200, width, band);
        }
        canvas.Restore();

        // Grain boundaries: stroke every cell (a shared edge is drawn twice).
        using var stroke = new SKPaint
        {
            Color = boundary, IsAntialias = true, Style = SKPaintStyle.Stroke,
            StrokeWidth = 22, StrokeJoin = SKStrokeJoin.Round,
        };
        canvas.DrawPath(cell, stroke);
    }

    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    using var file = File.Create(Path.Combine(outDir, name + ".png"));
    data.SaveTo(file);
}
Console.WriteLine($"Wrote {sizes.Length} images to {outDir}");

// The Voronoi cell of seeds[i] in the canvas: the square clipped by every bisector.
static SKPath VoronoiCell(SKPoint[] seeds, int i)
{
    var polygon = new List<SKPoint> { new(-50, -50), new(1074, -50), new(1074, 1074), new(-50, 1074) };
    for (int j = 0; j < seeds.Length; j++)
    {
        if (j == i) continue;
        var p = seeds[i];
        var q = seeds[j];
        // Keep points x with (x − m)·(q − p) ≤ 0, m the midpoint.
        var m = new SKPoint((p.X + q.X) / 2, (p.Y + q.Y) / 2);
        var n = new SKPoint(q.X - p.X, q.Y - p.Y);
        float Side(SKPoint x) => (x.X - m.X) * n.X + (x.Y - m.Y) * n.Y;
        var clipped = new List<SKPoint>();
        for (int k = 0; k < polygon.Count; k++)
        {
            var a = polygon[k];
            var b = polygon[(k + 1) % polygon.Count];
            float sa = Side(a), sb = Side(b);
            if (sa <= 0) clipped.Add(a);
            if ((sa < 0 && sb > 0) || (sa > 0 && sb < 0))
            {
                float t = sa / (sa - sb);
                clipped.Add(new SKPoint(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y)));
            }
        }
        polygon = clipped;
    }
    var path = new SKPath();
    path.AddPoly(polygon.ToArray(), close: true);
    return path;
}
