using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// Ordering and stepping rules for the BSS compare overlay. Only tickets that
/// are not yet marked processed take part in Prev/Next and the position count.
/// </summary>
public static class BssCompareQueue
{
    public static List<TicketRecord> Remaining(IEnumerable<TicketRecord> tickets, bool showNotFound = false) =>
        tickets.Where(t => !t.BssProcessed &&
                           (showNotFound || t.Status != TicketStatus.NotFound))
            .OrderByDescending(t => t.TransactionDate)
            .ThenByDescending(t => t.Id)
            .ToList();

    /// <summary>
    /// Resolves the target for a Prev/Next step. When the current ticket is no
    /// longer in the remaining queue (for example, it was just marked
    /// processed), stepping starts from the first remaining ticket.
    /// </summary>
    public static TicketRecord? Step(IReadOnlyList<TicketRecord> remaining, long currentTicketId, int delta)
    {
        if (remaining.Count == 0) return null;

        var index = currentTicketId > 0 ? IndexOf(remaining, currentTicketId) : -1;
        if (index < 0) return remaining[0];

        var next = index + (delta >= 0 ? 1 : -1);
        return next >= 0 && next < remaining.Count ? remaining[next] : remaining[index];
    }

    public static int Position(IReadOnlyList<TicketRecord> remaining, long ticketId) =>
        ticketId > 0 ? IndexOf(remaining, ticketId) + 1 : 0;

    private static int IndexOf(IReadOnlyList<TicketRecord> list, long id)
    {
        for (var i = 0; i < list.Count; i++)
            if (list[i].Id == id) return i;
        return -1;
    }
}
