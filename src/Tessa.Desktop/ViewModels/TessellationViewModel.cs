using System.Globalization;
using Tessa.Geometry;
using Tessa.Desktop.Localization;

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
    public string? Subtitle => Section.Tessellation is { } t ? Describe(t) : L.T("Can't be read");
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
            return cells < 0 ? L.T("Neper tessellation") : L.P(cells, "{0}D · {1} cell|{0}D · {1} cells", dimension, cells);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return L.T("Neper tessellation");
        }
    }

    private static string Describe(Tessellation t) => L.P(t.CellCount, "{0}D · {1} cell|{0}D · {1} cells", t.Dimension, t.CellCount);

    private InfoSection[] BuildInspector()
    {
        var file = new InfoSection(L.T("File"), [new InfoRow(L.T("Path"), FilePath)]);
        if (Section.Tessellation is not { } t)
            return [file, new InfoSection(L.T("Tessellation"), [new InfoRow(L.T("Error"), Section.Message ?? L.T("Can't be read"))])];
        string Num(double v) => v.ToString("0.####", CultureInfo.InvariantCulture);
        var (min, max) = t.Bounds;
        var rows = new List<InfoRow>
        {
            new(L.T("Dimension"), $"{t.Dimension}D"),
            new(L.T("Cells"), t.CellCount.ToString(CultureInfo.InvariantCulture)),
            new(L.T("Vertices"), t.Vertices.Count.ToString(CultureInfo.InvariantCulture)),
            new(L.T("Faces"), t.Faces.Count.ToString(CultureInfo.InvariantCulture)),
            new(L.T("Extent"), t.Dimension == 2
                ? $"{Num(max.X - min.X)} × {Num(max.Y - min.Y)}"
                : $"{Num(max.X - min.X)} × {Num(max.Y - min.Y)} × {Num(max.Z - min.Z)}",
                L.F("from ({0}, {1}, {2})", Num(min.X), Num(min.Y), Num(min.Z))),
        };
        if (t.FormatVersion is { } format)
            rows.Add(new InfoRow(L.T("Format"), format, t.Seeds is null ? null
                : TessReader.StoresLaguerreWeights(format)
                    ? L.T("Seed weights stored as w (Neper 7)")
                    : L.T("Seed weights stored as radii √w (Neper 6 or older)")));
        if (t.ScaleIds is { Count: > 0 } scale) rows.Add(new InfoRow(L.T("Scales"), (scale[0].Length).ToString(CultureInfo.InvariantCulture)));
        var orientation = new List<InfoRow>
        {
            new(L.T("Descriptor"), t.OrientationDescriptor ?? L.T("None")),
            new(L.T("Crystal symmetry"), t.CrystalSymmetry ?? L.T("Not given")),
        };
        if (t.OrientationDescriptor is { } d && !Tessa.Crystallography.NeperOrientation.IsSupported(d))
            orientation.Add(new InfoRow(L.T("Colours"), L.T("Not available for this descriptor")));
        return [file, new InfoSection(L.T("Tessellation"), rows), new InfoSection(L.T("Orientations"), orientation)];
    }
}
