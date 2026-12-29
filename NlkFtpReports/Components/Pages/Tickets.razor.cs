using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Options;
using Microsoft.JSInterop;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Components.Pages;

public partial class Tickets
{
    [Inject] private TicketService TicketSvc { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private NavigationManager Nav { get; set; } = null!;
    [Inject] private BinService Bins { get; set; } = null!;
    [Inject] private BssCompareState CompareState { get; set; } = null!;
    [Inject] private IOptions<NlkFtpSettings> AppSettings { get; set; } = null!;
    [Inject] private IEmailSubmissionStore EmailStore { get; set; } = null!;
    [Inject] private EmailReplyService Replies { get; set; } = null!;

    private IEnumerable<QuickLink> QuickLinks =>
        AppSettings.Value.QuickLinks ?? Enumerable.Empty<QuickLink>();

    private List<TicketRecord> _tickets = new();
    private TicketRecord? _selected;
    private long? _expandedTicketId;
    private List<TicketEvidence> _evidences = new();
    private readonly HashSet<string> _expandedRawLines = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _openSnippets = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, List<(int LineNo, string Text)>> _snippets = new(StringComparer.OrdinalIgnoreCase);

    private List<EvidenceFileGroup> FileGroups =>
        TicketEvidencePresenter.Group(_evidences.Take(50));
    private bool _loading = true;
    private bool _busy;
    private bool _showContext;
    private string? _loadError;
    private string? _submitMessage;
    private bool _ticketDialogOpen;
    private bool _processingPending;
    private int _pendingTotal;
    private int _pendingDone;
    private int _selectedNumber;

    private TicketRecord? _editing;
    private TicketEdit? _editModel;
    private int _editNumber;
    private string? _editError;
    private bool _editBusy;
    private long? _openMenuTicketId;
    private bool _detailMenuOpen;
    private TicketRecord? _deletingTicket;
    private TicketRecord? _screenshotTicket;
    private TicketRecord? _attachTicket;
    private List<BssScreenshotStore.PosdwdFile> _attachFiles = new();
    private string? _attachSelected;
    private bool _attachNewestFirst = true;
    private bool _attachBusy;
    private string? _attachError;
    private List<BssScreenshotStore.PosdwdFile> SortedAttachFiles =>
        _attachNewestFirst ? _attachFiles : _attachFiles.AsEnumerable().Reverse().ToList();
    private BssScreenshotStore.PosdwdFile? SelectedAttachFile =>
        _attachFiles.FirstOrDefault(f => f.Name == _attachSelected);
    private Dictionary<long, decimal?> _displayAmounts = new();
    private EmailSubmissionRecord? _linkedEmail;
    private TicketRecord? _replyTicket;
    private string? _replyBody;
    private string? _replyTemplateKey;
    private string? _replyError;
    private bool _replyBusy;
    private bool _replyAllowResend;

    private decimal? EffectiveAmountForSelected =>
        _selected == null ? null : TicketEvidencePresenter.EffectiveAmount(_selected, _evidences);

    private void ToggleRowMenu(long id) =>
        _openMenuTicketId = _openMenuTicketId == id ? null : id;

    private void CloseRowMenu() => _openMenuTicketId = null;

    private string _search = "";
    private DateTime? _from;
    private DateTime? _to;
    private string _dateBasis = "txdate";
    private bool _hideProcessed = true;
    private bool _showNotFound;
    private string _sortColumn = "txdate";
    private bool _sortDescending = true;
    private int _page = 1;
    private int _pageSize = 25;
    private readonly HashSet<DateTime> _collapsedDays = new();

    private int TotalPages => Math.Max(1, (int)Math.Ceiling(SortedTickets.Count / (double)_pageSize));
    private int CurrentPage => Math.Clamp(_page, 1, TotalPages);
    private List<TicketRecord> PagedTickets =>
        SortedTickets.Skip((CurrentPage - 1) * _pageSize).Take(_pageSize).ToList();
    private int FirstRow => SortedTickets.Count == 0 ? 0 : (CurrentPage - 1) * _pageSize + 1;
    private int LastRow => Math.Min(CurrentPage * _pageSize, SortedTickets.Count);

    private List<int?> PageNumbers
    {
        get
        {
            var total = TotalPages;
            if (total <= 7) return Enumerable.Range(1, total).Select(p => (int?)p).ToList();
            var pages = new SortedSet<int> { 1, total };
            for (var p = CurrentPage - 1; p <= CurrentPage + 1; p++)
                if (p >= 1 && p <= total) pages.Add(p);
            var result = new List<int?>();
            var prev = 0;
            foreach (var p in pages)
            {
                if (p - prev > 1) result.Add(null);
                result.Add(p);
                prev = p;
            }
            return result;
        }
    }

    private void GoToPage(int page)
    {
        _page = Math.Clamp(page, 1, TotalPages);
        StateHasChanged();
    }

    private void ResetPage() => _page = 1;

    private void OnPageSizeChanged()
    {
        _page = 1;
        StateHasChanged();
    }

    private List<TicketRecord> SortedTickets
    {
        get
        {
            var tickets = FilteredTickets;
            var desc = _sortDescending;
            IOrderedEnumerable<TicketRecord> ordered = _sortColumn switch
            {
                "number" => desc
                    ? tickets.OrderByDescending(t => t.DailyNumber)
                    : tickets.OrderBy(t => t.DailyNumber),
                "submitted" => desc
                    ? tickets.OrderByDescending(t => t.SubmittedAtUtc)
                    : tickets.OrderBy(t => t.SubmittedAtUtc),
                "card" => desc
                    ? tickets.OrderByDescending(t => t.CardEntered, StringComparer.OrdinalIgnoreCase)
                    : tickets.OrderBy(t => t.CardEntered, StringComparer.OrdinalIgnoreCase),
                "account" => desc
                    ? tickets.OrderByDescending(t => t.AccountEntered, StringComparer.OrdinalIgnoreCase)
                    : tickets.OrderBy(t => t.AccountEntered, StringComparer.OrdinalIgnoreCase),
                "txdate" => desc
                    ? tickets.OrderByDescending(t => t.TransactionDate)
                    : tickets.OrderBy(t => t.TransactionDate),
                "trace" => desc
                    ? tickets.OrderByDescending(t => t.TraceEntered, StringComparer.OrdinalIgnoreCase)
                    : tickets.OrderBy(t => t.TraceEntered, StringComparer.OrdinalIgnoreCase),
                "amount" => desc
                    ? tickets.OrderByDescending(t => t.Amount ?? 0m)
                    : tickets.OrderBy(t => t.Amount ?? 0m),
                "bank" => desc
                    ? tickets.OrderByDescending(t => BankMnemonic(t), StringComparer.OrdinalIgnoreCase)
                    : tickets.OrderBy(t => BankMnemonic(t), StringComparer.OrdinalIgnoreCase),
                "review" => desc
                    ? tickets.OrderByDescending(t => ReviewText(t), StringComparer.OrdinalIgnoreCase)
                    : tickets.OrderBy(t => ReviewText(t), StringComparer.OrdinalIgnoreCase),
                _ => tickets.OrderByDescending(t => t.SubmittedAtUtc)
            };
            return ordered.ToList();
        }
    }

    private void SortBy(string column)
    {
        ResetPage();
        if (_sortColumn == column)
            _sortDescending = !_sortDescending;
        else
        {
            _sortColumn = column;
            _sortDescending = column is "submitted" or "number";
        }
    }

    private string SortIndicator(string column) =>
        _sortColumn == column ? (_sortDescending ? " ▾" : " ▴") : "";

    private string SortClass(string column) =>
        _sortColumn == column ? "tk-sort active" : "tk-sort";

    private bool IsDayCollapsed(DateTime day) => _collapsedDays.Contains(day.Date);

    private void ToggleDay(DateTime day)
    {
        day = day.Date;
        if (!_collapsedDays.Add(day)) _collapsedDays.Remove(day);
        StateHasChanged();
    }

    private static string DayLabel(DateTime date)
    {
        var day = date.Date;
        var prefix = day == DateTime.Today ? "Today — "
                   : day == DateTime.Today.AddDays(-1) ? "Yesterday — "
                   : "";
        return prefix + day.ToString("dddd, MMMM d, yyyy");
    }

    public static DateTime PartitionDay(TicketRecord ticket, string sortColumn) =>
        sortColumn == "submitted"
            ? ticket.SubmittedAtUtc.ToLocalTime().Date
            : ticket.TransactionDate.Date;

    private int DayCount(DateTime day) =>
        PagedTickets.Count(t => PartitionDay(t, _sortColumn) == day.Date);

    private List<TicketRecord> FilteredTickets => TicketFilters.Apply(
        _tickets, "", "", _from, _to, _search, _dateBasis,
        _hideProcessed, _showNotFound);

    private void ToggleHideProcessed()
    {
        _hideProcessed = !_hideProcessed;
        ResetPage();
        StateHasChanged();
    }

    private void ToggleShowNotFound()
    {
        _showNotFound = CompareState.SetShowNotFound(!_showNotFound);
        ResetPage();
        StateHasChanged();
    }

    private void OnShowNotFoundChanged(bool show)
    {
        _showNotFound = show;
        _ = InvokeAsync(StateHasChanged);
    }



    private void SetSubmittedBasis()
    {
        _dateBasis = "submitted";
        _sortColumn = "submitted";
        _sortDescending = true;
        ResetPage();
        StateHasChanged();
    }

    private void SetTxDateBasis()
    {
        _dateBasis = "txdate";
        _sortColumn = "txdate";
        _sortDescending = true;
        ResetPage();
        StateHasChanged();
    }

    protected override async Task OnInitializedAsync()
    {
        _showNotFound = CompareState.ShowNotFound;
        BssCompareState.ShowNotFoundChanged += OnShowNotFoundChanged;
        await LoadAsync();
        await ProcessPendingAsync();
    }

    public void Dispose() =>
        BssCompareState.ShowNotFoundChanged -= OnShowNotFoundChanged;

    private async Task ProcessPendingAsync()
    {
        var pendingCount = _tickets.Count(t => t.Status == TicketStatus.Pending);
        // Always call the service: it also retries edited tickets whose sheet
        // row update failed earlier, even when nothing is Pending.
        _processingPending = true;
        _pendingTotal = pendingCount;
        _pendingDone = 0;
        StateHasChanged();
        try
        {
            var progress = new Progress<(long Id, int Done, int Total)>(p =>
            {
                _pendingDone = p.Done;
                _pendingTotal = p.Total;
                _ = InvokeAsync(StateHasChanged);
            });
            await TicketSvc.ProcessPendingAsync(progress);
        }
        finally
        {
            _processingPending = false;
            await LoadAsync();
            if (_selected != null)
                await SelectAsync(_tickets.FirstOrDefault(t => t.Id == _selected.Id), toggle: false);
        }
    }

    private async Task LoadAsync()
    {
        _loading = true;
        _loadError = null;
        StateHasChanged();
        try
        {
            _tickets = await TicketSvc.ListAsync();
            _displayAmounts = await TicketSvc.GetDisplayAmountsAsync(_tickets);
        }
        catch (Exception ex)
        {
            _loadError = $"Could not load tickets: {ex.Message}";
        }
        finally
        {
            _loading = false;
            StateHasChanged();
        }
    }

    private void OpenTicketDialog()
    {
        _submitMessage = null;
        _ticketDialogOpen = true;
        StateHasChanged();
    }

    private void CloseTicketDialog()
    {
        _ticketDialogOpen = false;
        StateHasChanged();
    }

    private async Task OnTicketSubmitted()
    {
        await LoadAsync();
        // Verify immediately after submission so no page reload is needed.
        await ProcessPendingAsync();
        await SelectAsync(_tickets.FirstOrDefault(), toggle: false);
    }

    private async Task SelectAsync(TicketRecord? ticket, bool toggle = true)
    {
        if (ticket != null && toggle && _expandedTicketId == ticket.Id)
        {
            _expandedTicketId = null;
            _selected = null;
            _evidences.Clear();
            return;
        }

        _selected = ticket;
        _selectedNumber = ticket?.DailyNumber ?? 0;
        _expandedTicketId = ticket?.Id;
        _evidences = ticket == null ? new() : await TicketSvc.GetEvidencesAsync(ticket.Id);
        _linkedEmail = ticket == null ? null : await EmailStore.GetEmailSubmissionByTicketIdAsync(ticket.Id);
        CompareState.Set(ticket, SelectedRow);
        _expandedRawLines.Clear();
        _openSnippets.Clear();
        _snippets.Clear();
        _showContext = false;
    }

    private Task Select(TicketRecord ticket) => SelectAsync(ticket);

    private string BankMnemonic(TicketRecord ticket) =>
        BinResolver.Resolve(ticket.CardEntered, Bins).Info?.Mnemonic ?? "—";

    private string BankFullName(TicketRecord ticket) =>
        BinResolver.Resolve(ticket.CardEntered, Bins).Info?.Bank ?? "—";

    private TransactionRow? SelectedRow =>
        ParseRow(TicketEvidencePresenter.PrimaryLine(_evidences) ?? _selected?.MatchedLine);

    public static string? MatchedSourceHint(TicketRecord? ticket, IEnumerable<TicketEvidence> evidences)
    {
        var primary = TicketEvidencePresenter.PrimaryEvidence(evidences);
        var entry = primary?.SourceEntry ?? ticket?.SourceEntry;
        var archive = primary?.SourceArchive ?? ticket?.SourceArchive;
        var line = primary?.LineNumber ?? ticket?.LineNumber ?? 0;
        var file = string.IsNullOrWhiteSpace(entry)
            ? archive
            : entry!.Split('/', '\\').Last();
        if (string.IsNullOrWhiteSpace(file)) return null;
        return line > 0 ? $"{file} · line {line}" : file;
    }

    public static string? MatchedEvidenceAnchor(TicketRecord? ticket, IEnumerable<TicketEvidence> evidences)
    {
        var primary = TicketEvidencePresenter.PrimaryEvidence(evidences);
        return primary == null || primary.LineNumber <= 0 ? null : "tk-ev-line-" + primary.LineNumber;
    }

    private async Task ToggleProcessedAsync()
    {
        if (_selected == null) return;
        var next = !_selected.BssProcessed;
        var ok = await TicketSvc.SetBssProcessedAsync(_selected.Id, next);
        if (ok)
        {
            _selected.BssProcessed = next;
            _selected.BssProcessedAtUtc = next ? DateTime.UtcNow : null;
            StateHasChanged();
        }
    }

    private async Task ScrollToEvidenceAsync()
    {
        var anchor = MatchedEvidenceAnchor(_selected, _evidences);
        if (anchor != null)
        {
            try { await JS.InvokeVoidAsync("nlkScrollTo", anchor); } catch { }
        }
    }

    private async Task ShowOverlayAsync()
    {
        try { await JS.InvokeAsync<bool>("nlkShowBssOverlay", 5081); } catch { }
    }

    private string BankTooltip(TicketRecord ticket)
    {
        var info = BinResolver.Resolve(ticket.CardEntered, Bins).Info;
        if (info == null) return "No BIN match";
        return string.Join(" · ", new[]
        {
            info.Bank,
            info.Mnemonic,
            info.CardName,
            info.CardType
        }.Where(x => !string.IsNullOrWhiteSpace(x)));
    }

    public static bool IsReversal(TicketRecord ticket) =>
        ticket.HasReversal || string.Equals(ticket.Remarks, "REVERSAL", StringComparison.OrdinalIgnoreCase);

    public static List<string> BssSuppliedItems(TicketRecord? ticket)
    {
        var items = new List<string>();
        if (ticket == null) return items;
        if (string.Equals(ticket.Remarks, "REVERSAL", StringComparison.OrdinalIgnoreCase))
            items.Add("REVERSAL");
        if (ticket.BssAmount.HasValue)
            items.Add("Amount " + ticket.BssAmount.Value.ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture));
        if (!string.IsNullOrWhiteSpace(ticket.BssTrace)) items.Add("Trace " + ticket.BssTrace.Trim());
        if (ticket.Status == TicketStatus.NotFound)
        {
            if (!string.IsNullOrWhiteSpace(ticket.CardEntered)) items.Add("Card " + ticket.CardEntered.Trim());
            if (!string.IsNullOrWhiteSpace(ticket.AccountEntered)) items.Add("Account " + ticket.AccountEntered.Trim());
        }
        return items;
    }

