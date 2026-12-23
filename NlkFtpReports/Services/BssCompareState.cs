using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>BSS Dispute Inquiry lookup values for one ticket.</summary>
public sealed record BssCompareSnapshot(
    long TicketId,
    int DailyNumber,
    string Status,
    string Date,
    string Card,
    string Account,
    string Trace,
    DateTime UpdatedAtUtc,
    string Remarks = "",
    bool Processed = false,
    string Amount = "",
    bool HasReversal = false);

/// <summary>
/// Holds the lookup values for the ticket currently selected in the UI so a
/// desktop overlay can poll them over the LAN without a file share.
/// </summary>
public sealed class BssCompareState
{
    private readonly object _gate = new();
    private BssCompareSnapshot? _current;
    private bool _showNotFound;

    public BssCompareSnapshot? Current
    {
        get { lock (_gate) return _current; }
    }

    /// <summary>When set, Not found tickets join the overlay rotation and navbar count.</summary>
    public bool ShowNotFound
    {
        get { lock (_gate) return _showNotFound; }
    }

    /// <summary>Raised when the Show not found preference changes.</summary>
    public static event Action<bool>? ShowNotFoundChanged;

    public bool SetShowNotFound(bool show)
    {
        lock (_gate) _showNotFound = show;
        ShowNotFoundChanged?.Invoke(show);
        return show;
    }

    public BssCompareSnapshot Set(TicketRecord? ticket, TransactionRow? matchedRow)
    {
        var fields = TicketEvidencePresenter.BssFields(ticket, matchedRow);
        var snapshot = new BssCompareSnapshot(
            ticket?.Id ?? 0,
            ticket?.DailyNumber ?? 0,
            ticket?.Status.ToString() ?? "",
            fields.Date,
            fields.Card,
            fields.Account,
            fields.Trace,
            DateTime.UtcNow,
            ticket?.Remarks ?? "",
            ticket?.BssProcessed ?? false,
            fields.Amount,
            ticket?.HasReversal ?? false);

        lock (_gate) _current = snapshot;
        return snapshot;
    }

    /// <summary>Refreshes the remark on the current snapshot after classification.</summary>
    public BssCompareSnapshot? SetRemarks(string remarks)
    {
        lock (_gate)
        {
            if (_current == null) return null;
            _current = _current with { Remarks = remarks, UpdatedAtUtc = DateTime.UtcNow };
            return _current;
        }
    }

    /// <summary>Refreshes the processed flag on the current snapshot.</summary>
    public BssCompareSnapshot? SetProcessed(bool processed)
    {
        lock (_gate)
        {
            if (_current == null) return null;
            _current = _current with { Processed = processed, UpdatedAtUtc = DateTime.UtcNow };
            return _current;
        }
    }
}
