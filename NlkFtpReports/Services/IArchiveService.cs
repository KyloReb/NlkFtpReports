namespace NlkFtpReports.Services;

/// <summary>
/// Represents a single .rar file found in the watch directory.
/// Returned by <see cref="IArchiveService.ScanDirectoryAsync"/>.
/// </summary>
public record RarPackageInfo(
    string FileName,
    string FullPath,
    string RelativeDirectory,
    long FileSizeBytes,
    DateTime LastModified
);

/// <summary>
/// Represents a single entry (file) inside a .rar archive.
/// Returned by <see cref="IArchiveService.ListEntriesAsync"/>.
/// </summary>
public record RarEntryInfo(
    string Key,
    long Size,
    long CompressedSize,
    DateTime LastModified,
    bool IsTextFile
);

/// <summary>
/// Centralized service for scanning, listing, and reading .rar archives
/// using SharpCompress. No database — everything is on-demand.
/// </summary>
public interface IArchiveService
{
    /// <summary>
    /// Scans the configured watch directory for all .rar files
    /// and returns basic metadata (filename, path, size, date).
    /// </summary>
    Task<List<RarPackageInfo>> ScanDirectoryAsync(string directoryPath);

    /// <summary>
    /// Opens the specified .rar file and lists all entries inside it.
    /// Returns null if the password is incorrect or the archive is corrupt.
    /// Password is read from NLK_ARCHIVE_PASSWORD environment variable.
    /// </summary>
    Task<List<RarEntryInfo>?> ListEntriesAsync(string filePath);

    /// <summary>
    /// Opens the specified .rar file, locates the entry matching <paramref name="entryKey"/>,
    /// and streams its decompressed content into a string.
    /// Returns null if the entry is not found or cannot be read.
    /// Password is read from NLK_ARCHIVE_PASSWORD environment variable.
    /// </summary>
    Task<string?> ReadTextEntryAsync(string filePath, string entryKey);

    /// <summary>
    /// Extracts all text entries whose file name matches one of the supplied
    /// wildcard masks in a single pass, returning them keyed by entry path.
    /// Used by ticket verification to avoid spawning one UnRAR process per entry.
    /// </summary>
    Task<Dictionary<string, string>?> ReadMatchingTextEntriesAsync(
        string filePath, IEnumerable<string> nameMasks);
}