    public static string? BssTraceDiff(TicketRecord? ticket, IEnumerable<TicketEvidence> evidences)
    {
        var bssTrace = ticket?.BssTrace?.Trim();
        if (string.IsNullOrWhiteSpace(bssTrace)) return null;
        var row = ParseRow(TicketEvidencePresenter.PrimaryLine(evidences) ?? ticket?.MatchedLine);
        if (row == null || string.IsNullOrWhiteSpace(row.Trace)) return null;
        if (IdentifierNormalizer.Normalize(row.Trace).Digits == IdentifierNormalizer.Normalize(bssTrace).Digits)
            return null;
        return $"Internal {row.Trace} → BSS {bssTrace}";
    }

    public static string? MerchantFirstWord(string? merchant)
    {
        if (string.IsNullOrWhiteSpace(merchant)) return null;
        var words = merchant.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return words[0].Equals("RB", StringComparison.OrdinalIgnoreCase) && words.Length > 1
            ? words[0] + " " + words[1]
            : words[0];
    }

    public static MarkupString ReviewMarkup(TicketRecord ticket)
    {
        var sb = new StringBuilder();
        var reason = string.IsNullOrWhiteSpace(ticket.ReviewReason) ||
                     ticket.ReviewReason is "AccountBased" or "TraceMismatch"
            ? "" : ticket.ReviewReason;
        if (!ticket.BssProcessed && reason == "AccountConflict")
            sb.Append("<span class=\"tk-badge warn\">AccountConflict</span>");
        else if (reason == "AwaitingReports")
            sb.Append("<span class=\"tk-badge warn\">For next-day report</span>");
        else if (reason is "CardNotFound" or "NotFound")
            sb.Append($"<span class=\"tk-badge fail\">{WebUtility.HtmlEncode(reason)}</span>");
        else if (reason.Length > 0 && reason != "AccountConflict")
            sb.Append(WebUtility.HtmlEncode(reason));
        var badge = ClassificationBadge(ticket).Value;
        if (badge.Length > 0)
        {
            if (sb.Length > 0) sb.Append(' ');
            sb.Append(badge);
        }
        return new MarkupString(sb.ToString());
    }

