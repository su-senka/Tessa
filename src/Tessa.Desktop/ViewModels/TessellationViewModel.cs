using System.Globalization;
using Tessa.Geometry;

namespace Tessa.Desktop.ViewModels;

// A Neper .tess file opened on its own (File ▸ Open Tessellation…): any tessellation Neper
// writes, 2D or 3D, any domain, periodic or multiscale, shown with the section and 3D views
// of a run. The inspector describes the file.
public sealed class TessellationViewModel : IPage
{
    public TessellationViewModel(string file)
    {
        FilePath = Path.GetFullPath(file);
        Section = new SectionViewModel(FilePath);
        Section.EnsureLoaded();
        Inspector = BuildInspector();
    }

    public string FilePath { get; }
    public SectionViewModel Section { get; }

    public string Title => Path.GetFileName(FilePath);
    public string? Subtitle => Section.Tessellation is { } t ? Describe(t) : "Can't be read";
    public object? Inspector { get; }

    // "3D · 120 cells", read from the file's header (for the sidebar, without parsing it all).
    public static string Describe(string file)
    {
        try
        {
            using var reader = new StreamReader(file);
            int dimension = 3, cells = -1;
            for (string? line; (line = reader.ReadLine()) is not null && cells < 0;)
            {
                var t = line.Trim();
                if (t == "**general" && reader.ReadLine() is { } g)
                    int.TryParse(g.Trim().Split(' ')[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out dimension);
                else if (t == "**cell" && reader.ReadLine() is { } c)
                    int.TryParse(c.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out cells);
            }
            return cells < 0 ? "Neper tessellation" : $"{dimension}D · {cells} cells";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "Neper tessellation";
        }
    }

    private static string Describe(Tessellation t) => $"{t.Dimension}D · {t.CellCount} cells";

    private InfoSection[] BuildInspector()
    {
        var file = new InfoSection("File", [new InfoRow("Path", FilePath)]);
        if (Section.Tessellation is not { } t)
            return [file, new InfoSection("Tessellation", [new InfoRow("Error", Section.Message ?? "Can't be read")])];
        string Num(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        var (min, max) = t.Bounds;
        var rows = new List<InfoRow>
        {
            new("Dimension", $"{t.Dimension}D"),
            new("Cells", t.CellCount.ToString(CultureInfo.InvariantCulture)),
            new("Vertices", t.Vertices.Count.ToString(CultureInfo.InvariantCulture)),
            new("Faces", t.Faces.Count.ToString(CultureInfo.InvariantCulture)),
            new("Extent", t.Dimension == 2
                ? $"{Num(max.X - min.X)} × {Num(max.Y - min.Y)}"
                : $"{Num(max.X - min.X)} × {Num(max.Y - min.Y)} × {Num(max.Z - min.Z)}",
                $"from ({Num(min.X)}, {Num(min.Y)}, {Num(min.Z)})"),
        };
        if (t.ScaleIds is { Count: > 0 } scale) rows.Add(new InfoRow("Scales", (scale[0].Length).ToString(CultureInfo.InvariantCulture)));
        var orientation = new List<InfoRow>
        {
            new("Descriptor", t.OrientationDescriptor ?? "None"),
            new("Crystal symmetry", t.CrystalSymmetry ?? "Not given"),
        };
        if (t.OrientationDescriptor is { } d && !Tessa.Crystallography.NeperOrientation.IsSupported(d))
            orientation.Add(new InfoRow("Colours", "Not available for this descriptor"));
        return [file, new InfoSection("Tessellation", rows), new InfoSection("Orientations", orientation)];
    }
}
