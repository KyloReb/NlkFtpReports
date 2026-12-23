using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// Single definition of the tickets-page filters. The date range can be
/// applied to either the transaction date or the local submission date.
/// </summary>
public static class TicketFilters
{
    public static List<TicketRecord> Apply(
        IEnumerable<TicketRecord> tickets,
        string statusFilter,
        string basisFilter,
        DateTime? from,
        DateTime? to,
        string search,
        string dateBasis,
        bool hideProcessed = false,
        bool showNotFound = false)
    {
        IEnumerable<TicketRecord> query = tickets;

        if (hideProcessed)
            query = query.Where(t => !t.BssProcessed);

        if (!showNotFound)
            query = query.Where(t => t.Status != TicketStatus.NotFound);

        if (!string.IsNullOrWhiteSpace(statusFilter) &&
            Enum.TryParse<TicketStatus>(statusFilter, out var status))
            query = query.Where(t => t.Status == status);

        if (!string.IsNullOrWhiteSpace(basisFilter) &&
            Enum.TryParse<MatchBasis>(basisFilter, out var basis))
            query = query.Where(t => t.MatchBasis == basis);

        if (from.HasValue || to.HasValue)
        {
            query = query.Where(t =>
            {
                var day = dateBasis == "txdate"
                    ? t.TransactionDate.Date
                    : t.SubmittedAtUtc.ToLocalTime().Date;
                return (!from.HasValue || day >= from.Value.Date) &&
                       (!to.HasValue || day <= to.Value.Date);
            });
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            query = query.Where(t =>
                t.CardEntered.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                t.AccountEntered.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                t.TraceEntered.Contains(text, StringComparison.OrdinalIgnoreCase) ||
                t.SourceEntry?.Contains(text, StringComparison.OrdinalIgnoreCase) == true);
        }

        return query.ToList();
    }
}