    public static MarkupString ClassificationBadge(TicketRecord ticket)
    {
        if (IsReversal(ticket))
            return new MarkupString("<span class=\"tk-badge reversal\">REVERSAL</span>");
        if (string.Equals(ticket.Remarks, "Payable", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ticket.Remarks, "Successful", StringComparison.OrdinalIgnoreCase))
        {
            var cls = string.Equals(ticket.Remarks, "Payable", StringComparison.OrdinalIgnoreCase)
                ? "payable" : "ok";
            return new MarkupString("<span class=\"tk-badge " + cls + "\">" +
                                    WebUtility.HtmlEncode(ticket.Remarks) + "</span>");
        }
        return new MarkupString("");
    }

    private static string ReviewText(TicketRecord ticket)
    {
        // These are informational verification notes shown in the detail row;
        // they are not review warnings to repeat beside Processed.
        var reason = string.IsNullOrWhiteSpace(ticket.ReviewReason) ||
                     ticket.ReviewReason is "AccountBased" or "TraceMismatch"
            ? "—"
            : ticket.ReviewReason == "AwaitingReports" ? "For next-day report"
            : ticket.ReviewReason;
        if (!ticket.HasReversal) return reason;
        return reason == "—" ? "Reversal" : reason + " · Reversal";
    }

