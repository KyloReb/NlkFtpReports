using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.JSInterop;
using NlkFtpReports.Services;
using NlkFtpReports.Models;

namespace NlkFtpReports.Components;

public partial class ViewerPanel : IDisposable
{
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private SearchService Search { get; set; } = null!;
    [Inject] private ILogger<ViewerPanel> Logger { get; set; } = null!;
    [Inject] private FindService Find { get; set; } = null!;

    [Parameter] public OpenTab? Tab { get; set; }
    [Parameter] public double ZoomLevel { get; set; }
    [Parameter] public bool WrapText { get; set; }
    [Parameter] public bool IsRightPanel { get; set; }
    [Parameter] public int RightMatchCount { get; set; }
    [Parameter] public List<OpenTab>? OpenTabs { get; set; }
    [Parameter] public EventCallback<int> OnSelectRightTab { get; set; }
    [Parameter] public EventCallback<int> OnSelectLeftTab { get; set; }
    [Parameter] public EventCallback OnZoomIn { get; set; }
    [Parameter] public EventCallback OnZoomOut { get; set; }
    [Parameter] public EventCallback OnZoomReset { get; set; }
    [Parameter] public EventCallback OnToggleWrap { get; set; }

    private string? _previousTabKey;
    private string? _previousContent;
    private int _scrollLine;
    private int _totalLines;
    private int _scrollPercent;

    protected override void OnInitialized()
    {
        Search.OnChanged += OnSearchModeChanged;
    }

    protected override void OnParametersSet()
    {
        var newKey = Tab?.Key;
        var newContent = Tab?.Content;
        var tabChanged = _previousTabKey != null && _previousTabKey != newKey;
        var contentLoaded = _previousContent == null && newContent != null;

        if (tabChanged || contentLoaded)
        {
            _scrollLine = 0;
            _totalLines = newContent?.Count(c => c == '\n') + 1 ?? 0;
            _scrollPercent = 0;
            if (!string.IsNullOrEmpty(Find.Text))
                Find.OnTabChanged(newContent);
        }
        _previousTabKey = newKey;
        _previousContent = newContent;
    }

    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        if (firstRender && Tab?.Content != null)
        {
            _totalLines = Tab.Content.Count(c => c == '\n') + 1;
            StateHasChanged();
        }
    }

    public void Dispose()
    {
        Search.OnChanged -= OnSearchModeChanged;
    }

    private void OnSearchModeChanged()
    {
        Find.OnSearchModeChanged(Tab?.Content, OpenTabs);
        StateHasChanged();
    }

    private async Task DoFind()
    {
        Find.DoFind(Tab?.Content, OpenTabs);
        if (Find.Count > 0 && !Find.SearchAllTabs)
        {
            try { await JS.InvokeVoidAsync("fmcFind.goToLine", Find.MatchLines[0]); }
            catch (Exception ex) { Logger.LogWarning(ex, "goToLine failed"); }
        }
        StateHasChanged();
    }

    private async Task GoToSearchResult(SearchResult r)
    {
        if (r.TabIndex < 0) return;
        if (IsRightPanel)
            await OnSelectRightTab.InvokeAsync(r.TabIndex);
        else
            await OnSelectLeftTab.InvokeAsync(r.TabIndex);

        await Task.Delay(100);
        Find.RunOnContent(Tab?.Content);
        StateHasChanged();
        await Task.Delay(50);

        if (Find.Count > 0)
        {
            var line = Find.MatchLines.IndexOf(r.LineNumber);
            if (line >= 0) Find.Index = line;
            try { await JS.InvokeVoidAsync("fmcFind.goToLine", r.LineNumber); }
            catch (Exception ex) { Logger.LogWarning(ex, "goToLine failed"); }
            StateHasChanged();
        }
    }

    private async Task FindNext()
    {
        var line = Find.FindNext();
        if (line.HasValue)
        {
            try { await JS.InvokeVoidAsync("fmcFind.goToLine", line.Value); }
            catch (Exception ex) { Logger.LogWarning(ex, "goToLine failed"); }
        }
        StateHasChanged();
    }

    private async Task FindPrev()
    {
        var line = Find.FindPrev();
        if (line.HasValue)
        {
            try { await JS.InvokeVoidAsync("fmcFind.goToLine", line.Value); }
            catch (Exception ex) { Logger.LogWarning(ex, "goToLine failed"); }
        }
        StateHasChanged();
    }

    private async Task OnFindKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter" && e.ShiftKey) await FindPrev();
        else if (e.Key == "Enter") await FindNext();
        else if (e.Key == "F3" && e.ShiftKey) await FindPrev();
        else if (e.Key == "F3") await FindNext();
        else if (e.Key == "Escape")
        {
            Find.Clear();
            StateHasChanged();
        }
    }

    public MarkupString HighlightLine(string lineText, int lineNumber)
    {
        if (Find.Regex == null || Find.Count == 0)
            return (MarkupString)System.Net.WebUtility.HtmlEncode(lineText);

        var isMatch = Find.MatchSet.Contains(lineNumber);
        if (!isMatch)
            return (MarkupString)System.Net.WebUtility.HtmlEncode(lineText);

        var escaped = System.Net.WebUtility.HtmlEncode(lineText);
        var isActive = Find.Index >= 0 && Find.Index < Find.MatchLines.Count && Find.MatchLines[Find.Index] == lineNumber;

        if (!Find.Regex.IsMatch(lineText))
        {
            var cls = "fmc-line" + (isActive ? " fmc-active" : "");
            return (MarkupString)$"<mark class=\"{cls}\">{escaped}</mark>";
        }

        var sb = new System.Text.StringBuilder();
        int lastIdx = 0;
        foreach (System.Text.RegularExpressions.Match m in Find.Regex.Matches(lineText))
        {
            sb.Append(System.Net.WebUtility.HtmlEncode(lineText.Substring(lastIdx, m.Index - lastIdx)));
            sb.Append("<mark class=\"fmc-match\">");
            sb.Append(System.Net.WebUtility.HtmlEncode(m.Value));
            sb.Append("</mark>");
            lastIdx = m.Index + m.Length;
        }
        sb.Append(System.Net.WebUtility.HtmlEncode(lineText.Substring(lastIdx)));

        var cls2 = "fmc-line" + (isActive ? " fmc-active" : "");
        return (MarkupString)$"<mark class=\"{cls2}\">{sb}</mark>";
    }

    private void ToggleSearchAll()
    {
        Find.ToggleSearchAll(Tab?.Content, OpenTabs);
        StateHasChanged();
    }

    private async Task OnRightTabSelected(ChangeEventArgs e)
    {
        if (int.TryParse(e.Value?.ToString(), out var index) && index >= 0)
            await OnSelectRightTab.InvokeAsync(index);
    }

    private async Task OnLeftTabSelected(ChangeEventArgs e)
    {
        if (int.TryParse(e.Value?.ToString(), out var index) && index >= 0)
            await OnSelectLeftTab.InvokeAsync(index);
    }

    private async Task OnScroll(EventArgs e)
    {
        try
        {
            var idx = IsRightPanel ? 1 : 0;
            var pos = await JS.InvokeAsync<int[]>("fmcFind.getScrollPos", idx);
            if (pos.Length >= 2)
            {
                _scrollLine = pos[0];
                _scrollPercent = pos[1];
                StateHasChanged();
            }
        }
        catch (Exception ex) { Logger.LogWarning(ex, "getScrollPos failed"); }
    }
}
