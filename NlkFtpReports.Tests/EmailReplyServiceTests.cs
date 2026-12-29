using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using MimeKit;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class EmailReplyServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nlk-reply-" + Guid.NewGuid().ToString("N"));
    private readonly TicketDb _db;
    private readonly FakeSmtpSender _sender;
    private readonly EmailReplyService _service;

    public EmailReplyServiceTests()
    {
        Directory.CreateDirectory(_dir);
        _db = new TicketDb(Options.Create(new NlkFtpSettings
        {
            TicketDbPath = Path.Combine(_dir, "tickets.db")
        }));
        var settings = Options.Create(new NlkFtpSettings());
        var tickets = new TicketService(_db,
            new TicketVerificationService(new EmptyArchive(), settings,
                NullLogger<TicketVerificationService>.Instance),
            NullLogger<TicketService>.Instance, settings, new EmptyArchive(),
            new ComplaintSheetService(NullLogger<ComplaintSheetService>.Instance),
            new BinService(NullLogger<BinService>.Instance,
                new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()),
            new BssCompareState());
        _sender = new FakeSmtpSender();
        _service = new EmailReplyService(_db, tickets, _sender,
            new BinService(NullLogger<BinService>.Instance,
                new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build()),
            Options.Create(new EmailSmtpOptions
        {
            Host = "smtp.example.com", Username = "intake@example.com", From = "intake@example.com"
        }));
    }

    [Fact]
    public async Task SendLinksThreadAndRecordsAudit()
    {
        var ticketId = await SeedLinkedTicket();

        var result = await _service.SendAsync(ticketId, "Please check your account.", "Payable");

        Assert.True(result.Ok, result.Error);
        var message = Assert.Single(_sender.Messages);
        Assert.Equal("client@example.com", message.To.Mailboxes.Single().Address);
        Assert.Equal("Re: Disputed debit", message.Subject);
        Assert.Contains("In-Reply-To: <orig-1>", message.ToString());
        Assert.Contains("<orig-1>", message.Headers["References"]);
        Assert.Equal("<smtp-1>", result.MessageId);

        var submission = await _db.GetEmailSubmissionAsync("<orig-1>");
        Assert.NotNull(submission!.ReplySentUtc);
        Assert.Equal("Payable", submission.ReplyTemplate);
        Assert.Equal("<smtp-1>", submission.ReplyMessageId);
        Assert.Equal("client@example.com", submission.ReplyTo);
        Assert.Contains(await _db.GetTicketEventsAsync(ticketId), e => e.Contains("Email reply sent"));
    }

    [Fact]
    public async Task SendWithoutLinkedEmailIsRejected()
    {
        var ticketId = await _db.InsertAsync(new TicketRecord
        {
            BatchId = "b", SubmittedAtUtc = DateTime.UtcNow,
            TransactionDate = new DateTime(2026, 12, 23), Status = TicketStatus.Verified
        });

        var result = await _service.SendAsync(ticketId, "Hello", "Payable");

        Assert.False(result.Ok);
        Assert.Empty(_sender.Messages);
    }

    [Fact]
    public async Task SendAgainRequiresExplicitOverride()
    {
        var ticketId = await SeedLinkedTicket();
        Assert.True((await _service.SendAsync(ticketId, "First", "Payable")).Ok);

        var second = await _service.SendAsync(ticketId, "Second", "Payable");
        Assert.False(second.Ok);
        Assert.Single(_sender.Messages);

        var again = await _service.SendAsync(ticketId, "Second", "Payable", allowResend: true);
        Assert.True(again.Ok);
        Assert.Equal(2, _sender.Messages.Count);
    }

    [Fact]
    public async Task ThreadedReplyUsesOriginalMessageIdForSplitBlocks()
    {
        var ticketId = await SeedLinkedTicket();
        await _db.UpdateEmailSubmissionAsync(new EmailSubmissionRecord
        {
            MessageId = "<orig-1>#2", Sender = "client@example.com",
            Subject = "Disputed debit", Status = "Approved", TicketId = ticketId,
            CreatedUtc = DateTime.UtcNow, UpdatedUtc = DateTime.UtcNow
        });

        Assert.True((await _service.SendAsync(ticketId, "Follow-up", "Payable")).Ok);

        Assert.Contains("In-Reply-To: <orig-1>", _sender.Messages.Single().ToString());
    }

    [Fact]
    public async Task SmtpFailureDoesNotMarkReplySent()
    {
        var ticketId = await SeedLinkedTicket();
        _sender.Fail = true;

        var result = await _service.SendAsync(ticketId, "Hello", "Payable");

        Assert.False(result.Ok);
        Assert.Null((await _db.GetEmailSubmissionAsync("<orig-1>"))!.ReplySentUtc);
    }

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private async Task<long> SeedLinkedTicket()
    {
        var ticketId = await _db.InsertAsync(new TicketRecord
        {
            BatchId = "b", SubmittedAtUtc = DateTime.UtcNow,
            TransactionDate = new DateTime(2026, 12, 23), Status = TicketStatus.Verified,
            BssProcessed = true, Remarks = "Payable", CardEntered = "4162960125860644"
        });
        await _db.InsertEmailSubmissionAsync(new EmailSubmissionRecord
        {
            MessageId = "<orig-1>", Sender = "client@example.com",
            Subject = "Disputed debit", Status = "Approved", TicketId = ticketId,
            CreatedUtc = DateTime.UtcNow, UpdatedUtc = DateTime.UtcNow
        });
        return ticketId;
    }

    private sealed class FakeSmtpSender : IEmailSmtpSender
    {
        public List<MimeMessage> Messages { get; } = new();
        public bool Fail { get; set; }

        public Task<string> SendAsync(MimeMessage message, EmailSmtpOptions options, CancellationToken ct = default)
        {
            if (Fail) throw new IOException("SMTP unavailable.");
            Messages.Add(message);
            return Task.FromResult("<smtp-" + Messages.Count + ">");
        }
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
