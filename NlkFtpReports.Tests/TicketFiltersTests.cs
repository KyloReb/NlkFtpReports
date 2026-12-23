using NlkFtpReports.Models;
using NlkFtpReports.Services;
using Xunit;

namespace NlkFtpReports.Tests;

public class TicketFiltersTests
{
    private static readonly List<TicketRecord> Tickets = new()
    {
        new()
        {
            Id = 1, Status = TicketStatus.Verified, MatchBasis = MatchBasis.Card,
            SubmittedAtUtc = new DateTime(2026, 12, 22, 8, 0, 0, DateTimeKind.Local),
            TransactionDate = new DateTime(2026, 12, 15),
            CardEntered = "1111222233334444"
        },
        new()
        {
            Id = 2, Status = TicketStatus.NotFound, MatchBasis = MatchBasis.Account,
            SubmittedAtUtc = new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Local),
            TransactionDate = new DateTime(2026, 12, 22),
            AccountEntered = "9999999999"
        }
    };

    private static List<TicketRecord> Filter(string basis) =>
        TicketFilters.Apply(Tickets, "", "", new DateTime(2026, 12, 22),
            new DateTime(2026, 12, 22), "", basis, showNotFound: true);

    [Fact]
    public void SubmittedDateBasisUsesSubmissionTime() =>
        Assert.Equal(new[] { 1L }, Filter("submitted").Select(t => t.Id));

    [Fact]
    public void TransactionDateBasisUsesTransactionDate() =>
        Assert.Equal(new[] { 2L }, Filter("txdate").Select(t => t.Id));

    [Fact]
    public void ClearRangeReturnsAllTicketsWhenNotFoundShown() =>
        Assert.Equal(2, TicketFilters.Apply(Tickets, "", "", null, null, "", "submitted",
            showNotFound: true).Count);

    [Fact]
    public void HideNotFoundByDefault()
    {
        var result = TicketFilters.Apply(Tickets, "", "", null, null, "", "submitted");
        Assert.Equal(new[] { 1L }, result.Select(t => t.Id));
    }

    [Fact]
    public void HideProcessedExcludesOnlyProcessedTickets()
    {
        var tickets = new List<TicketRecord>(Tickets);
        tickets[0].BssProcessed = true;
        var result = TicketFilters.Apply(tickets, "", "", null, null, "", "txdate",
            hideProcessed: true, showNotFound: true);
        Assert.Equal(new[] { 2L }, result.Select(t => t.Id));
    }
}
