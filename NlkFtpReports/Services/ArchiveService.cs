using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using Microsoft.Extensions.Options;

namespace NlkFtpReports.Services;

public class ArchiveService : IArchiveService
{
    private const int MaxCachedEntries = 200;

    private readonly ILogger<ArchiveService> _logger;
    private readonly string _unrarPath;
    private readonly string _backupDir;
    private readonly object _cacheLock = new();
    private readonly Dictionary<(string Archive, string Entry), string> _textCache = new();
    private readonly Queue<(string Archive, string Entry)> _textOrder = new();
    private readonly Dictionary<string, (DateTime Stamp, RarEntryInfo[] Entries)> _listingCache = new();
    private string? _password;

    public ArchiveService(ILogger<ArchiveService> logger, IOptions<NlkFtpSettings> settings)
    {
        _logger = logger;
        _unrarPath = settings.Value.UnrarPath;
        var backup = string.IsNullOrWhiteSpace(settings.Value.BackupDirectory)
            ? "Backups"
            : settings.Value.BackupDirectory;
        _backupDir = Path.IsPathRooted(backup)
            ? backup
            : Path.Combine(AppContext.BaseDirectory, backup);
    }

    private string GetPassword()
    {
        if (_password != null) return _password;

        var pw = Environment.GetEnvironmentVariable("NLK_ARCHIVE_PASSWORD");
        if (string.IsNullOrEmpty(pw))
        {
            pw = "nlk01";
            _logger.LogWarning("NLK_ARCHIVE_PASSWORD not set, using default password");
        }
        _password = pw;
        return pw;
    }

    private static DateTime GetStamp(string path)
    {
        try { return File.GetLastWriteTimeUtc(path); }
        catch { return DateTime.MinValue; }
    }

    private void CacheText((string Archive, string Entry) key, string text)
    {
        lock (_cacheLock)
        {
            if (_textCache.ContainsKey(key)) return;
            if (_textCache.Count >= MaxCachedEntries && _textOrder.Count > 0)
                _textCache.Remove(_textOrder.Dequeue());
            _textCache[key] = text;
            _textOrder.Enqueue(key);
        }
    }
    public Task<List<RarPackageInfo>> ScanDirectoryAsync(string directoryPath)
    {
        var results = new List<RarPackageInfo>();

        // Scan the configured directory
        if (Directory.Exists(directoryPath))
            ScanFolder(directoryPath, results);

        // Also scan sibling year-folders: "NLK Reports 2027", "NLK Reports 2028", etc.
        var parentDir = Path.GetDirectoryName(directoryPath);
        var thisName = Path.GetFileName(directoryPath);
        if (parentDir != null && !string.IsNullOrEmpty(thisName))
        {
            foreach (var dir in Directory.EnumerateDirectories(parentDir, "NLK Reports *"))
            {
                if (!string.Equals(dir, directoryPath, StringComparison.OrdinalIgnoreCase))
                    ScanFolder(dir, results);
            }
        }

        // Backup copies are scanned last so dedupe keeps the primary copy.
        if (!string.Equals(_backupDir, directoryPath, StringComparison.OrdinalIgnoreCase) &&
            Directory.Exists(_backupDir))
            ScanFolder(_backupDir, results);

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var unique = results.Where(r => seen.Add(r.FileName)).ToList();

        return Task.FromResult(unique
            .OrderByDescending(r => ParseFileDate(r.FileName, r.LastModified))
            .ToList());
    }

    private void ScanFolder(string folderPath, List<RarPackageInfo> results)
    {
        foreach (var pattern in new[] { "*.rar", "*.zip" })
        {
            foreach (var file in Directory.EnumerateFiles(folderPath, pattern, SearchOption.AllDirectories))
            {
                var info = new FileInfo(file);
                var relDir = Path.GetRelativePath(folderPath, Path.GetDirectoryName(file)!);
                results.Add(new RarPackageInfo(
                    info.Name, info.FullName,
                    relDir == "." ? "" : relDir,
                    info.Length, info.LastWriteTimeUtc));
            }
        }
    }

    private static bool IsZip(string filePath) =>
        Path.GetExtension(filePath).Equals(".zip", StringComparison.OrdinalIgnoreCase);

    private static DateTime ParseFileDate(string fileName, DateTime fallback)
    {
        var match = System.Text.RegularExpressions.Regex.Match(fileName, @"(\d{2})-(\d{2})-(\d{4})");
        if (match.Success &&
            DateTime.TryParse($"{match.Groups[3].Value}-{match.Groups[1].Value}-{match.Groups[2].Value}", out var parsed))
            return parsed.ToUniversalTime();
        return fallback;
    }

