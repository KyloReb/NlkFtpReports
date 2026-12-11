using NlkFtpReports.Models;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace NlkFtpReports.Services;

/// <summary>
/// Shared find logic used by ViewerPanel instances.
/// Owns all find state (match lines, regex, counts) and provides
/// methods to search across individual tabs or all open tabs.
/// UI concerns (scrolling, highlighting in the DOM) stay in ViewerPanel.
/// </summary>
public class FindService
{
    private readonly SearchService _search;
    private readonly ILogger<FindService> _logger;

    // Content strings are immutable, so a weak-keyed cache lets every caller
    // share one split per file without pinning old tab contents in memory.
    private static readonly ConditionalWeakTable<string, string[]> LineCache = new();

    public FindService(SearchService search, ILogger<FindService> logger)
    {
        _search = search;
        _logger = logger;
    }

    // ── State ──
    public string Text { get; set; } = "";
    public int Count { get; set; }
    public int Index { get; set; }
    public bool IsSearching { get; set; }
    public bool SearchAllTabs { get; set; } = true;
    public List<SearchResult> AllResults { get; } = new();
    public List<int> MatchLines { get; } = new();
    public HashSet<int> MatchSet { get; } = new();
    public Regex? Regex { get; set; }
    public int RenderVersion { get; set; }

    /// <summary>
    /// Returns the content split into lines, computing it once per content
    /// string and reusing it across searches and renders.
    /// </summary>
    public string[] LinesFor(string content) =>
        LineCache.GetValue(content, static c => c.Split('\n'));

    // ── Search ──

    /// <summary>
    /// Builds the regex used by the view panel find bar. Numeric input that
    /// uses separators (dashes, spaces, underscores) is read as one number:
    /// separators are dropped from the query and made optional in the pattern,
    /// so "5049-0491-0087-4378" matches both "5049049100874378" and the
    /// formatted form in the content. Ordinary text (including hyphenated
    /// words) and regex-mode patterns are left unchanged.
    /// </summary>
    private Regex BuildFindRegex()
    {
        const int maxDigits = 64;

        if (!_search.RegexMode && !string.IsNullOrEmpty(Text) &&
            Text.Any(ch => ch is '-' or '_' || char.IsWhiteSpace(ch)) &&
            Text.All(ch => char.IsDigit(ch) || ch is '-' or '_' || char.IsWhiteSpace(ch)))
        {
            var digits = new string(Text.Where(char.IsDigit).ToArray());
            if (digits.Length > 0 && digits.Length <= maxDigits)
            {
                var pattern = string.Join(@"[\s_-]?", digits);
                return _search.BuildPattern(pattern, escape: false);
            }
        }

        return _search.BuildPattern(Text);
    }

    public void DoFind(string? content, List<OpenTab>? openTabs)
    {
        AllResults.Clear();
        MatchLines.Clear();
        MatchSet.Clear();
        Count = 0; Index = 0;

        if (string.IsNullOrEmpty(Text) || (SearchAllTabs ? (openTabs == null || openTabs.Count == 0) : (content == null)))
        {
            IsSearching = false;
            Regex = null;
            RenderVersion++;
            return;
        }

        IsSearching = true;
        var re = Regex = BuildFindRegex();

        try
        {
            // Always populate inline highlight state for the current tab's content
            if (content != null)
            {
                var lines = LinesFor(content);
                for (int li = 0; li < lines.Length; li++)
                {
                    if (re.IsMatch(lines[li]))
                    {
                        MatchLines.Add(li + 1);
                        MatchSet.Add(li + 1);
                    }
                }
            }

            if (SearchAllTabs)
            {
                foreach (var (tab, idx) in openTabs!.Select((t, i) => (t, i)))
                {
                    if (tab.Content == null) continue;
                    var lines = LinesFor(tab.Content);
                    for (int li = 0; li < lines.Length; li++)
                    {
                        if (re.IsMatch(lines[li]))
                        {
                            var ctx = lines[li].Trim();
                            if (ctx.Length > 80) ctx = ctx[..77] + "...";
                            AllResults.Add(new SearchResult
                            {
                                TabIndex = idx, FileName = tab.FileName,
                                LineNumber = li + 1, LineText = ctx
                            });
                        }
                    }
                }
                Count = AllResults.Count;
            }
            else
            {
                Count = MatchLines.Count;
                Index = Count > 0 ? 0 : 0;
                RenderVersion++;
            }
        }
        catch
        {
            Count = 0; Index = 0;
        }
        IsSearching = false;
    }

