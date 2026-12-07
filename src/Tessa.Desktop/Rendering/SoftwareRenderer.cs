using System.Numerics;

namespace Tessa.Desktop.Rendering;

// A triangle of a scene, oriented outwards (counter-clockwise seen from the front), with its
// colour (0xAARRGGBB), the item it belongs to (for picking and highlighting) and which of its
// edges to draw: bit 0 = AB, bit 1 = BC, bit 2 = CA (a polygon split into a fan draws only
// its own edges, not the fan's diagonals). Tag is a second, finer id (a mesh element), -1
// for none.
public readonly record struct SceneTriangle(Vector3 A, Vector3 B, Vector3 C, uint Color, int Item, byte Edges, int Tag = -1);

// A point to mark in a 3D view (drawn as a ring over the image), with its colour.
public readonly record struct SceneMarker(Vector3 Position, uint Color);

// An orbit camera around a point: azimuth and elevation of the eye direction (degrees, z
// up), a zoom factor on top of fitting the given radius to the view, and a pan (world units
// along the screen's right and up).
public readonly record struct OrbitCamera(double Azimuth, double Elevation, double Zoom, double PanX = 0, double PanY = 0)
{
    public static OrbitCamera Default => new(-55, 28, 1);

    // Eye direction d (towards the viewer), screen right r and screen up u, in world space.
    public (Vector3 D, Vector3 R, Vector3 U) Basis
    {
        get
        {
            double a = Azimuth * Math.PI / 180, e = Elevation * Math.PI / 180;
            var d = new Vector3((float)(Math.Cos(e) * Math.Cos(a)), (float)(Math.Cos(e) * Math.Sin(a)), (float)Math.Sin(e));
            var r = Vector3.Normalize(Vector3.Cross(Vector3.UnitZ, d));
            return (d, r, Vector3.Cross(d, r));
        }
    }

    // Pixels per world unit for a view of the given size fitting the given radius.
    public float Scale(double width, double height, float radius) =>
        (float)(Zoom * 0.5 * Math.Min(width, height) / Math.Max(radius, 1e-6f));

    // Screen position (x right, y down) and depth (larger is nearer) of a point.
    public Vector3 Project(Vector3 p, Vector3 centre, float radius, double width, double height)
    {
        var (d, r, u) = Basis;
        float scale = Scale(width, height, radius);
        var q = p - centre;
        return new Vector3(
            (float)(width / 2 + (Vector3.Dot(q, r) + PanX) * scale),
            (float)(height / 2 - (Vector3.Dot(q, u) + PanY) * scale),
            Vector3.Dot(q, d));
    }
}

// Renders triangles into a 32-bit premultiplied BGRA image with a depth buffer, on the CPU:
// orthographic projection, back faces culled, flat shading by a light slightly above and
// left of the viewer, and polygon edges drawn where a pixel is within the line width of an
// edge (so lines are exact and never fight the depth buffer). Rows are rendered in bands in
// parallel. Pixels with nothing drawn stay transparent; Items gives the item at each pixel
// (-1 for none).
public sealed class SoftwareRenderer
{
    private float[] _depth = [];

    public int Width { get; private set; }
    public int Height { get; private set; }
    public int[] Pixels { get; private set; } = [];
    public int[] Items { get; private set; } = [];
    public int[] Tags { get; private set; } = [];

