using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;

namespace NlkFtpReports.Services;

public class ArchiveWatcherService : IDisposable
{
    private readonly ILogger<ArchiveWatcherService> _logger;
    private readonly string _watchDir;
    private readonly string _downloadsPath;
    private FileSystemWatcher? _downloadsWatcher;
    private FileSystemWatcher? _watchDirWatcher;
    private readonly HashSet<string> _recentlyProcessed = new();
    private static readonly TimeSpan DedupWindow = TimeSpan.FromSeconds(10);
    private static readonly Regex NamePattern = new(
        @"NLK_Reports_(\d{2})-(\d{2})-(\d{4})\.rar$",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly object _lock = new();

    public event Action<string>? OnNewArchiveArrived;

    public ArchiveWatcherService(IOptions<NlkFtpSettings> settings, ILogger<ArchiveWatcherService> logger)
    {
        _watchDir = settings.Value.WatchDirectory;
        _downloadsPath = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) + "\\Downloads";
        _logger = logger;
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
        if (!Directory.Exists(_watchDir))
        {
            _logger.LogWarning("Watch directory does not exist, watcher not started: {Path}", _watchDir);
            return;
        }

        _ = ScanMissedDownloadsAsync();

        _downloadsWatcher = new FileSystemWatcher(_downloadsPath, "NLK_Reports_*.rar") { EnableRaisingEvents = true };
        _downloadsWatcher.Created += OnDownloadsFileCreated;

        _watchDirWatcher = new FileSystemWatcher(_watchDir, "*.rar") { IncludeSubdirectories = true, EnableRaisingEvents = true };
        _watchDirWatcher.Created += OnWatchDirFileCreated;

        _logger.LogInformation("ArchiveWatcher started – Downloads: {Dl}, WatchDir: {Wd}", _downloadsPath, _watchDir);
    }

    private async Task ScanMissedDownloadsAsync()
    {
        if (!Directory.Exists(_downloadsPath)) return;

        // Build set of existing files across all year folders for fast lookup
        var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var parentDir = Path.GetDirectoryName(_watchDir);
        if (parentDir != null)
        {
            foreach (var yearDir in Directory.EnumerateDirectories(parentDir, "NLK Reports *"))
            {
                foreach (var f in Directory.EnumerateFiles(yearDir, "NLK_Reports_*.rar", SearchOption.AllDirectories))
                    existing.Add(Path.GetFileName(f));
            }
        }

        foreach (var file in Directory.EnumerateFiles(_downloadsPath, "NLK_Reports_*.rar"))
        {
            var name = Path.GetFileName(file);
            if (existing.Contains(name)) continue;

            var match = NamePattern.Match(name);
            if (!match.Success) continue;

            try
            {
                await WaitForFileReadyAsync(file);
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
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Startup scan – could not copy {Name}", name);
            }
        }
    }

    private async void OnDownloadsFileCreated(object sender, FileSystemEventArgs e)
    {
        var name = e.Name;
        if (string.IsNullOrEmpty(name)) return;
        var match = NamePattern.Match(name);
        if (!match.Success) return;

        try
        {
            await WaitForFileReadyAsync(e.FullPath);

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
