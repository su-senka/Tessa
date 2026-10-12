namespace Tessa.Infra;

// Seam between Tessa.Runner and any tessellation backend (currently Neper;
// planned replacement with a C++/C# library means implementing this interface,
// not touching the runner).
public interface ITessellationProvider
{
    // Run the tessellation and return the path to the primary artifact.
    string Generate(
        string outputPrefix,
        int cells,
        string domain = "cube(1,1,1)",
        string[]? extraArgs = null,
        string? workingDirectory = null,
        double? timeoutSeconds = null);

    // Parse artifact header metadata (format and cell count).
    TessellationHeader ReadHeader(string artifactPath);

    // Validate artifact is present and meets min cell count.
    TessellationHeader AssertValid(string artifactPath, int minCells = 1);

    // Copy artifact to destination, creating parent dirs; returns dest path.
    string CopyArtifact(string sourcePath, string destPath);
}