    /// <summary>
    /// Full re-search of a single tab's content — used when navigating
    /// to a result via GoToSearchResult. Updates Count/Index for inline nav.
    /// </summary>
    public void RunOnContent(string? content)
    {
        Regex = !string.IsNullOrEmpty(Text) && content != null ? BuildFindRegex() : null;
        MatchLines.Clear();
        MatchSet.Clear();
        Count = 0;
        Index = 0;
        if (Regex == null || content == null) return;

        var lines = LinesFor(content);
        for (int li = 0; li < lines.Length; li++)
        {
            if (Regex.IsMatch(lines[li]))
            {
                MatchLines.Add(li + 1);
                MatchSet.Add(li + 1);
            }
        }
        Count = MatchLines.Count;
        Index = Count > 0 ? 0 : 0;
        RenderVersion++;
    }

    /// <summary>
    /// Lightweight tab switch — updates inline highlight state for the new
    /// tab's content WITHOUT touching Count/Index/AllResults (those belong
    /// to the original search scope when SearchAllTabs is on).
    /// </summary>
    public void OnTabChanged(string? content)
    {
        if (string.IsNullOrEmpty(Text)) return;

        Regex = !string.IsNullOrEmpty(Text) && content != null ? BuildFindRegex() : null;
        MatchLines.Clear();
        MatchSet.Clear();

        if (Regex != null && content != null)
        {
            var lines = LinesFor(content);
            for (int li = 0; li < lines.Length; li++)
            {
                if (Regex.IsMatch(lines[li]))
                {
                    MatchLines.Add(li + 1);
                    MatchSet.Add(li + 1);
                }
            }
        }

        // In single-tab mode, Count/Index represent the current tab;
        // in SearchAllTabs mode they represent the full cross-tab result.
        if (!SearchAllTabs)
        {
            Count = MatchLines.Count;
            Index = Count > 0 ? 0 : 0;
        }
        RenderVersion++;
    }

    public int? FindNext()
    {
        if (Count == 0 || MatchLines.Count == 0) return null;
        Index = (Index + 1) % Count;
        return MatchLines[Index];
    }

    public int? FindPrev()
    {
        if (Count == 0 || MatchLines.Count == 0) return null;
        Index = (Index - 1 + Count) % Count;
        return MatchLines[Index];
    }

    public void Clear()
    {
        Text = ""; Count = 0; Index = 0;
        Regex = null; MatchLines.Clear(); MatchSet.Clear(); AllResults.Clear(); RenderVersion++;
    }

    public void ToggleSearchAll(string? content, List<OpenTab>? openTabs)
    {
        SearchAllTabs = !SearchAllTabs;
        if (!string.IsNullOrEmpty(Text)) DoFind(content, openTabs);
    }

    public void OnSearchModeChanged(string? content, List<OpenTab>? openTabs)
    {
        if (!string.IsNullOrEmpty(Text)) DoFind(content, openTabs);
    }
}

/// <summary>
/// Result from a search-all-tabs operation.
/// </summary>
public class SearchResult
{
    public int TabIndex { get; set; }
    public string FileName { get; set; } = "";
    public int LineNumber { get; set; }
    public string LineText { get; set; } = "";
}

/// <summary>
/// Result from a single-tab search, passed back from JS interop.
/// </summary>
public class FindResult
{
    public int left { get; set; }
    public int right { get; set; }
    public FindResult() { }
    public FindResult(int l, int r) { left = l; right = r; }
}