    private static string LineKey(TicketEvidence evidence) =>
        evidence.SourceEntry + "|" + evidence.LineNumber;

    private string SnippetKey(EvidenceFileGroup group) => group.SourceEntry;

    private bool IsSnippetOpen(EvidenceFileGroup group) => _openSnippets.Contains(SnippetKey(group));

    private async Task ToggleSnippetAsync(EvidenceFileGroup group)
    {
        var key = SnippetKey(group);
        if (!_openSnippets.Add(key))
        {
            _openSnippets.Remove(key);
            return;
        }

        if (!_snippets.ContainsKey(key))
        {
            var primary = group.Lines.FirstOrDefault(l => l.IsPrimary) ?? group.Lines[0];
            _snippets[key] = await TicketSvc.GetEvidenceSnippetAsync(
                primary.SourceArchive, primary.SourceEntry, primary.LineNumber);
        }
        StateHasChanged();
    }

    private void ToggleRaw(TicketEvidence evidence)
    {
        var key = LineKey(evidence);
        if (!_expandedRawLines.Add(key)) _expandedRawLines.Remove(key);
    }

    private static TransactionRow? ParseRow(string? line) =>
        !string.IsNullOrWhiteSpace(line) && TransactionRowParser.TryParse(line, out var row)
            ? row
            : null;

