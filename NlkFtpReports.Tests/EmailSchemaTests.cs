using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class EmailSchemaTests
{
    [Fact]
    public async Task EmailTablesAreCreatedAdditivelyWithoutTouchingExistingTickets()
    {
        var path = TempDbPath();
        try
        {
            using var db = new TicketDb(Options.Create(new NlkFtpSettings { TicketDbPath = path }));
            var ticketId = await db.InsertAsync(new TicketRecord
            {
                BatchId = "batch",
                SubmittedAtUtc = DateTime.UtcNow,
                TransactionDate = new DateTime(2026, 12, 23),
                Status = TicketStatus.Verified
            });

            var tables = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = new SqliteConnection($"Data Source={path};Pooling=false"))
            {
                cmd.Open();
                using var list = cmd.CreateCommand();
                list.CommandText = "SELECT Name FROM sqlite_master WHERE Type='table'";
                using var reader = list.ExecuteReader();
                while (reader.Read()) tables.Add(reader.GetString(0));
            }

            Assert.Contains("Tickets", tables);
            Assert.Contains("EmailSubmissions", tables);
            Assert.Contains("EmailAttachments", tables);
            Assert.Contains("EmailPollRuns", tables);
            Assert.Contains("EmailInboxDeadLetters", tables);
            Assert.Contains("InboxLease", tables);
            Assert.NotNull(await db.GetAsync(ticketId));
        }
        finally
        {
            DeleteDb(path);
        }
    }

    [Fact]
    public async Task MessageIdPrimaryKeyPreventsDuplicateSubmissions()
    {
        var path = TempDbPath();
        try
        {
            using var db = new TicketDb(Options.Create(new NlkFtpSettings { TicketDbPath = path }));
            var submission = new EmailSubmissionRecord
            {
                MessageId = "<abc@example.com>",
                Sender = "atmcentercards@dccco.coop",
                Status = "AwaitingReview",
                CreatedUtc = DateTime.UtcNow,
                UpdatedUtc = DateTime.UtcNow
            };

            Assert.True(await db.InsertEmailSubmissionAsync(submission));
            Assert.False(await db.InsertEmailSubmissionAsync(submission));
            Assert.Equal("AwaitingReview", (await db.GetEmailSubmissionAsync("<abc@example.com>"))!.Status);
        }
        finally
        {
            DeleteDb(path);
        }
    }

    [Fact]
    public async Task EmailAttachmentsRoundTripByMessageId()
    {
        var path = TempDbPath();
        try
        {
            using var db = new TicketDb(Options.Create(new NlkFtpSettings { TicketDbPath = path }));
            await db.InsertEmailAttachmentAsync(new EmailAttachmentRecord
            {
                MessageId = "<m1>", FileName = "card.png", ContentType = "image/png",
                Bytes = 10, StoredPath = @"Data\email-attachments\x\1-card.png", Sha256 = "ABC", IsImage = true
            });
            await db.InsertEmailAttachmentAsync(new EmailAttachmentRecord
            {
                MessageId = "<m1>", FileName = "shot.png", ContentType = "image/png",
                Bytes = 20, StoredPath = @"Data\email-attachments\x\2-shot.png", Sha256 = "DEF", IsImage = true
            });

            var rows = await db.ListEmailAttachmentsAsync("<m1>");
            Assert.Equal(2, rows.Count);
            Assert.Contains(rows, r => r.FileName == "card.png" && r.IsImage);
            Assert.Empty(await db.ListEmailAttachmentsAsync("<other>"));
        }
        finally
        {
            DeleteDb(path);
        }
    }

    private static string TempDbPath() =>
        Path.Combine(Path.GetTempPath(), "nlk-email-schema-" + Guid.NewGuid().ToString("N") + ".db");

    private static void DeleteDb(string path)
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var file = path + suffix;
            if (File.Exists(file)) File.Delete(file);
        }
    }
}
