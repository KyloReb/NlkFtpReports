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

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("../evil.png", false)]
    [InlineData(@"sub\evil.png", false)]
    [InlineData("shot.jpg", false)]
    [InlineData("..evil.png", false)]
    [InlineData("DCCCO_PAYABLE_01_12282026.png", true)]
    [InlineData("ABC Bank Ltd_PAYABLE_01_12282026.png", true)]
    [InlineData("A&B_REVERSAL_02_12282026.png", true)]
    public void IsSafeFileName_RejectsUnsafeNames(string? name, bool expected)
        => Assert.Equal(expected, BssScreenshotStore.IsSafeFileName(name));

    [Fact]
    public void IsPng_RejectsNonPngBytes()
    {
        Assert.False(BssScreenshotStore.IsPng(new byte[] { 1, 2, 3, 4 }));
        Assert.True(BssScreenshotStore.IsPng(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));
    }

    [Fact]
    public async Task SaveAsync_OverwritesPreviousScreenshotForSameTicket()
    {
        var dir = Path.Combine(Path.GetTempPath(), "nlk-shots-" + Guid.NewGuid().ToString("N"));
        try
        {
            var first = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1 };
            var second = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 2 };
            var stored = await BssScreenshotStore.SaveAsync(dir, 42, "DCCCO_PAYABLE_01_12282026.png", first);
            Assert.Equal("42.png", stored);
            stored = await BssScreenshotStore.SaveAsync(dir, 42, "DCCCO_REVERSAL_02_12282026.png", second);
            Assert.Equal("42.png", stored);
            Assert.Equal(second, await File.ReadAllBytesAsync(BssScreenshotStore.ResolvePath(dir, stored)!));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    [Fact]
    public void ResolvePath_RejectsTraversalName()
    {
        Assert.Null(BssScreenshotStore.ResolvePath("C:\\data", "../evil.png"));
    }
}