    private static string FormattedAmount(decimal amount) =>
        amount.ToString("#,##0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static string ReviewNote(TicketRecord t) => t.ReviewReason switch
    {
        "Pending" => "Queued for verification. It will be processed automatically when this page opens.",
        "AccountBased" => "Matched by account number — please confirm against the source line.",
        "MaskedCard" => "Card was partially masked; matched by its trailing digits.",
        "TraceMismatch" => "Candidate found, but the trace number does not match.",
        "AccountConflict" => "Card matched, but the account number on the row differs.",
        "AccountCandidate" => "No card match. This account-based row is shown as a candidate only.",
        "Duplicate" => "An identical ticket was already submitted.",
        "Validation" => t.FailureReason ?? "Submitted values failed validation.",
        "VerificationError" => t.FailureReason ?? "Verification could not be completed.",
        _ => t.ReviewReason
    };

    private MarkupString HighlightedLine(string line, TicketEvidence? ev = null)
    {
        if (_selected == null) return (MarkupString)WebUtility.HtmlEncode(line);

        var tokens = new[] { _selected.CardNormalized, _selected.AccountNormalized, _selected.TraceNormalized }
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Distinct()
            .OrderByDescending(x => x.Length)
            .ToArray();

        var escaped = WebUtility.HtmlEncode(line);
        if (tokens.Length == 0) return (MarkupString)escaped;

        var pattern = string.Join("|", tokens.Select(Regex.Escape));
        return (MarkupString)Regex.Replace(escaped, pattern, m => "<mark>" + m.Value + "</mark>");
    }

    private MarkupString HighlightedCell(string value)
    {
        if (_selected == null) return (MarkupString)WebUtility.HtmlEncode(value);
        var escaped = WebUtility.HtmlEncode(value);
        var tokens = new[] { _selected.CardNormalized, _selected.AccountNormalized, _selected.TraceNormalized }
            .Where(x => !string.IsNullOrWhiteSpace(x));
        return (MarkupString)(tokens.Any(t => escaped.Contains(t, StringComparison.Ordinal))
            ? "<mark>" + escaped + "</mark>"
            : escaped);
    }

    private Task OpenInViewerAsync(EvidenceFileGroup group) =>
        OpenInViewerAsync(group.Lines.FirstOrDefault());

    private async Task CopyFileEvidenceAsync(EvidenceFileGroup group)
    {
        if (_selected == null) return;

        var sb = new StringBuilder();
        sb.AppendLine($"Ticket #{_selected.Id} — {_selected.Status}");
        sb.AppendLine($"Source: {group.Archive} > {group.SourceEntry}");
        foreach (var ev in group.Lines)
        {
            if (ev.LineNumber > 0) sb.AppendLine($"Line {ev.LineNumber}:");
            if (!string.IsNullOrWhiteSpace(ev.MatchedLine)) sb.AppendLine(ev.MatchedLine);
        }
        if (!string.IsNullOrWhiteSpace(group.Lines.FirstOrDefault()?.EntryHash))
            sb.AppendLine($"SHA-256: {group.Lines[0].EntryHash}");

        try { await JS.InvokeVoidAsync("nlkCopy", sb.ToString()); }
        catch { /* clipboard unavailable */ }
    }

    private Task OpenInViewerAsync(TicketEvidence? ev = null)
    {
        ev ??= TicketEvidencePresenter.PrimaryEvidence(_evidences);
        var archive = ev?.SourceArchive ?? _selected?.SourceArchive;
        var entry = ev?.SourceEntry ?? _selected?.SourceEntry;
        var line = ev?.LineNumber ?? _selected?.LineNumber ?? 0;

        if (string.IsNullOrWhiteSpace(archive) || string.IsNullOrWhiteSpace(entry)) return Task.CompletedTask;

        var url = "/?archive=" + Uri.EscapeDataString(archive!) +
                  "&entry=" + Uri.EscapeDataString(entry!) +
                  "&line=" + line;
        Nav.NavigateTo(url);
        return Task.CompletedTask;
    }

    private async Task CopyEvidenceAsync(TicketEvidence? ev = null)
    {
        if (_selected == null) return;
        ev ??= TicketEvidencePresenter.PrimaryEvidence(_evidences);

        var archive = ev?.SourceArchive ?? _selected.SourceArchive;
        var entry = ev?.SourceEntry ?? _selected.SourceEntry;
        var line = ev?.LineNumber ?? _selected.LineNumber;
        var header = ev?.HeaderLine ?? _selected.HeaderLine;
        var matched = ev?.MatchedLine ?? _selected.MatchedLine;
        var hash = ev?.EntryHash ?? _selected.EntryHash;

        var sb = new StringBuilder();
        sb.AppendLine($"Ticket #{_selected.Id} — {_selected.Status} ({_selected.MatchBasis}, {_selected.Confidence})");
        sb.AppendLine($"Source: {archive} > {entry}");
        if (line > 0) sb.AppendLine($"Line: {line}");
        if (!string.IsNullOrWhiteSpace(header)) sb.AppendLine(header);
        if (!string.IsNullOrWhiteSpace(matched)) sb.AppendLine(matched);
        if (!string.IsNullOrWhiteSpace(hash)) sb.AppendLine($"SHA-256: {hash}");

        try { await JS.InvokeVoidAsync("nlkCopy", sb.ToString()); }
        catch { /* clipboard unavailable */ }
    }

    private async Task ExportCsvAsync()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id,Submitted,Card,Account,TransactionDate,Trace,Status,MatchBasis,Confidence,ReviewReason,LineNumber,SourceArchive,SourceEntry,MatchedLine,EntryHash,Amount");
        foreach (var t in FilteredTickets)
        {
            sb.AppendJoin(',', new[]
            {
                Csv(t.Id.ToString()),
                Csv(t.SubmittedAtUtc.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss")),
                Csv(t.CardEntered),
                Csv(t.AccountEntered),
                Csv(t.TransactionDate.ToString("yyyy-MM-dd")),
                Csv(t.TraceEntered),
                Csv(t.Status.ToString()),
                Csv(t.MatchBasis.ToString()),
                Csv(t.Confidence.ToString()),
                Csv(t.ReviewReason),
                Csv(t.LineNumber.ToString()),
                Csv(t.SourceArchive ?? ""),
                Csv(t.SourceEntry ?? ""),
                Csv(t.MatchedLine ?? ""),
                Csv(t.EntryHash ?? ""),
                Csv(t.Amount?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "")
            });
            sb.AppendLine();
        }

        try { await JS.InvokeVoidAsync("nlkDownload", "tickets.csv", sb.ToString()); }
        catch { /* download unavailable */ }
    }

    private static string Csv(string value) =>
        "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";

    private async Task ReprocessAsync()
    {
        if (_selected == null || _busy) return;
        _busy = true;
        StateHasChanged();
        try
        {
            var id = _selected.Id;
            await TicketSvc.ReprocessAsync(id);
            await LoadAsync();
            await SelectAsync(_tickets.FirstOrDefault(t => t.Id == id), toggle: false);
        }
        catch (Exception ex)
        {
            _loadError = $"Reprocess failed: {ex.Message}";
        }
        finally
        {
            _busy = false;
            StateHasChanged();
        }
    }

    private void OpenScreenshotDialog()
    {
        if (_selected == null || !_selected.BssProcessed ||
            string.IsNullOrWhiteSpace(_selected.BssScreenshot)) return;
        _screenshotTicket = _selected;
        StateHasChanged();
    }

    private void CloseScreenshotDialog()
    {
        _screenshotTicket = null;
        StateHasChanged();
    }

    private void OnScreenshotKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") CloseScreenshotDialog();
    }

