namespace Tessa.Desktop.ViewModels;

// A page shown in the content area. The toolbar shows its title and subtitle and the
// inspector shows its Inspector object (if any).
public interface IPage
{
    string Title { get; }
    string? Subtitle { get; }
    object? Inspector { get; }
}

// Label/value rows grouped under headings, used by inspectors.
// Long values (paths, ranges with words) go under their label instead of beside it.
public sealed record InfoRow(string Label, string Value, string? Detail = null)
{
    public bool Stacked => Value.Length > 24;
    public bool Beside => !Stacked;
}

// Collapsed: shown closed under a disclosure header (details people rarely need).
public sealed record InfoSection(string Title, IReadOnlyList<InfoRow> Rows, bool Collapsed = false)
{
    public bool Expanded => !Collapsed;
}
