using Microsoft.Extensions.Options;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class TicketDbCountTests
{
    private static TicketRecord NewTicket(int dailyNumber, bool processed = false) => new()
    {
        BatchId = "batch",
        SubmittedAtUtc = DateTime.UtcNow,
        DailyNumber = dailyNumber,
        TransactionDate = new DateTime(2026, 12, 22),
        Status = TicketStatus.Verified,
        BssProcessed = processed
    };

    [Fact]
    public async Task MerchantNameRoundTripsThroughDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), "nlk-merchant-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            using var db = new TicketDb(Options.Create(new NlkFtpSettings { TicketDbPath = path }));
            var ticket = NewTicket(1);
            ticket.MerchantName = "Cavite APC Lending Company Inc.";
            var id = await db.InsertAsync(ticket);

            var loaded = await db.GetAsync(id);
            Assert.NotNull(loaded);
            Assert.Equal("Cavite APC Lending Company Inc.", loaded!.MerchantName);

            loaded.MerchantName = "Updated Merchant";
            await db.UpdateAsync(loaded);
            Assert.Equal("Updated Merchant", (await db.GetAsync(id))!.MerchantName);
        }
        finally
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var file = path + suffix;
                if (File.Exists(file)) File.Delete(file);
            }
        }
    }

    [Fact]
    public async Task UnprocessedCountTracksProcessedFlagAndNotFound()
    {
        var path = Path.Combine(Path.GetTempPath(), "nlk-count-" + Guid.NewGuid().ToString("N") + ".db");
        try
        {
            using var db = new TicketDb(Options.Create(new NlkFtpSettings { TicketDbPath = path }));
            Assert.Equal(0, await db.CountAsync());
            Assert.Equal(0, await db.UnprocessedCountAsync());
            Assert.Equal(0, await db.ProcessedCountAsync());

            var a = await db.InsertAsync(NewTicket(1));
            await db.InsertAsync(NewTicket(2));
            await db.InsertAsync(NewTicket(3, processed: true));
            var notFound = NewTicket(4);
            notFound.Status = TicketStatus.NotFound;
            await db.InsertAsync(notFound);

            Assert.Equal(4, await db.CountAsync());
            Assert.Equal(1, await db.ProcessedCountAsync());
            Assert.Equal(2, await db.UnprocessedCountAsync());
            Assert.Equal(3, await db.UnprocessedCountAsync(includeNotFound: true));

            await db.SetBssProcessedAsync(a, true);
            Assert.Equal(1, await db.UnprocessedCountAsync());
            Assert.Equal(2, await db.ProcessedCountAsync());

            await db.SetBssProcessedAsync(a, false);
            Assert.Equal(2, await db.UnprocessedCountAsync());
        }
        finally
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                var file = path + suffix;
                if (File.Exists(file)) File.Delete(file);
            }
        }
    }
}
