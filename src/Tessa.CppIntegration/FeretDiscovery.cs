namespace Tessa.CppIntegration;

public sealed record FeretDiscovery
{
    // Null when the binary was not found during discovery.
    public string? Feret { get; init; }
    public string? FeretTiny { get; init; }

    // C++ source tree (always set — computed from project root).
    public required string CppSrcDir { get; init; }
    public required string CmakeLists { get; init; }
    public required string FeretSource { get; init; }
    public required string FeretTinySource { get; init; }
    public required string FeretCommonHeader { get; init; }
}
