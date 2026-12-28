using Microsoft.Extensions.Options;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class TicketScreenshotTests
{
    private static (TicketDb Db, string Path) CreateTempDb()
    {
        var path = Path.Combine(Path.GetTempPath(), "nlk-shot-" + Guid.NewGuid().ToString("N") + ".db");
        var db = new TicketDb(Options.Create(new NlkFtpSettings { TicketDbPath = path }));
        return (db, path);
    }

    private static void DeleteTempDb(string path)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var file = path + suffix;
            if (File.Exists(file)) File.Delete(file);
        }
    }

    private static async Task<long> SeedTicketAsync(TicketDb db)
    {
        var ticket = new TicketRecord
        {
            BatchId = "batch",
            SubmittedAtUtc = DateTime.UtcNow,
            TransactionDate = new DateTime(2026, 12, 28),
            Status = TicketStatus.Verified
        };
        return await db.InsertAsync(ticket);
    }

    [Fact]
    public async Task SetBssScreenshotAsync_PersistsAndReloadsFilename()
    {
        var (db, path) = CreateTempDb();
        try
        {
            var id = await SeedTicketAsync(db);
            Assert.True(await db.SetBssScreenshotAsync(id, "123_DCCCO_PAYABLE_01_12282026.png"));

            var reloaded = await db.GetAsync(id);
            Assert.Equal("123_DCCCO_PAYABLE_01_12282026.png", reloaded!.BssScreenshot);
        }
        finally
        {
            db.Dispose();
            DeleteTempDb(path);
        }
    }

    [Fact]
    public async Task SetBssScreenshotAsync_ReturnsFalseForMissingTicket()
    {
        var (db, path) = CreateTempDb();
        try
        {
            Assert.False(await db.SetBssScreenshotAsync(999999, "123_DCCCO_PAYABLE_01_12282026.png"));
        }
        finally
        {
            db.Dispose();
            DeleteTempDb(path);
        }
    }
}
