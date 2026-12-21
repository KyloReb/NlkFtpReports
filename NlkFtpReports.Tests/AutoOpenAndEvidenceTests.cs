using Microsoft.Extensions.Options;
using NlkFtpReports.Models;
using NlkFtpReports.Services;
using Xunit;

namespace NlkFtpReports.Tests;

public class AutoOpenPatternMatcherTests
{
    private static readonly AutoOpenPattern Emv = new()
    {
        Folder = "NLK_REPORTS_EMV",
        SubFolder = "TXT",
        Prefixes = new[] { "DATR", "DREJ", "DUNR", "DABN" }
    };

    [Fact]
    public void MatchesFolderSubFolderAndPrefix() =>
        Assert.True(AutoOpenPatternMatcher.Matches(
            @"NLK_Reports_01-01-2026\NLK_REPORTS_EMV_01-01-2026\TXT\DATR_01-01-2026.TXT", Emv));

    [Fact]
    public void RequiresSubFolder() =>
        Assert.False(AutoOpenPatternMatcher.Matches(
            @"NLK_Reports_01-01-2026\NLK_REPORTS_EMV_01-01-2026\OTHER\DATR_01-01-2026.TXT", Emv));

    [Fact]
    public void RequiresPrefix() =>
        Assert.False(AutoOpenPatternMatcher.Matches(
            @"NLK_Reports_01-01-2026\NLK_REPORTS_EMV_01-01-2026\TXT\IBFT_01-01-2026.TXT", Emv));

    [Fact]
    public void IsDefaultChecksAllPatterns()
    {
        var sale = new AutoOpenPattern
        {
            Folder = "SALE_POS",
            Prefixes = new[] { "DATR_GHL", "DREJ" }
        };
        Assert.True(AutoOpenPatternMatcher.IsDefault(@"archive\SALE_POS\DATR_GHL_x.TXT", new[] { Emv, sale }));
        Assert.False(AutoOpenPatternMatcher.IsDefault(@"archive\OTHER\DATR_x.TXT", new[] { Emv, sale }));
    }
}

public class TicketEvidenceStoreTests
{
    [Fact]
    public async Task StoresAndReadsAllEvidences()
    {
        var dbPath = Path.Combine(Path.GetTempPath(),
            "nlk-evidence-test-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            var settings = Options.Create(new NlkFtpSettings { TicketDbPath = dbPath });
            using var db = new TicketDb(settings);

            var ticket = new TicketRecord
            {
                BatchId = "batch",
                SubmittedAtUtc = DateTime.UtcNow,
                TransactionDate = new DateTime(2026, 1, 1),
                Status = TicketStatus.Verified
            };
            ticket.Status = TicketStatus.Pending;
            ticket.HasReversal = true;
            ticket.DailyNumber = 7;
            await db.InsertAsync(ticket);
            Assert.Equal(1, await db.CountAsync());
            Assert.Single(await db.ListPendingAsync());
            var stored = (await db.GetAsync(ticket.Id))!;
            Assert.True(stored.HasReversal);
            Assert.Equal(7, stored.DailyNumber);
            Assert.Equal(2, await db.NextDailyNumberAsync());

            await db.ReplaceEvidencesAsync(ticket.Id, new[]
            {
                new TicketEvidence { LineNumber = 21, MatchedLine = "row A", IsPrimary = true },
                new TicketEvidence { LineNumber = 44, MatchedLine = "row B" }
            });

            var evidences = await db.GetEvidencesAsync(ticket.Id);
            Assert.Equal(2, evidences.Count);
            Assert.Equal("row A", evidences[0].MatchedLine);
            Assert.True(evidences[0].IsPrimary);
            Assert.Equal("row B", evidences[1].MatchedLine);

            await db.DeleteAsync(ticket.Id);
            Assert.Empty(await db.GetEvidencesAsync(ticket.Id));
            Assert.Equal(0, await db.CountAsync());
        }
        finally
        {
            File.Delete(dbPath);
            File.Delete(dbPath + "-wal");
            File.Delete(dbPath + "-shm");
        }
    }
}