    // pixelsPerUnit: screen pixels per device-independent pixel (line widths are in the
    // latter). highlighted[item]: draw the item's edges in the highlight colour, wider.
    public void Render(
        IReadOnlyList<SceneTriangle> triangles, OrbitCamera camera, Vector3 centre, float radius,
        int width, int height, float pixelsPerUnit, bool[]? highlighted = null, uint highlightColor = 0xFF0A84FF)
    {
        Resize(width, height);
        Array.Fill(Pixels, 0);
        Array.Fill(Items, -1);
        Array.Fill(Tags, -1);
        Array.Fill(_depth, float.NegativeInfinity);
        int n = triangles.Count;
        if (n == 0 || width == 0 || height == 0) return;

        var (d, r, u) = camera.Basis;
        float scale = camera.Scale(width, height, radius);
        float cx = width / 2f + (float)camera.PanX * scale, cy = height / 2f - (float)camera.PanY * scale;
        var light = Vector3.Normalize(0.35f * r + 0.6f * u + d);

        var screen = new Vector3[3 * n];
        var shade = new int[n];
        var edgeShade = new int[n];
        var visible = new bool[n];
        Parallel.For(0, n, i =>
        {
            var t = triangles[i];
            var normal = Vector3.Cross(t.B - t.A, t.C - t.A);
            if (Vector3.Dot(normal, d) <= 0 || normal.LengthSquared() == 0) return;
            visible[i] = true;
            float l = 0.42f + 0.58f * Math.Max(0, Vector3.Dot(Vector3.Normalize(normal), light));
            shade[i] = Shaded(t.Color, l);
            edgeShade[i] = Shaded(t.Color, l * 0.55f);
            screen[3 * i] = Project(t.A);
            screen[3 * i + 1] = Project(t.B);
            screen[3 * i + 2] = Project(t.C);
        });

        Vector3 Project(Vector3 p)
        {
            var q = p - centre;
            return new Vector3(cx + Vector3.Dot(q, r) * scale, cy - Vector3.Dot(q, u) * scale, Vector3.Dot(q, d));
        }

        // Bin triangles into bands of rows.
        int bandHeight = Math.Max(8, height / (4 * Environment.ProcessorCount));
        int bands = (height + bandHeight - 1) / bandHeight;
        var binned = new List<int>[bands];
        for (int b = 0; b < bands; b++) binned[b] = [];
        for (int i = 0; i < n; i++)
        {
            if (!visible[i]) continue;
            float minY = MathF.Min(screen[3 * i].Y, MathF.Min(screen[3 * i + 1].Y, screen[3 * i + 2].Y));
            float maxY = MathF.Max(screen[3 * i].Y, MathF.Max(screen[3 * i + 1].Y, screen[3 * i + 2].Y));
            int b0 = Math.Max(0, (int)MathF.Floor(minY) / bandHeight), b1 = Math.Min(bands - 1, (int)MathF.Ceiling(maxY) / bandHeight);
            for (int b = b0; b <= b1; b++) binned[b].Add(i);
        }

        float lineWidth = 0.6f * pixelsPerUnit, highlightWidth = 1.6f * pixelsPerUnit;
        int highlight = unchecked((int)highlightColor);
        Parallel.For(0, bands, band =>
        {
            int y0 = band * bandHeight, y1 = Math.Min(height, y0 + bandHeight);
            foreach (int i in binned[band])
            {
                var a = screen[3 * i];
                var b = screen[3 * i + 1];
                var c = screen[3 * i + 2];
                float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
                if (area == 0) continue;
                float sign = area > 0 ? 1 : -1, inv = 1 / area;
                int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(a.X, MathF.Min(b.X, c.X))));
                int maxX = Math.Min(width - 1, (int)MathF.Ceiling(MathF.Max(a.X, MathF.Max(b.X, c.X))));
                int minY = Math.Max(y0, (int)MathF.Floor(MathF.Min(a.Y, MathF.Min(b.Y, c.Y))));
                int maxY = Math.Min(y1 - 1, (int)MathF.Ceiling(MathF.Max(a.Y, MathF.Max(b.Y, c.Y))));

                var tri = triangles[i];
                bool lit = highlighted is not null && tri.Item >= 0 && tri.Item < highlighted.Length && highlighted[tri.Item];
                float width0 = lit ? highlightWidth : lineWidth;
                // Edge lengths for the distance of a pixel to each edge: w0 ↔ BC, w1 ↔ CA, w2 ↔ AB.
                float lbc = (tri.Edges & 2) != 0 ? 1 / MathF.Max(Vector2.Distance(new(b.X, b.Y), new(c.X, c.Y)), 1e-6f) : 0;
                float lca = (tri.Edges & 4) != 0 ? 1 / MathF.Max(Vector2.Distance(new(c.X, c.Y), new(a.X, a.Y)), 1e-6f) : 0;
                float lab = (tri.Edges & 1) != 0 ? 1 / MathF.Max(Vector2.Distance(new(a.X, a.Y), new(b.X, b.Y)), 1e-6f) : 0;
                int fill = shade[i], line = lit ? highlight : edgeShade[i];

                for (int y = minY; y <= maxY; y++)
                {
                    float py = y + 0.5f;
                    int row = y * width;
                    for (int x = minX; x <= maxX; x++)
                    {
                        float px = x + 0.5f;
                        float w0 = sign * ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px));
                        float w1 = sign * ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px));
                        float w2 = sign * ((a.X - px) * (b.Y - py) - (a.Y - py) * (b.X - px));
                        if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                        float z = sign * (w0 * a.Z + w1 * b.Z + w2 * c.Z) * inv;
                        int o = row + x;
                        if (z <= _depth[o]) continue;
                        _depth[o] = z;
                        Items[o] = tri.Item;
                        Tags[o] = tri.Tag;
                        bool edge = (lbc > 0 && w0 * lbc < width0) || (lca > 0 && w1 * lca < width0) || (lab > 0 && w2 * lab < width0);
                        Pixels[o] = edge ? line : fill;
                    }
                }
            }
        });
    }

    public int ItemAt(int x, int y) =>
        x < 0 || y < 0 || x >= Width || y >= Height ? -1 : Items[y * Width + x];

    public int TagAt(int x, int y) =>
        x < 0 || y < 0 || x >= Width || y >= Height ? -1 : Tags[y * Width + x];

    private void Resize(int width, int height)
    {
        if (width == Width && height == Height) return;
        Width = width;
        Height = height;
        Pixels = new int[width * height];
        Items = new int[width * height];
        Tags = new int[width * height];
        _depth = new float[width * height];
    }

    private static int Shaded(uint argb, float l)
    {
        uint r = (uint)Math.Min(255, ((argb >> 16) & 255) * l);
        uint g = (uint)Math.Min(255, ((argb >> 8) & 255) * l);
        uint b = (uint)Math.Min(255, (argb & 255) * l);
        return unchecked((int)(0xFF000000u | (r << 16) | (g << 8) | b));
    }
}
