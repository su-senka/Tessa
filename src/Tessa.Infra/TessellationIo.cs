using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Tessa.Infra;

// Mirrors tessellation_io.py: pure .tess file-format utilities that do not
// depend on any tessellation backend being installed.
public static class TessellationIo
{
    // Read and copy the first 100 lines of a .tess file, extracting format
    // version and cell count via the same state machine as the Python source.
    public static TessellationHeader ReadHeader(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($".tess file not found: {path}");

        string? formatVersion = null;
        string? generalFormat = null;
        int? cellCount = null;
        bool awaitingFormatVersion = false;
        bool awaitingCellCount = false;

        // UTF-8 with replacement (mirrors Python's errors="replace")
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

        try
        {
            using var reader = new StreamReader(path, encoding);
            int lineIndex = 0;
            string? line;

            while ((line = reader.ReadLine()) is not null)
            {
                if (lineIndex >= 100) break;
                lineIndex++;

                var stripped = line.Trim();
                if (stripped.Length == 0) continue;

                // ***tess sentinel
                if (formatVersion is null && stripped.StartsWith("***tess", StringComparison.Ordinal))
                {
                    formatVersion = "tess";
                    continue;
                }

                // **format block → next bare number is the version
                if (stripped.StartsWith("**format", StringComparison.Ordinal))
                {
                    generalFormat = "neper";
                    awaitingFormatVersion = true;
                    continue;
                }

                if (awaitingFormatVersion && Regex.IsMatch(stripped, @"^\d+(?:\.\d+)?$"))
                {
                    formatVersion = stripped;
                    awaitingFormatVersion = false;
                    continue;
                }

                // **cell block → next bare integer is the count
                if (stripped.StartsWith("**cell", StringComparison.Ordinal))
                {
                    awaitingCellCount = true;
                    continue;
                }

                if (awaitingCellCount && Regex.IsMatch(stripped, @"^\d+$"))
                {
                    cellCount = int.Parse(stripped, CultureInfo.InvariantCulture);
                    awaitingCellCount = false;
                    continue;
                }
            }
        }
        catch (IOException ex)
        {
            throw new TessellationParseException($"Cannot read .tess file {path}: {ex.Message}", ex);
        }

        if (formatVersion is null && cellCount is null)
            throw new TessellationParseException(
                $"File does not appear to be a valid .tess file: {path}");

        return new TessellationHeader(formatVersion, generalFormat, cellCount);
    }

    public static TessellationHeader AssertValid(string path, int minCells = 1)
    {
        var header = ReadHeader(path);
        if (header.CellCount is int count && count < minCells)
            throw new TessellationParseException(
                $".tess file {path} reports {count} cells, expected >= {minCells}");
        return header;
    }

    public static string CopyArtifact(string sourcePath, string destPath)
    {
        if (!File.Exists(sourcePath))
            throw new FileNotFoundException($"Source .tess file not found: {sourcePath}");

        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        File.Copy(sourcePath, destPath, overwrite: true);
        return Path.GetFullPath(destPath);
    }
}
