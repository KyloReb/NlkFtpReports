using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NlkFtpReports.Components.Pages;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class SameDayTicketTests
{
    [Fact]
    public async Task VerifyAsync_WhenTicketDateIsToday_ReturnsAwaitingReports()
    {
        var verification = new TicketVerificationService(
            new EmptyArchive(),
            Options.Create(new NlkFtpSettings { TicketDateWindowDays = 3 }),
            NullLogger<TicketVerificationService>.Instance);

        var result = await verification.VerifyAsync(new TicketSubmitItem
        {
            CardNumber = "4748443970011707",
            Date = DateTime.Today
        });

        Assert.Equal(TicketStatus.NotFound, result.Status);
        Assert.Equal("AwaitingReports", result.ReviewReason);
    }

    [Fact]
    public async Task VerifyAsync_WhenTicketDateIsYesterday_StillReturnsCardNotFound()
    {
        var verification = new TicketVerificationService(
            new EmptyArchive(),
            Options.Create(new NlkFtpSettings { TicketDateWindowDays = 3 }),
            NullLogger<TicketVerificationService>.Instance);

        var result = await verification.VerifyAsync(new TicketSubmitItem
        {
            CardNumber = "4748443970011707",
            Date = DateTime.Today.AddDays(-1)
        });

        Assert.Equal(TicketStatus.NotFound, result.Status);
        Assert.Equal("CardNotFound", result.ReviewReason);
    }

    [Fact]
    public void FindingsAndRemarks_ExplainNextDayReports()
    {
        var ticket = new TicketRecord
        {
            Status = TicketStatus.NotFound,
            ReviewReason = "AwaitingReports",
            TransactionDate = DateTime.Today
        };

        var row = ComplaintSheetRow.FromTicket(ticket, Array.Empty<TicketEvidence>(),
            new BinService(NullLogger<BinService>.Instance,
                new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()), "");
        Assert.Equal("for next-day report", row[8]);
        Assert.Contains("For next-day report", Tickets.ReviewMarkup(ticket).Value);
    }

    private sealed class EmptyArchive : IArchiveService
    {
        public Task<List<RarPackageInfo>> ScanDirectoryAsync(string directoryPath) =>
            Task.FromResult(new List<RarPackageInfo>());
        public Task<List<RarEntryInfo>?> ListEntriesAsync(string filePath) =>
            Task.FromResult<List<RarEntryInfo>?>(null);
        public Task<string?> ReadTextEntryAsync(string filePath, string entryKey) =>
            Task.FromResult<string?>(null);
        public Task<Dictionary<string, string>?> ReadMatchingTextEntriesAsync(
            string filePath, IEnumerable<string> nameMasks) =>
            Task.FromResult<Dictionary<string, string>?>(null);
    }
}
