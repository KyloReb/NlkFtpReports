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
    DateTime UpdatedAtUtc);

/// <summary>
/// Holds the lookup values for the ticket currently selected in the UI so a
/// desktop overlay can poll them over the LAN without a file share.
/// </summary>
public sealed class BssCompareState
{
    private readonly object _gate = new();
    private BssCompareSnapshot? _current;

    public BssCompareSnapshot? Current
    {
        get { lock (_gate) return _current; }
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
            DateTime.UtcNow);

        lock (_gate) _current = snapshot;
        return snapshot;
    }
}
