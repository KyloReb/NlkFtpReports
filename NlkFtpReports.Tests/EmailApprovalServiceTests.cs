using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class EmailApprovalServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nlk-approval-" + Guid.NewGuid().ToString("N"));
    private readonly TicketDb _db;
    private readonly EmailApprovalService _approval;

    public EmailApprovalServiceTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new TicketDb(Options.Create(new NlkFtpSettings
        {
            TicketDbPath = Path.Combine(_dir, "tickets.db"),
            TicketDateWindowDays = 3
        }));
        var settings = Options.Create(new NlkFtpSettings
        {
            TicketDateWindowDays = 3,
            AutoOpenPatterns = new List<AutoOpenPattern>()
        });
        var archive = new FakeArchive(new Dictionary<string, string>
        {
            ["NLK_REPORTS_EMV/TXT/DATR_12-15-2026.TXT"] =
                "            12/15/2026 11:54:22   275809  001234  001234    CWD   " +
                "003400555554      4895041601856812         1,250.00          20.00\n"
        });
        var verification = new TicketVerificationService(archive, settings,
            NullLogger<TicketVerificationService>.Instance);
        var tickets = new TicketService(_db, verification, NullLogger<TicketService>.Instance,
            settings, archive,
            new ComplaintSheetService(NullLogger<ComplaintSheetService>.Instance),
            new BinService(NullLogger<BinService>.Instance,
                new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()),
            new BssCompareState());
        _approval = new EmailApprovalService(_db, tickets);
    }

    [Fact]
    public async Task ApproveCreatesExactlyOneVerifiedTicketAndCannotRunTwice()
    {
        await SeedSubmission();

        var first = await _approval.ApproveAsync("<approve-1>");
        Assert.True(first.Ok, first.Error);
        Assert.NotNull(first.TicketId);
        Assert.Equal(1, await _db.CountAsync());
        var submission = await _db.GetEmailSubmissionAsync("<approve-1>");
        Assert.Equal("Approved", submission!.Status);
        Assert.Equal(first.TicketId, submission.TicketId);
        Assert.NotNull(submission.ReviewedAtUtc);

        var second = await _approval.ApproveAsync("<approve-1>");
        Assert.False(second.Ok);
        Assert.Equal(1, await _db.CountAsync());
    }

    [Fact]
    public async Task ApproveWithInvalidFieldsLeavesAwaitingReviewAndNoTicket()
    {
        await _db.InsertEmailSubmissionAsync(new EmailSubmissionRecord
        {
            MessageId = "<approve-2>", Sender = "client@example.com",
            Status = "AwaitingReview", DerivedJson = "{}",
            CreatedUtc = DateTime.UtcNow, UpdatedUtc = DateTime.UtcNow
        });

        var result = await _approval.ApproveAsync("<approve-2>");

        Assert.False(result.Ok);
        Assert.Equal("AwaitingReview", (await _db.GetEmailSubmissionAsync("<approve-2>"))!.Status);
        Assert.Equal(0, await _db.CountAsync());
    }

    [Fact]
    public async Task ApproveRequiresMerchantNameForUnlistedSender()
    {
        await _db.InsertEmailSubmissionAsync(new EmailSubmissionRecord
        {
            MessageId = "<approve-3>", Sender = "stranger@example.com",
            Status = "AwaitingReview", MerchantName = null,
            DerivedJson = System.Text.Json.JsonSerializer.Serialize(new TicketSubmitItem
            {
                CardNumber = "4895041601856812",
                Date = new DateTime(2026, 12, 15),
                MerchantName = ""
            }),
            CreatedUtc = DateTime.UtcNow, UpdatedUtc = DateTime.UtcNow
        });

        var result = await _approval.ApproveAsync("<approve-3>");

        Assert.False(result.Ok);
        Assert.Contains("Merchant", result.Error);
        Assert.Equal("AwaitingReview", (await _db.GetEmailSubmissionAsync("<approve-3>"))!.Status);
        Assert.Equal(0, await _db.CountAsync());
    }

    [Fact]
    public async Task ApproveNormalizesPastedIdentifiersToDigits()
    {
        await _db.InsertEmailSubmissionAsync(new EmailSubmissionRecord
        {
            MessageId = "<approve-4>", Sender = "client@example.com",
            Status = "AwaitingReview", MerchantName = "DCCCO",
            DerivedJson = System.Text.Json.JsonSerializer.Serialize(new TicketSubmitItem
            {
                CardNumber = "6029 1491 6417 7809",
                AccountNo = "999888 777666",
                TraceNo = "999 999",
                Date = new DateTime(2026, 12, 15),
                Amount = "1,250.00",
                MerchantName = "DCCCO"
            }),
            CreatedUtc = DateTime.UtcNow, UpdatedUtc = DateTime.UtcNow
        });

        var result = await _approval.ApproveAsync("<approve-4>");

        Assert.True(result.Ok, result.Error);
        var ticket = await _db.GetAsync(result.TicketId!.Value);
        Assert.Equal("6029149164177809", ticket!.CardEntered);
        Assert.Equal("999888777666", ticket.AccountEntered);
        Assert.Equal("999999", ticket.TraceEntered);
    }

    [Fact]
    public async Task RejectRecordsNoteAndCreatesNoTicket()
    {
        await SeedSubmission();

        var result = await _approval.RejectAsync("<approve-1>", "Duplicate of earlier complaint");

        Assert.True(result.Ok);
        var submission = await _db.GetEmailSubmissionAsync("<approve-1>");
        Assert.Equal("Rejected", submission!.Status);
        Assert.Equal("Duplicate of earlier complaint", submission.ReviewNote);
        Assert.Equal(0, await _db.CountAsync());
    }

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private Task SeedSubmission() => _db.InsertEmailSubmissionAsync(new EmailSubmissionRecord
    {
        MessageId = "<approve-1>",
        Sender = "client@example.com",
        Subject = "Disputed debit",
        Status = "AwaitingReview",
        MerchantName = "DCCCO",
        DerivedJson = System.Text.Json.JsonSerializer.Serialize(new TicketSubmitItem
        {
            CardNumber = "4895041601856812",
            AccountNo = "003400555554",
            TraceNo = "001234",
            Date = new DateTime(2026, 12, 15),
            Amount = "1,250.00",
            AccountName = "REDACTED CARDHOLDER",
            MerchantName = "DCCCO"
        }),
        CreatedUtc = DateTime.UtcNow,
        UpdatedUtc = DateTime.UtcNow
    });

    private sealed class FakeArchive : IArchiveService
    {
        private readonly Dictionary<string, string> _texts;
        public FakeArchive(Dictionary<string, string> texts) => _texts = texts;

        public Task<List<RarPackageInfo>> ScanDirectoryAsync(string directoryPath) =>
            Task.FromResult(new List<RarPackageInfo>
            {
                new("NLK_REPORTS_EMV_12-15-2026.rar", @"C:\fake\NLK_REPORTS_EMV_12-15-2026.rar",
                    "", 1, new DateTime(2026, 12, 15))
            });
        public Task<List<RarEntryInfo>?> ListEntriesAsync(string filePath) =>
            Task.FromResult<List<RarEntryInfo>?>(null);
        public Task<string?> ReadTextEntryAsync(string filePath, string entryKey) =>
            Task.FromResult<string?>(null);
        public Task<Dictionary<string, string>?> ReadMatchingTextEntriesAsync(
            string filePath, IEnumerable<string> nameMasks) =>
            Task.FromResult<Dictionary<string, string>?>(_texts);
    }
}