    private void OpenAttachDialog()
    {
        if (_selected == null || !_selected.BssProcessed) return;
        _screenshotTicket = null;
        _attachTicket = _selected;
        _attachError = null;
        _attachSelected = null;
        _attachNewestFirst = true;
        _attachFiles = TicketSvc.ListPosdwdScreenshots();
        StateHasChanged();
    }

    private void CloseAttachDialog()
    {
        if (_attachBusy) return;
        _attachTicket = null;
        _attachError = null;
        _attachSelected = null;
        StateHasChanged();
    }

    private void OnAttachKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Escape") CloseAttachDialog();
    }

    private void ToggleAttachSort()
    {
        _attachNewestFirst = !_attachNewestFirst;
        StateHasChanged();
    }

    private void SelectAttachFile(string name)
    {
        _attachSelected = name;
        _attachError = null;
        StateHasChanged();
    }

    private async Task AttachAsync()
    {
        if (_attachTicket == null || _attachSelected == null || _attachBusy) return;
        _attachBusy = true;
        _attachError = null;
        try
        {
            var stored = await TicketSvc.AttachPosdwdScreenshotAsync(_attachTicket.Id, _attachSelected);
            if (stored == null)
            {
                _attachError = "Could not attach that screenshot.";
                return;
            }
            if (_selected?.Id == _attachTicket.Id)
            {
                _selected.BssScreenshot = stored;
                await LoadAsync();
            }
            _attachTicket = null;
            OpenScreenshotDialog();
        }
        finally
        {
            _attachBusy = false;
        }
    }

    private async Task OpenReplyDialogAsync()
    {
        if (_selected == null) return;
        _linkedEmail = await EmailStore.GetEmailSubmissionByTicketIdAsync(_selected.Id);
        if (_linkedEmail == null) return;
        var suggestion = await Replies.GetSuggestedTemplateAsync(_selected.Id);
        _replyTemplateKey = suggestion?.TemplateKey;
        _replyBody = suggestion?.Body ?? "";
        _replyAllowResend = false;
        _replyError = null;
        _replyTicket = _selected;
        StateHasChanged();
    }

    private void CloseReplyDialog()
    {
        _replyTicket = null;
        _replyError = null;
    }

    private async Task SendReplyAsync()
    {
        if (_replyTicket == null || _replyBusy) return;
        _replyBusy = true;
        _replyError = null;
        StateHasChanged();
        try
        {
            var ticketId = _replyTicket.Id;
            var result = await Replies.SendAsync(
                ticketId, _replyBody ?? "", _replyTemplateKey, _replyAllowResend);
            if (result.Ok)
            {
                _linkedEmail = await EmailStore.GetEmailSubmissionByTicketIdAsync(ticketId);
                CloseReplyDialog();
                await LoadAsync();
                await SelectAsync(_tickets.FirstOrDefault(t => t.Id == ticketId), toggle: false);
            }
            else
            {
                _replyError = result.Error;
            }
        }
        catch (Exception ex)
        {
            _replyError = $"Reply failed: {ex.Message}";
        }
        finally
        {
            _replyBusy = false;
            StateHasChanged();
        }
    }

    private void OpenDeleteDialog(TicketRecord ticket)
    {
        CloseRowMenu();
        _deletingTicket = ticket;
        StateHasChanged();
    }

    private void CloseDeleteDialog()
    {
        _deletingTicket = null;
        StateHasChanged();
    }

    private async Task ConfirmDeleteAsync()
    {
        if (_deletingTicket == null) return;
        var id = _deletingTicket.Id;
        CloseDeleteDialog();
        await DeleteAsync(id);
    }

    private async Task DeleteAsync(long id)
    {
        await TicketSvc.DeleteAsync(id);
        if (_selected?.Id == id) await SelectAsync(null);
        await LoadAsync();
    }

    private void OpenEditDialog(TicketRecord ticket)
    {
        _editing = ticket;
        _editNumber = ticket.DailyNumber;
        _editModel = new TicketEdit
        {
            CardNumber = ticket.CardEntered,
            AccountNo = ticket.AccountEntered,
            TransactionDate = ticket.TransactionDate,
            TraceNo = ticket.TraceEntered,
            AccountName = ticket.AccountName,
            MerchantName = ticket.MerchantName,
            Amount = ticket.Amount?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? ""
        };
        _editError = null;
        StateHasChanged();
    }

    private void CloseEditDialog()
    {
        _editing = null;
        _editModel = null;
        _editError = null;
        StateHasChanged();
    }

    private async Task SaveEditAsync()
    {
        if (_editing == null || _editModel == null || _editBusy) return;
        _editBusy = true;
        _editError = null;
        _submitMessage = null;
        StateHasChanged();
        try
        {
            var id = _editing.Id;
            _editError = await TicketSvc.UpdateEnteredFieldsAsync(id, _editModel);
            if (_editError == null)
            {
                CloseEditDialog();
                await LoadAsync();
                await SelectAsync(_tickets.FirstOrDefault(t => t.Id == id), toggle: false);
                _submitMessage = $"Ticket #{_editNumber} updated.";
            }
        }
        catch (Exception ex)
        {
            _editError = $"Edit failed: {ex.Message}";
        }
        finally
        {
            _editBusy = false;
            StateHasChanged();
        }
    }
}
