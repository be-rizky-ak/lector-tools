namespace LectorTools.Infrastructure.Export;

/// <summary>
/// Guards against overwriting the currently loaded source spreadsheet or CSV file during report export.
/// </summary>
public static class ExportPathGuard
{
    public static bool IsSameFilePath(string? sourceFilePath, string? destinationFilePath)
    {
        if (string.IsNullOrWhiteSpace(sourceFilePath) || string.IsNullOrWhiteSpace(destinationFilePath))
        {
            return false;
        }

        string normalizedSource = NormalizePath(sourceFilePath);
        string normalizedDest = NormalizePath(destinationFilePath);

        // Compare case-insensitively on all platforms as a conservative safety check for Windows paths
        return string.Equals(normalizedSource, normalizedDest, StringComparison.OrdinalIgnoreCase);
    }

    public static void EnsureNotOverwritingSource(string? sourceFilePath, string destinationFilePath)
    {
        if (IsSameFilePath(sourceFilePath, destinationFilePath))
        {
            throw new InvalidOperationException(
                "Cannot overwrite the currently loaded source file. Please choose a different destination filename.");
        }
    }

    private static string NormalizePath(string path)
    {
        string full = Path.GetFullPath(path.Trim());
        return full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }
}