    public async Task<List<RarEntryInfo>?> ListEntriesAsync(string filePath)
    {
        var stamp = GetStamp(filePath);
        lock (_cacheLock)
        {
            if (_listingCache.TryGetValue(filePath, out var cached) && cached.Stamp == stamp)
                return cached.Entries.ToList();
        }

        if (IsZip(filePath))
        {
            return await Task.Run(() =>
            {
                try
                {
                    var entries = new List<RarEntryInfo>();
                    using var zip = ZipFile.OpenRead(filePath);
                    foreach (var entry in zip.Entries)
                    {
                        var ext = Path.GetExtension(entry.FullName).ToLowerInvariant();
                        entries.Add(new RarEntryInfo(entry.FullName, entry.Length, 0,
                            entry.LastWriteTime.DateTime, ext == ".txt"));
                    }
                    lock (_cacheLock) _listingCache[filePath] = (stamp, entries.ToArray());
                    _logger.LogInformation("Zip listed {Count} entries from {File}",
                        entries.Count, Path.GetFileName(filePath));
                    return entries;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to list zip entries for archive: {Path}", filePath);
                    return null;
                }
            });
        }

        var password = GetPassword();
        return await Task.Run(() =>
        {
            try
            {
                var entries = new List<RarEntryInfo>();
                var psi = new ProcessStartInfo(_unrarPath, $"l -p{password} \"{filePath}\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    StandardOutputEncoding = Encoding.UTF8
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    _logger.LogError("Failed to start UnRAR.exe for {File}", filePath);
                    return null;
                }
                var output = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit();

                if (proc.ExitCode != 0)
                {
                    _logger.LogError("UnRAR.exe exited with code {Code} for {File}", proc.ExitCode, filePath);
                    return null;
                }

                var lines = output.Split('\n');
                var regex = new System.Text.RegularExpressions.Regex(
                    @"^\*\s+\.\.A\.\.\.\.\s+(\d+)\s+(\d{4}-\d{2}-\d{2})\s+(\d{2}:\d{2})\s+(.+)$");

                foreach (var line in lines)
                {
                    var m = regex.Match(line);
                    if (!m.Success) continue;
                    var size = long.Parse(m.Groups[1].Value);
                    var date = DateTime.Parse($"{m.Groups[2].Value} {m.Groups[3].Value}");
                    var name = m.Groups[4].Value.Trim();
                    var ext = Path.GetExtension(name)?.ToLowerInvariant();
                    entries.Add(new RarEntryInfo(name, size, 0, date, ext == ".txt"));
                }

                lock (_cacheLock)
                    _listingCache[filePath] = (stamp, entries.ToArray());

                _logger.LogInformation("UnRAR listed {Count} entries from {File}",
                    entries.Count, Path.GetFileName(filePath));
                return entries;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to list entries for archive: {Path}", filePath);
                return null;
            }
        });
    }

    public async Task<string?> ReadTextEntryAsync(string filePath, string entryKey)
    {
        var key = (Archive: filePath, Entry: entryKey);
        lock (_cacheLock)
        {
            if (_textCache.TryGetValue(key, out var cached)) return cached;
        }

        if (IsZip(filePath))
        {
            return await Task.Run(() =>
            {
                try
                {
                    using var zip = ZipFile.OpenRead(filePath);
                    var entry = zip.Entries.FirstOrDefault(e =>
                        string.Equals(e.FullName, entryKey, StringComparison.OrdinalIgnoreCase));
                    if (entry == null)
                    {
                        _logger.LogWarning("Zip entry '{Key}' not found in {File}", entryKey, Path.GetFileName(filePath));
                        return null;
                    }

                    using var stream = entry.Open();
                    using var reader = new StreamReader(stream, Encoding.UTF8,
                        detectEncodingFromByteOrderMarks: true);
                    var text = reader.ReadToEnd();
                    if (string.IsNullOrEmpty(text)) return null;
                    CacheText(key, text);
                    return text;
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Failed to read zip entry '{Key}' from archive: {Path}", entryKey, filePath);
                    return null;
                }
            });
        }

        var password = GetPassword();
        return await Task.Run(() =>
        {
            try
            {
                var psi = new ProcessStartInfo(_unrarPath, $"p -inul -p{password} \"{filePath}\" \"{entryKey}\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardOutput = true,
                    StandardOutputEncoding = Encoding.UTF8
                };

                using var proc = Process.Start(psi);
                if (proc == null)
                {
                    _logger.LogError("Failed to start UnRAR.exe for {File}", filePath);
                    return null;
                }
                var text = proc.StandardOutput.ReadToEnd();
                proc.WaitForExit();

                if (proc.ExitCode != 0 || string.IsNullOrEmpty(text))
                {
                    _logger.LogWarning("UnRAR returned empty for '{Key}' in {File}", entryKey, filePath);
                    return null;
                }
                CacheText(key, text);
                return text;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to read entry '{Key}' from archive: {Path}", entryKey, filePath);
                return null;
            }
        });
    }
}
