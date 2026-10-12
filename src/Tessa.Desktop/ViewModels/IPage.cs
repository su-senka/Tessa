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
public sealed record InfoRow(string Label, string Value, string? Detail = null);

public sealed record InfoSection(string Title, IReadOnlyList<InfoRow> Rows);
