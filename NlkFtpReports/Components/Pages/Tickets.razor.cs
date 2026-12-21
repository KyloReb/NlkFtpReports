using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Components.Pages;

public partial class Tickets
{
    [Inject] private TicketService TicketSvc { get; set; } = null!;
    [Inject] private IJSRuntime JS { get; set; } = null!;
    [Inject] private NavigationManager Nav { get; set; } = null!;

    private List<TicketRecord> _tickets = new();
    private TicketRecord? _selected;
    private long? _expandedTicketId;
    private List<TicketEvidence> _evidences = new();
    private readonly HashSet<string> _expandedRawLines = new(StringComparer.OrdinalIgnoreCase);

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

    private string _statusFilter = "";
    private string _basisFilter = "";
    private string _search = "";
    private DateTime? _from;
    private DateTime? _to;

    private List<TicketRecord> FilteredTickets
    {
        get
        {
            IEnumerable<TicketRecord> q = _tickets;

            if (!string.IsNullOrWhiteSpace(_statusFilter) &&
                Enum.TryParse<TicketStatus>(_statusFilter, out var status))
                q = q.Where(t => t.Status == status);

            if (!string.IsNullOrWhiteSpace(_basisFilter) &&
                Enum.TryParse<MatchBasis>(_basisFilter, out var basis))
                q = q.Where(t => t.MatchBasis == basis);

            if (_from.HasValue) q = q.Where(t => t.TransactionDate.Date >= _from.Value.Date);
            if (_to.HasValue) q = q.Where(t => t.TransactionDate.Date <= _to.Value.Date);

            if (!string.IsNullOrWhiteSpace(_search))
            {
                var s = _search.Trim();
                q = q.Where(t =>
                    t.CardEntered.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                    t.AccountEntered.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                    t.TraceEntered.Contains(s, StringComparison.OrdinalIgnoreCase) ||
                    t.SourceEntry?.Contains(s, StringComparison.OrdinalIgnoreCase) == true);
            }

            return q.ToList();
        }
    }

    protected override async Task OnInitializedAsync()
    {
        await LoadAsync();
        await ProcessPendingAsync();
    }

    private async Task ProcessPendingAsync()
    {
        var pendingCount = _tickets.Count(t => t.Status == TicketStatus.Pending);
        if (pendingCount == 0) return;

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
        _selectedNumber = ticket == null ? 0 : DisplayNumber(ticket);
        _expandedTicketId = ticket?.Id;
        _evidences = ticket == null ? new() : await TicketSvc.GetEvidencesAsync(ticket.Id);
        _expandedRawLines.Clear();
        _showContext = false;
    }

    private Task Select(TicketRecord ticket) => SelectAsync(ticket);

    /// <summary>1-based row number in the currently displayed table.</summary>
    private int DisplayNumber(TicketRecord ticket) =>
        FilteredTickets.FindIndex(t => t.Id == ticket.Id) + 1;

    private static string StatusLabel(TicketStatus status) => status switch
    {
        TicketStatus.Pending => "Pending",
        TicketStatus.Verified => "Verified",
        TicketStatus.NeedsReview => "Needs review",
        TicketStatus.NotFound => "Not found",
        _ => "Failed"
    };

    private static string StatusClass(TicketStatus status) => status switch
    {
        TicketStatus.Pending => "pending",
        TicketStatus.Verified => "ok",
        TicketStatus.NeedsReview => "warn",
        TicketStatus.NotFound => "missing",
        _ => "fail"
    };

    private static string LineKey(TicketEvidence evidence) =>
        evidence.SourceEntry + "|" + evidence.LineNumber;

    private void ToggleRaw(TicketEvidence evidence)
    {
        var key = LineKey(evidence);
        if (!_expandedRawLines.Add(key)) _expandedRawLines.Remove(key);
    }

    private static TransactionRow? ParseRow(string? line) =>
        !string.IsNullOrWhiteSpace(line) && TransactionRowParser.TryParse(line, out var row)
            ? row
            : null;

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
        sb.AppendLine("Id,Submitted,Card,Account,TransactionDate,Trace,Status,MatchBasis,Confidence,ReviewReason,LineNumber,SourceArchive,SourceEntry,MatchedLine,EntryHash");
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
                Csv(t.EntryHash ?? "")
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

    private async Task DeleteAsync(long id)
    {
        await TicketSvc.DeleteAsync(id);
        if (_selected?.Id == id) await SelectAsync(null);
        await LoadAsync();
    }
}
