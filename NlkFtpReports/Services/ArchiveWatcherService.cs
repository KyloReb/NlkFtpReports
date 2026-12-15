using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace NlkFtpReports.Services;

public class ArchiveWatcherService : IDisposable
{
    private readonly ILogger<ArchiveWatcherService> _logger;
    private readonly string _watchDir;
    private readonly string _downloadsPath;
    private readonly string _backupDir;
    private FileSystemWatcher? _downloadsWatcher;
    private FileSystemWatcher? _watchDirWatcher;
    private readonly HashSet<string> _recentlyProcessed = new();
    private static readonly TimeSpan DedupWindow = TimeSpan.FromSeconds(10);
    private static readonly Regex NamePattern = new(
        @"NLK_Reports_(\d{2})-(\d{2})-(\d{4})\.(rar|zip)$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly object _lock = new();

    public event Action<string>? OnNewArchiveArrived;

    public ArchiveWatcherService(IOptions<NlkFtpSettings> settings, ILogger<ArchiveWatcherService> logger)
    {
        _watchDir = settings.Value.WatchDirectory;
        _downloadsPath = string.IsNullOrWhiteSpace(settings.Value.DownloadsDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads")
            : settings.Value.DownloadsDirectory;

        var backup = string.IsNullOrWhiteSpace(settings.Value.BackupDirectory)
            ? "Backups"
            : settings.Value.BackupDirectory;
        _backupDir = Path.IsPathRooted(backup)
            ? backup
            : Path.Combine(AppContext.BaseDirectory, backup);
        _logger = logger;
    }

    private static bool IsArchive(string path)
    {
        var ext = Path.GetExtension(path);
        return ext.Equals(".rar", StringComparison.OrdinalIgnoreCase) ||
               ext.Equals(".zip", StringComparison.OrdinalIgnoreCase);
    }

    private string GetYearDir(string fileName)
    {
        var match = NamePattern.Match(fileName);
        if (match.Success)
        {
            var year = match.Groups[3].Value;
            var parent = Path.GetDirectoryName(_watchDir)!;
            return Path.Combine(parent, $"NLK Reports {year}");
        }
        return _watchDir;
    }

    public void Start()
    {
        try
        {
            Directory.CreateDirectory(_backupDir);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Could not create backup directory: {Path}", _backupDir);
        }

        if (!Directory.Exists(_watchDir))
        {
            _logger.LogWarning("Watch directory does not exist, watcher not started: {Path}", _watchDir);
            return;
        }

        _ = ScanMissedDownloadsAsync();

        _downloadsWatcher = new FileSystemWatcher(_downloadsPath, "NLK_Reports_*") { EnableRaisingEvents = true };
        _downloadsWatcher.Created += OnDownloadsFileCreated;

        _watchDirWatcher = new FileSystemWatcher(_watchDir, "*.rar") { IncludeSubdirectories = true, EnableRaisingEvents = true };
        _watchDirWatcher.Created += OnWatchDirFileCreated;

        _logger.LogInformation("ArchiveWatcher started – Downloads: {Dl}, WatchDir: {Wd}, Backups: {Bk}",
            _downloadsPath, _watchDir, _backupDir);
    }

    private void CopyToBackup(string sourcePath, string name)
    {
        var target = Path.Combine(_backupDir, name);
        if (File.Exists(target)) return;
        File.Copy(sourcePath, target, overwrite: false);
        _logger.LogInformation("Backup copy: {Name} → {Path}", name, target);
    }

    public async Task ScanMissedDownloadsAsync()
    {
        if (!Directory.Exists(_downloadsPath)) return;

        // Build set of existing files across all year folders and the backup folder.
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parentDir = Path.GetDirectoryName(_watchDir);
        if (parentDir != null)
        {
            foreach (var yearDir in Directory.EnumerateDirectories(parentDir, "NLK Reports *"))
            {
                foreach (var f in Directory.EnumerateFiles(yearDir, "NLK_Reports_*", SearchOption.AllDirectories))
                    if (IsArchive(f)) existing.Add(Path.GetFileName(f));
            }
        }
        if (Directory.Exists(_backupDir))
        {
            foreach (var f in Directory.EnumerateFiles(_backupDir, "NLK_Reports_*"))
                if (IsArchive(f)) existing.Add(Path.GetFileName(f));
        }

        foreach (var file in Directory.EnumerateFiles(_downloadsPath, "NLK_Reports_*"))
        {
            var name = Path.GetFileName(file);
            if (!IsArchive(file) || existing.Contains(name)) continue;

            var match = NamePattern.Match(name);
            if (!match.Success) continue;

            try
            {
                await WaitForFileReadyAsync(file);
                CopyToBackup(file, name);

                // Only RAR is copied into the browsable year folders; ZIP is
                // backed up and listed directly from the backup folder.
                if (match.Groups[4].Value.Equals("rar", StringComparison.OrdinalIgnoreCase))
                {
                    var folderName = $"{match.Groups[1].Value}{match.Groups[3].Value}";
                    var yearDir = GetYearDir(name);
                    Directory.CreateDirectory(yearDir);
                    var targetDir = Directory.CreateDirectory(Path.Combine(yearDir, folderName)).FullName;
                    var targetPath = Path.Combine(targetDir, name);

                    if (!File.Exists(targetPath))
                    {
                        File.Copy(file, targetPath);
                        _logger.LogInformation("Startup scan – copied: {Name} → {Folder}", name, folderName);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Startup scan – could not copy {Name}", name);
            }
        }
    }

    private async void OnDownloadsFileCreated(object sender, FileSystemEventArgs e)
    {
        var name = e.Name;
        if (string.IsNullOrEmpty(name) || !IsArchive(e.FullPath)) return;
        var match = NamePattern.Match(name);
        if (!match.Success) return;

        try
        {
            await WaitForFileReadyAsync(e.FullPath);

            CopyToBackup(e.FullPath, name);

            // ZIP is a backup-and-browse file only; the dashboard still
            // expects RAR archives it can list with UnRAR.exe.
            if (!match.Groups[4].Value.Equals("rar", StringComparison.OrdinalIgnoreCase)) return;

            var folderName = $"{match.Groups[1].Value}{match.Groups[3].Value}";
            var yearDir = GetYearDir(name);
            Directory.CreateDirectory(yearDir);
            var targetDir = Directory.CreateDirectory(Path.Combine(yearDir, folderName)).FullName;
            var targetPath = Path.Combine(targetDir, name);

            File.Copy(e.FullPath, targetPath, overwrite: false);

            lock (_lock) _recentlyProcessed.Add(targetPath);
            _ = Task.Delay(DedupWindow).ContinueWith(_ => { lock (_lock) _recentlyProcessed.Remove(targetPath); });

            _logger.LogInformation("Copied: {Name} → {Folder}", name, folderName);
            OnNewArchiveArrived?.Invoke(targetPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process download: {Path}", e.FullPath);
        }
    }

    private async void OnWatchDirFileCreated(object sender, FileSystemEventArgs e)
    {
        lock (_lock)
        {
            if (_recentlyProcessed.Contains(e.FullPath)) return;
        }

        try
        {
            await WaitForFileReadyAsync(e.FullPath);
            OnNewArchiveArrived?.Invoke(e.FullPath);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to process watch dir file: {Path}", e.FullPath);
        }
    }

    private static async Task WaitForFileReadyAsync(string path)
    {
        for (int i = 0; i < 20; i++)
        {
            try
            {
                using var fs = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                return;
            }
            catch (IOException)
            {
                await Task.Delay(500);
            }
        }
    }

    public void Dispose()
    {
        _downloadsWatcher?.Dispose();
        _watchDirWatcher?.Dispose();
    }
}
