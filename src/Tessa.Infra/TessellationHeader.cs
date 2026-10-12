namespace Tessa.Infra;

public sealed record TessellationHeader(
    string? FormatVersion,
    string? GeneralFormat,
    int? CellCount);
