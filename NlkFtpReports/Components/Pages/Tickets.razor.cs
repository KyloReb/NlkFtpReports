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
    private bool _loading = true;
    private bool _busy;
    private bool _showContext;
    private string? _loadError;
    private string? _submitMessage;
    private bool _ticketDialogOpen;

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

    protected override async Task OnInitializedAsync() => await LoadAsync();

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
        _selected = _tickets.FirstOrDefault();
    }

    private void Select(TicketRecord ticket)
    {
        _selected = ticket;
        _showContext = false;
    }

    private static string Mask(string value) =>
        value.Any(ch => "*xX•●?".Contains(ch))
            ? value
            : IdentifierNormalizer.Mask(value);

    private static string StatusLabel(TicketStatus status) => status switch
    {
        TicketStatus.Verified => "Verified",
        TicketStatus.NeedsReview => "Needs review",
        TicketStatus.NotFound => "Not found",
        _ => "Failed"
    };

    private static string StatusClass(TicketStatus status) => status switch
    {
        TicketStatus.Verified => "ok",
        TicketStatus.NeedsReview => "warn",
        TicketStatus.NotFound => "missing",
        _ => "fail"
    };

    private static string ReviewNote(TicketRecord t) => t.ReviewReason switch
    {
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

    private MarkupString HighlightedLine(string line)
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

    private async Task OpenInViewerAsync()
    {
        if (_selected == null ||
            string.IsNullOrWhiteSpace(_selected.SourceArchive) ||
            string.IsNullOrWhiteSpace(_selected.SourceEntry)) return;

        var url = "/?archive=" + Uri.EscapeDataString(_selected.SourceArchive) +
                  "&entry=" + Uri.EscapeDataString(_selected.SourceEntry) +
                  "&line=" + _selected.LineNumber;
        Nav.NavigateTo(url);
    }

    private async Task CopyEvidenceAsync()
    {
        if (_selected == null) return;

        var sb = new StringBuilder();
        sb.AppendLine($"Ticket #{_selected.Id} — {_selected.Status} ({_selected.MatchBasis}, {_selected.Confidence})");
        sb.AppendLine($"Source: {_selected.SourceArchive} > {_selected.SourceEntry}");
        if (_selected.LineNumber > 0) sb.AppendLine($"Line: {_selected.LineNumber}");
        if (!string.IsNullOrWhiteSpace(_selected.HeaderLine)) sb.AppendLine(_selected.HeaderLine);
        if (!string.IsNullOrWhiteSpace(_selected.MatchedLine)) sb.AppendLine(_selected.MatchedLine);
        if (!string.IsNullOrWhiteSpace(_selected.EntryHash)) sb.AppendLine($"SHA-256: {_selected.EntryHash}");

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
                Csv(Mask(t.CardEntered)),
                Csv(Mask(t.AccountEntered)),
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
            _selected = _tickets.FirstOrDefault(t => t.Id == id);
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
        if (_selected?.Id == id) _selected = null;
        await LoadAsync();
    }
}
