using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.JSInterop;
using Microsoft.Extensions.Options;
using NlkFtpReports.Services;
using NlkFtpReports.Models;

namespace NlkFtpReports.Components.Pages;

public partial class Dashboard : IDisposable
{
    // ── Dependencies ──
    [Inject] private IArchiveService ArchiveService { get; set; } = null!;
    [Inject] private IOptions<NlkFtpSettings> Settings { get; set; } = null!;
    [Inject] private ILogger<Dashboard> Logger { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private ArchiveWatcherService ArchiveWatcher { get; set; } = null!;
    [Inject] private NavigationManager Nav { get; set; } = null!;
    [Inject] private TicketService Tickets { get; set; } = null!;

    // ── Package list state ──
    private List<RarPackageInfo> _packages = new();
    private List<RarPackageInfo> _filteredPackages = new();
    private RarPackageInfo? _selectedPackage;
    private bool _isScanning;
    private string _filterText = "";
    private DateTime? _dateFrom;
    private DateTime? _dateTo;
    private string? _dateRangeError;
    private readonly HashSet<string> _expandedFolders = new();

    // ── Archive contents state ──
    private List<RarEntryInfo>? _expandedEntries;
    private List<RarEntryInfo>? _filteredEntries;
    private bool _isLoadingEntries;
    private string _entryFilterText = "";
    private readonly HashSet<string> _expandedEntryFolders = new();

    // ── Tab / split-view state ──
    private readonly List<OpenTab> _openTabs = new();
    private int _activeTabIndex;
    private int _activeTabIndexRight = -1;
    private bool _splitView;
    private int _renderTick;
    private CancellationTokenSource? _loadRenderTimer;

    // ── UI state ──
    private string? _errorMessage;
    private string _errorType = "info";
    private string? _statusText;
    private bool _sidebarCollapsed;
    private bool _contentsCollapsed;
    private double _zoomLevel = 0.7;
    private bool _zoomManuallySet;
    private bool _wrapText;
    private const int MaxTabs = 20;
    private bool _showTabMenu;

    // ── Ticket feature ──
    private bool _ticketDialogOpen;
    private bool _pendingDeepLink;
    private string? _deepLinkLine;
    private int? _evidenceLine;

    // ── Toast state ──
    private readonly List<ToastMessage> _toasts = new();
    private int _toastCounter;
    private readonly object _toastsLock = new();

    // ── Computed properties ──
    private OpenTab? ActiveTab => _openTabs.Count > 0 && _activeTabIndex >= 0 && _activeTabIndex < _openTabs.Count
        ? _openTabs[_activeTabIndex] : null;

    private OpenTab? ActiveTabRight => _splitView && _openTabs.Count > 0 && _activeTabIndexRight >= 0 && _activeTabIndexRight < _openTabs.Count
        ? _openTabs[_activeTabIndexRight] : null;

    // ── Lifecycle ──
    protected override async Task OnInitializedAsync()
    {
        ArchiveWatcher.OnNewArchiveArrived += OnNewArchiveDetected;
        await RefreshPackages();
        await TryOpenEvidenceLinkAsync();
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (!_pendingDeepLink || string.IsNullOrEmpty(_deepLinkLine)) return;
        _pendingDeepLink = false;
        var line = _deepLinkLine;
        _deepLinkLine = null;
        try { await JS.InvokeVoidAsync("fmcFind.goToEvidenceLine", int.Parse(line), 0); }
        catch (Exception ex) { Logger.LogWarning(ex, "Evidence deep-link goToEvidenceLine failed"); }
    }

    /// <summary>
    /// Opens the exact archive/entry/line linked from the ticket review page.
    /// </summary>
    private async Task TryOpenEvidenceLinkAsync()
    {
        var query = QueryHelpers.ParseQuery(new Uri(Nav.Uri).Query);
        if (!query.TryGetValue("archive", out var archiveValue) ||
            !query.TryGetValue("entry", out var entryValue))
            return;

        var pkg = _packages.FirstOrDefault(p =>
            string.Equals(p.FullPath, archiveValue.ToString(), StringComparison.OrdinalIgnoreCase));
        if (pkg == null)
        {
            ShowToast("The archive referenced by this ticket is no longer available", "warning");
            return;
        }

        await SelectPackage(pkg);
        var requestedKey = entryValue.ToString();
        var entry = _expandedEntries?.FirstOrDefault(e =>
            string.Equals(e.Key, requestedKey, StringComparison.OrdinalIgnoreCase));

        // The stored key comes from extracted files; listing keys can differ
        // slightly. Fall back to the file name before giving up.
        if (entry == null && !string.IsNullOrEmpty(requestedKey))
        {
            var fileName = Path.GetFileName(requestedKey.Replace('\\', '/'));
            entry = _expandedEntries?.FirstOrDefault(e =>
                string.Equals(Path.GetFileName(e.Key.Replace('\\', '/')),
                    fileName, StringComparison.OrdinalIgnoreCase));
        }

        if (entry == null)
        {
            ShowToast("Evidence file not found in this archive — showing the date's default report instead", "warning");
            return;
        }

        await SelectEntry(entry);

        if (query.TryGetValue("line", out var lineValue) &&
            int.TryParse(lineValue.ToString(), out var line) && line > 0)
        {
            _pendingDeepLink = true;
            _deepLinkLine = line.ToString();
            _evidenceLine = line;
            StateHasChanged();
        }
    }

    private void OpenTicketDialog()
    {
        _ticketDialogOpen = true;
        StateHasChanged();
    }

    private void CloseTicketDialog()
    {
        _ticketDialogOpen = false;
        StateHasChanged();
    }

    private async Task OnTicketsSubmittedAsync()
    {
        try
        {
            var processed = await Tickets.ProcessPendingAsync();
            ShowToast(processed > 0
                ? $"Verified {processed} ticket(s)."
                : "No tickets needed verification.", "success");
        }
        catch (Exception ex)
        {
            ShowToast($"Verification failed: {ex.Message}", "error");
        }
    }

    public void Dispose()
    {
        ArchiveWatcher.OnNewArchiveArrived -= OnNewArchiveDetected;
        if (_loadRenderTimer != null)
        {
            _loadRenderTimer.Cancel();
            _loadRenderTimer.Dispose();
            _loadRenderTimer = null;
        }
    }

    /// <summary>
    /// Coalesces the renders caused by background tab reads. The active tab
    /// renders immediately; other tab completions collapse into one render.
    /// </summary>
    private void RequestLoadRender(bool immediate = false)
    {
        if (_loadRenderTimer != null)
        {
            _loadRenderTimer.Cancel();
            _loadRenderTimer.Dispose();
            _loadRenderTimer = null;
        }
        if (immediate)
        {
            StateHasChanged();
            return;
        }

        var cts = new CancellationTokenSource();
        _loadRenderTimer = cts;
        _ = DelayedRenderAsync(cts);
    }

    private async Task DelayedRenderAsync(CancellationTokenSource cts)
    {
        try
        {
            await Task.Delay(120, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        if (!ReferenceEquals(_loadRenderTimer, cts)) return;
        _loadRenderTimer = null;
        await InvokeAsync(StateHasChanged);
    }

    private void OnNewArchiveDetected(string filePath)
    {
        _ = InvokeAsync(async () =>
        {
            ShowToast($"New archive: {Path.GetFileName(filePath)}", "success");
            await RefreshPackages();
        });
    }

    // ── Tree helpers ──
    private List<(TreeNode Node, int Depth)> FlattenTree(List<TreeNode> nodes, int depth)
    {
        var result = new List<(TreeNode, int)>();
        foreach (var node in nodes.OrderBy(n => !n.IsFolder)
            .ThenByDescending(n => n.Name.Contains("NLK_REPORTS_EMV", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(n => n.Name.Equals("TXT", StringComparison.OrdinalIgnoreCase))
            .ThenByDescending(n => StartsWithAny(n.Name, "DATR", "DREJ", "DUNR"))
            .ThenBy(n => n.Name))
        {
            result.Add((node, depth));
            if (node.IsFolder && _expandedEntryFolders.Contains(node.FullPath))
                result.AddRange(FlattenTree(node.Children, depth + 1));
        }
        return result;
    }

    private static bool StartsWithAny(string value, params string[] prefixes) =>
        prefixes.Any(p => value.StartsWith(p, StringComparison.OrdinalIgnoreCase));

    private List<TreeNode> BuildTree(List<RarEntryInfo> entries)
    {
        var root = new TreeNode { Name = "/", FullPath = "", IsFolder = true };
        foreach (var entry in entries)
        {
            var parts = entry.Key.Replace('\\', '/').Split('/');
            var current = root;
            for (int i = 0; i < parts.Length - 1; i++)
            {
                var child = current.Children.FirstOrDefault(c => c.IsFolder && c.Name == parts[i]);
                if (child == null)
                {
                    child = new TreeNode { Name = parts[i], FullPath = string.Join("/", parts.Take(i + 1)), IsFolder = true };
                    current.Children.Add(child);
                }
                current = child;
            }
            var fileName = parts.Last();
            if (!current.Children.Any(c => c.Name == fileName))
            {
                current.Children.Add(new TreeNode
                {
                    Name = fileName,
                    FullPath = entry.Key,
                    IsFolder = false,
                    Size = entry.Size,
                    IsTextFile = entry.IsTextFile,
                    LastModified = entry.LastModified
                });
            }
        }
        return root.Children.OrderBy(c => !c.IsFolder).ThenBy(c => c.Name).ToList();
    }

    // ── Package scanning ──
    private async Task RefreshPackages()
    {
        _isScanning = true;
        _selectedPackage = null;
        _expandedEntries = null;
        _openTabs.Clear();
        _activeTabIndex = 0;
        _activeTabIndexRight = -1;
        _errorMessage = null;
        _entryFilterText = "";
        StateHasChanged();

        try
        {
            // Scan Downloads for any .rar files that weren't picked up by the watcher
            await ArchiveWatcher.ScanMissedDownloadsAsync();

            var dir = Settings.Value.WatchDirectory;
            if (!Directory.Exists(dir))
            {
                _errorMessage = $"Watch directory not found: {dir}";
                _errorType = "error";
                Logger.LogError("Watch directory does not exist: {Path}", dir);
            }
            else
            {
                _packages = await ArchiveService.ScanDirectoryAsync(dir);
                if (_packages.Count == 0)
                {
                    _errorMessage = "Directory contains no .rar files";
                    _errorType = "warning";
                    Logger.LogWarning("No .rar files found in {Path}", dir);
                }
                else
                {
                    ShowToast($"Found {_packages.Count} archive{(_packages.Count != 1 ? "s" : "")}", "success");
                }
            }
        }
        catch (Exception ex)
        {
            _errorMessage = $"Scan failed: {ex.Message}";
            _errorType = "error";
            Logger.LogError(ex, "Failed to scan watch directory");
        }
        finally
        {
            _isScanning = false;
            FilterPackages();
        }
    }

    private void FilterPackages()
    {
        var hasText = !string.IsNullOrWhiteSpace(_filterText);
        var hasDate = _dateFrom.HasValue || _dateTo.HasValue;
        _dateRangeError = _dateFrom.HasValue && _dateTo.HasValue && _dateFrom > _dateTo
            ? "From date must be before To date"
            : null;

        if (_dateRangeError != null)
        {
            _filteredPackages = new List<RarPackageInfo>();
        }
        else
        {
            _filteredPackages = _packages.Where(p =>
            {
                if (hasText &&
                    p.FileName.IndexOf(_filterText, StringComparison.OrdinalIgnoreCase) < 0 &&
                    p.RelativeDirectory.IndexOf(_filterText, StringComparison.OrdinalIgnoreCase) < 0)
                    return false;

                if (!hasDate) return true;
                var date = GetSortDate(p).Date;
                if (_dateFrom.HasValue && date < _dateFrom.Value.Date) return false;
                if (_dateTo.HasValue && date > _dateTo.Value.Date) return false;
                return true;
            }).ToList();
        }
        StateHasChanged();
    }

    private void ClearDateFilter()
    {
        _dateFrom = null;
        _dateTo = null;
        FilterPackages();
    }

    private void FilterEntries()
    {
        if (_expandedEntries == null) return;

        if (!string.IsNullOrWhiteSpace(_entryFilterText))
        {
            var matches = _expandedEntries
                .Where(e => Path.GetFileName(e.Key)
                    .IndexOf(_entryFilterText, StringComparison.OrdinalIgnoreCase) >= 0)
                .ToList();
            _filteredEntries = matches;

            // Auto-expand parent folders of matching entries
            _expandedEntryFolders.Clear();
            foreach (var entry in matches)
            {
                var dir = Path.GetDirectoryName(entry.Key);
                while (dir != null)
                {
                    _expandedEntryFolders.Add(dir.Replace('\\', '/'));
                    var parent = Path.GetDirectoryName(dir);
                    if (parent == dir) break;
                    dir = parent;
                }
            }
        }
        else
        {
            _filteredEntries = _expandedEntries.ToList();
            _expandedEntryFolders.Clear();
        }
        StateHasChanged();
    }

    // ── Package selection ──
    private async Task SelectPackage(RarPackageInfo pkg)
    {
        if (_selectedPackage?.FullPath == pkg.FullPath)
        {
            _selectedPackage = null;
            _expandedEntries = null;
            _filteredEntries = null;
            _openTabs.Clear();
            _activeTabIndex = 0;
            _activeTabIndexRight = -1;
            _errorMessage = null;
            _entryFilterText = "";
            _isLoadingEntries = false;
            StateHasChanged();
            return;
        }

        _selectedPackage = pkg;
        _expandedEntries = null;
        _filteredEntries = null;
        _openTabs.Clear();
        _activeTabIndex = 0;
        _activeTabIndexRight = -1;
        _errorMessage = null;
        _entryFilterText = "";
        _isLoadingEntries = false;
        _statusText = null;
        StateHasChanged();

        await LoadArchiveEntries();
    }

    private async Task LoadArchiveEntries()
    {
        if (_selectedPackage == null) return;
        _isLoadingEntries = true;
        _statusText = $"Opening {_selectedPackage.FileName}...";
        StateHasChanged();

        try
        {
            _expandedEntries = await ArchiveService.ListEntriesAsync(_selectedPackage.FullPath);
            _filteredEntries = _expandedEntries;
            if (_expandedEntries == null)
            {
                _errorMessage = "Failed to open archive — incorrect password or corrupt file";
                _errorType = "error";
                _expandedEntries = new List<RarEntryInfo>();
                _filteredEntries = new List<RarEntryInfo>();
            }
            else
            {
                _statusText = $"{_expandedEntries.Count} entries";
                ShowToast($"Loaded {_expandedEntries.Count} entries", "info");
                AutoOpenKeyReports();
            }
        }
        catch (Exception ex)
        {
            _errorMessage = $"Error listing archive: {ex.Message}";
            _errorType = "error";
            Logger.LogError(ex, "Failed to list entries for {Path}", _selectedPackage.FullPath);
            _expandedEntries = new List<RarEntryInfo>();
            _filteredEntries = new List<RarEntryInfo>();
        }
        finally
        {
            _isLoadingEntries = false;
            StateHasChanged();
        }
    }

    private void AutoOpenKeyReports()
    {
        if (_expandedEntries == null) return;

        var patterns = Settings.Value.AutoOpenPatterns;
        var targets = new List<RarEntryInfo>();

        foreach (var pattern in patterns)
        {
            var candidates = _expandedEntries
                .Where(e => e.IsTextFile && AutoOpenPatternMatcher.Matches(e.Key, pattern))
                .ToList();

            foreach (var prefix in pattern.Prefixes)
            {
                var match = candidates
                    .Where(e => Path.GetFileName(e.Key).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e => e.Key)
                    .FirstOrDefault();
                if (match != null && !targets.Any(t => t.Key == match.Key))
                    targets.Add(match);
            }
        }

        // Limit auto-opened tabs to MaxTabs
        targets = targets.Take(MaxTabs).ToList();

        // 4. Fallback: any DATR/DREJ/DUNR anywhere if nothing found above
        if (targets.Count == 0)
        {
            foreach (var prefix in new[] { "DATR", "DREJ", "DUNR" })
            {
                var match = _expandedEntries
                    .Where(e => e.IsTextFile
                        && Path.GetFileName(e.Key).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(e => e.Key)
                    .FirstOrDefault();
                if (match != null) targets.Add(match);
            }
        }

        foreach (var target in targets)
        {
            var tab = new OpenTab
            {
                Key = target.Key,
                FileName = Path.GetFileName(target.Key),
                IsTextFile = true,
                IsLoading = true
            };
            _openTabs.Add(tab);
        }

        // Load content for each tab in background
        foreach (var tab in _openTabs.ToList())
        {
            _ = LoadTabContentAsync(tab);
        }

        if (_openTabs.Count > 0)
        {
            _activeTabIndex = 0;
            ApplyAutoZoom();
        }
    }

    private async Task LoadTabContentAsync(OpenTab tab)
    {
        if (_selectedPackage == null)
        {
            Logger.LogWarning("LoadTabContentAsync skipped — no package selected");
            tab.IsLoading = false;
            return;
        }
        try
        {
            tab.Content = await ArchiveService.ReadTextEntryAsync(
                _selectedPackage.FullPath, tab.Key);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Failed to load tab content: {Key}", tab.Key);
        }
        finally
        {
            tab.IsLoading = false;
            _renderTick++;
            RequestLoadRender(immediate: ReferenceEquals(tab, ActiveTab));
        }
    }

    // ── Entry selection ──
    private async Task SelectEntry(RarEntryInfo entry, bool rightPanel = false)
    {
        if (!entry.IsTextFile)
        {
            ShowToast("Cannot preview binary files", "warning");
            return;
        }

        var existing = _openTabs.FindIndex(t => t.Key == entry.Key);
        OpenTab tab;

        if (existing >= 0)
        {
            tab = _openTabs[existing];
            if (rightPanel && _splitView) { _activeTabIndexRight = existing; StateHasChanged(); return; }
            _activeTabIndex = existing;
            if (tab.Content != null) { StateHasChanged(); return; }
        }
        else
        {
            // Enforce max tabs — close oldest non-active tab if at limit
            if (_openTabs.Count >= MaxTabs)
            {
                var toRemove = _openTabs
                    .Select((t, i) => i)
                    .FirstOrDefault(i => i != _activeTabIndex && i != _activeTabIndexRight);
                if (toRemove > 0) CloseTab(toRemove);
                else ShowToast("Maximum tabs reached", "warning");
            }

            tab = new OpenTab
            {
                Key = entry.Key,
                FileName = Path.GetFileName(entry.Key),
                IsTextFile = entry.IsTextFile,
                IsLoading = true
            };
            _openTabs.Add(tab);
            existing = _openTabs.Count - 1;
            if (rightPanel && _splitView) _activeTabIndexRight = existing; else _activeTabIndex = existing;
            StateHasChanged();

            try
            {
                tab.Content = await ArchiveService.ReadTextEntryAsync(
                    _selectedPackage!.FullPath, entry.Key);
                if (tab.Content == null)
                    ShowToast("Could not read file content", "warning");
                _statusText = null;
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "Failed to read entry '{Key}' from {Path}", entry.Key, _selectedPackage?.FullPath);
                ShowToast($"Read error: {ex.Message}", "error");
            }
            finally
            {
                tab.IsLoading = false;
                ApplyAutoZoom();
                RequestLoadRender(immediate: true);
            }
        }
    }

    private async Task SelectEntryByNode(TreeNode node, bool rightPanel = false)
    {
        if (node.IsFolder) return;
        var entry = _filteredEntries?.FirstOrDefault(e => e.Key == node.FullPath);
        if (entry != null) await SelectEntry(entry, rightPanel);
    }

    private async Task OnFileDragStart(TreeNode node)
    {
        if (node.IsFolder) return;
        try
        {
            await JS.InvokeVoidAsync("fmcFind.startDrag", node.FullPath, node.Name);
        }
        catch { }
    }

    // ── Tab management ──
    private void SwitchTab(int index)
    {
        if (index < 0 || index >= _openTabs.Count) return;
        _activeTabIndex = index;
        _renderTick++;
        StateHasChanged();
    }

    private void CloseTab(int index)
    {
        var wasLeft = _activeTabIndex == index;
        var wasRight = _activeTabIndexRight == index;

        _openTabs.RemoveAt(index);

        if (_openTabs.Count == 0)
        {
            _activeTabIndex = 0;
            _activeTabIndexRight = -1;
            _renderTick++;
            StateHasChanged();
            return;
        }

        if (wasRight)
            _activeTabIndexRight = -1;
        else if (_activeTabIndexRight > index)
            _activeTabIndexRight--;
        else if (_activeTabIndexRight >= _openTabs.Count)
            _activeTabIndexRight = _openTabs.Count - 1;

        if (_activeTabIndex >= _openTabs.Count)
            _activeTabIndex = _openTabs.Count - 1;

        _renderTick++;
        StateHasChanged();
    }

    private void CloseTabByKey(string key)
    {
        var idx = _openTabs.FindIndex(t => t.Key == key);
        if (idx >= 0) CloseTab(idx);
    }

    private void CloseAllTabs()
    {
        _openTabs.Clear();
        _activeTabIndex = 0;
        _activeTabIndexRight = -1;
        _renderTick++;
        StateHasChanged();
    }

    private int _dragSourceIndex;

    private void OnDragStart(int index)
    {
        _dragSourceIndex = index;
    }

    private void OnDrop(int targetIndex)
    {
        if (_dragSourceIndex < 0 || _dragSourceIndex >= _openTabs.Count || targetIndex < 0 || targetIndex >= _openTabs.Count)
            return;
        if (_dragSourceIndex == targetIndex) return;

        var item = _openTabs[_dragSourceIndex];
        _openTabs.RemoveAt(_dragSourceIndex);

        var insertAt = targetIndex > _dragSourceIndex ? targetIndex - 1 : targetIndex;
        _openTabs.Insert(insertAt, item);

        // Adjust active indices
        if (_activeTabIndex == _dragSourceIndex) _activeTabIndex = insertAt;
        else if (_activeTabIndex > _dragSourceIndex && _activeTabIndex <= targetIndex) _activeTabIndex--;
        else if (_activeTabIndex < _dragSourceIndex && _activeTabIndex >= targetIndex) _activeTabIndex++;

        if (_activeTabIndexRight == _dragSourceIndex) _activeTabIndexRight = insertAt;
        else if (_activeTabIndexRight > _dragSourceIndex && _activeTabIndexRight <= targetIndex) _activeTabIndexRight--;
        else if (_activeTabIndexRight < _dragSourceIndex && _activeTabIndexRight >= targetIndex) _activeTabIndexRight++;

        _renderTick++;
        StateHasChanged();
    }

    private void SelectRightTab(int index)
    {
        if (index >= 0 && index < _openTabs.Count)
        {
            _activeTabIndexRight = index;
            StateHasChanged();
        }
    }

    private void SelectLeftTab(int index)
    {
        if (index >= 0 && index < _openTabs.Count)
        {
            _activeTabIndex = index;
            _renderTick++;
            StateHasChanged();
        }
    }

    private void ToggleSplitView()
    {
        _showTabMenu = false;
        _splitView = !_splitView;
        if (!_splitView) _activeTabIndexRight = -1;
        else if (_openTabs.Count > 1 && _activeTabIndexRight < 0)
            _activeTabIndexRight = _activeTabIndex == 0 ? 1 : 0;
        _zoomManuallySet = false;
        ApplyAutoZoom();
        StateHasChanged();
    }

    private void ToggleTabMenu()
    {
        _showTabMenu = !_showTabMenu;
        StateHasChanged();
    }

    // ── Panel toggles ──
    private void ToggleSidebar()
    {
        _sidebarCollapsed = !_sidebarCollapsed;
        StateHasChanged();
    }

    private void ToggleContents()
    {
        _contentsCollapsed = !_contentsCollapsed;
        StateHasChanged();
    }

    // ── Folder toggles ──
    private void ToggleFolder(string folderKey)
    {
        if (!_expandedFolders.Remove(folderKey)) _expandedFolders.Add(folderKey);
        StateHasChanged();
    }

    private void ToggleEntryFolder(string folderName)
    {
        if (!_expandedEntryFolders.Remove(folderName)) _expandedEntryFolders.Add(folderName);
        StateHasChanged();
    }

    // ── Zoom / wrap ──
    private void ApplyAutoZoom()
    {
        if (_zoomManuallySet) return;
        int panelsOpen = (_sidebarCollapsed ? 0 : 1) + (_contentsCollapsed ? 0 : 1);
        if (_splitView)
            _zoomLevel = panelsOpen switch { 0 => 0.5, 1 => 0.5, _ => 0.4 };
        else
            _zoomLevel = 0.7;
    }

    private void ZoomIn() { _zoomLevel = Math.Min(3.0, _zoomLevel + 0.1); _zoomManuallySet = true; StateHasChanged(); }
    private void ZoomOut() { _zoomLevel = Math.Max(0.3, _zoomLevel - 0.1); _zoomManuallySet = true; StateHasChanged(); }
    private void ZoomReset() { _zoomLevel = _splitView ? 1.0 : 0.7; _zoomManuallySet = true; StateHasChanged(); }
    private void ToggleWrap() { _wrapText = !_wrapText; StateHasChanged(); }

    // ── Toast ──
    private void ShowToast(string message, string type = "info")
    {
        var id = ++_toastCounter;
        lock (_toastsLock) { _toasts.Add(new ToastMessage { Id = id, Message = message, Type = type }); }
        StateHasChanged();
        _ = Task.Run(async () =>
        {
            await Task.Delay(4000);
            lock (_toastsLock)
            {
                var toast = _toasts.FirstOrDefault(t => t.Id == id);
                if (toast != null) toast.IsLeaving = true;
            }
            await InvokeAsync(StateHasChanged);
            await Task.Delay(300);
            lock (_toastsLock) { _toasts.RemoveAll(t => t.Id == id); }
            await InvokeAsync(StateHasChanged);
        });
    }

    // ── Helpers ──
    private static string FormatSize(long bytes) => bytes switch
    {
        < 1024 => $"{bytes} B",
        < 1024 * 1024 => $"{bytes / 1024.0:F1} KB",
        _ => $"{bytes / (1024.0 * 1024):F1} MB"
    };

    private static DateTime GetSortDate(RarPackageInfo pkg) =>
        ArchiveDateParser.TryParseFileNameDate(pkg.FileName, out var parsed)
            ? parsed
            : pkg.LastModified;

    // ── Nested types ──
    private class ToastMessage
    {
        public int Id { get; set; }
        public string Message { get; set; } = "";
        public string Type { get; set; } = "info";
        public bool IsLeaving { get; set; }
    }

    private class TreeNode
    {
        public string Name { get; set; } = "";
        public string FullPath { get; set; } = "";
        public bool IsFolder { get; set; }
        public long Size { get; set; }
        public bool IsTextFile { get; set; }
        public DateTime LastModified { get; set; }
        public List<TreeNode> Children { get; set; } = new();
    }
}
