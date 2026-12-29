using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class EmailInboxPollerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nlk-poller-" + Guid.NewGuid().ToString("N"));
    private readonly string _dbPath;
    private readonly TicketDb _db;
    private readonly SenderRegistry _senders;

    public EmailInboxPollerTests()
    {
        Directory.CreateDirectory(_dir);
        _dbPath = Path.Combine(_dir, "tickets.db");
        _db = new TicketDb(Options.Create(new NlkFtpSettings { TicketDbPath = _dbPath }));
        var sendersPath = Path.Combine(_dir, "senders.json");
        File.WriteAllText(sendersPath,
            """[{ "Email": "client@example.com", "Merchant": "DCCCO", "Enabled": true }]""");
        _senders = new SenderRegistry(sendersPath);
    }

    [Fact]
    public async Task AllowlistedMessageEntersAwaitingReviewWithImageAndZeroTickets()
    {
        var client = new FakeClient(new[]
        {
            new EmailMessageEnvelope("<m1>", "client@example.com", "Disputed debit",
                DateTime.UtcNow, EmailFixture.Read("plain-text-complaint.txt"), null, null,
                [new EmailAttachmentCandidate("card.png", "image/png", Png)])
        });
        var poller = MakePoller(client);

        var run = await poller.PollOnceAsync();

        Assert.Equal(1, run.Polled);
        Assert.Equal(1, run.New);
        Assert.Equal(0, await _db.CountAsync());
        Assert.Single(client.Seen);
        var submission = await _db.GetEmailSubmissionAsync("<m1>");
        Assert.NotNull(submission);
        Assert.Equal("AwaitingReview", submission!.Status);
        Assert.Equal("DCCCO", submission.MerchantName);
        Assert.Contains("4895041601856812", submission.DerivedJson);
        Assert.Contains("Attached images require operator inspection", submission.ParseWarning);
        var attachments = await _db.ListEmailAttachmentsAsync("<m1>");
        Assert.Single(attachments);
        Assert.True(attachments[0].IsImage);
        Assert.True(File.Exists(attachments[0].StoredPath));
    }

    [Fact]
    public async Task ScreenshotOnlyMessageEntersReviewWithWarning()
    {
        var client = new FakeClient(new[]
        {
            new EmailMessageEnvelope("<m2>", "client@example.com", "See attached",
                DateTime.UtcNow, EmailFixture.Read("screenshot-only.txt"), null, null,
                [new EmailAttachmentCandidate("shot.png", "image/png", Png)])
        });
        var poller = MakePoller(client);

        await poller.PollOnceAsync();

        var submission = await _db.GetEmailSubmissionAsync("<m2>");
        Assert.NotNull(submission);
        Assert.Equal("AwaitingReview", submission!.Status);
        Assert.Contains("screenshots attached", submission.ParseWarning);
        Assert.Single(await _db.ListEmailAttachmentsAsync("<m2>"));
        Assert.Equal(0, await _db.CountAsync());
    }

    [Fact]
    public async Task NonAllowlistedSenderEntersReviewWithWarningAndMarksSeen()
    {
        var client = new FakeClient(new[]
        {
            new EmailMessageEnvelope("<m3>", "stranger@example.com", "Hello",
                DateTime.UtcNow, EmailFixture.Read("plain-text-complaint.txt"), null, null, [])
        });
        var poller = MakePoller(client);

        await poller.PollOnceAsync();

        var submission = await _db.GetEmailSubmissionAsync("<m3>");
        Assert.NotNull(submission);
        Assert.Equal("AwaitingReview", submission!.Status);
        Assert.True(string.IsNullOrWhiteSpace(submission.MerchantName));
        Assert.Contains("Unlisted sender", submission.ParseWarning);
        Assert.Single(client.Seen);
        Assert.Equal(0, await _db.CountAsync());
    }

    [Fact]
    public async Task AutomatedNoReplySenderIsSkippedWithoutMarkingSeen()
    {
        var client = new FakeClient(new[]
        {
            new EmailMessageEnvelope("<m-auto>", "no-reply@accounts.google.com", "Security alert",
                DateTime.UtcNow, "Your password changed", null, null, [])
        });
        var poller = MakePoller(client);

        var run = await poller.PollOnceAsync();

        Assert.Null(await _db.GetEmailSubmissionAsync("<m-auto>"));
        Assert.Empty(client.Seen);
        Assert.Equal(1, run.Polled);
        Assert.Equal(0, run.New);
    }

    [Fact]
    public async Task MultipleComplaintBlocksBecomeSeparateReviewItems()
    {
        var body = EmailFixture.Read("multi-block-complaint.txt");
        var client = new FakeClient(new[]
        {
            new EmailMessageEnvelope("<multi>", "client@example.com", "Multiple debits",
                DateTime.UtcNow, body, null, null, [])
        });
        var poller = MakePoller(client);

        var run = await poller.PollOnceAsync();

        Assert.Equal(2, run.New);
        Assert.Equal(2, (await _db.ListEmailSubmissionsAsync("AwaitingReview")).Count);
        Assert.NotNull(await _db.GetEmailSubmissionAsync("<multi>"));
        Assert.NotNull(await _db.GetEmailSubmissionAsync("<multi>#2"));
        Assert.Single(client.Seen);
        Assert.Equal(0, await _db.CountAsync());
    }

    [Fact]
    public async Task DuplicateMessageIdIsIdempotentAcrossRestarts()
    {
        var envelope = new EmailMessageEnvelope("<m4>", "client@example.com", "Debit",
            DateTime.UtcNow, EmailFixture.Read("plain-text-complaint.txt"), null, null, []);
        var poller = MakePoller(new FakeClient(new[] { envelope }));

        var first = await poller.PollOnceAsync();
        var second = await poller.PollOnceAsync();

        Assert.Equal(1, first.New);
        Assert.Equal(0, second.New);
        Assert.Equal(1, second.Duplicate);
        Assert.Single(await _db.ListEmailSubmissionsAsync());
    }

    [Fact]
    public async Task UnsafeAttachmentIsQuarantinedWithoutDroppingEmail()
    {
        var client = new FakeClient(new[]
        {
            new EmailMessageEnvelope("<m5>", "client@example.com", "Debit",
                DateTime.UtcNow, EmailFixture.Read("plain-text-complaint.txt"), null, null,
                [new EmailAttachmentCandidate("payload.exe", "application/octet-stream", [0x4D, 0x5A, 1, 2])])
        });
        var poller = MakePoller(client);

        await poller.PollOnceAsync();

        Assert.NotNull(await _db.GetEmailSubmissionAsync("<m5>"));
        Assert.Empty(await _db.ListEmailAttachmentsAsync("<m5>"));
    }

    [Fact]
    public async Task MailboxFailureCreatesDeadLetter()
    {
        var client = new FakeClient(Array.Empty<EmailMessageEnvelope>())
        {
            FailOnFetch = true
        };
        var poller = MakePoller(client);

        var run = await poller.PollOnceAsync();

        Assert.Equal(1, run.Failed);
        Assert.NotNull(run.ErrorMessage);
        Assert.Single(await _db.ListEmailDeadLettersAsync());
        Assert.Equal(0, await _db.CountAsync());
    }

    [Fact]
    public async Task LeaseContentionPreventsConcurrentPoll()
    {
        var client = new FakeClient(new[]
        {
            new EmailMessageEnvelope("<m6>", "client@example.com", "Debit",
                DateTime.UtcNow, EmailFixture.Read("plain-text-complaint.txt"), null, null, [])
        });
        var poller = MakePoller(client);
        Assert.True(await _db.TryAcquireInboxLeaseAsync("other-instance", TimeSpan.FromMinutes(5)));

        await poller.PollOnceAsync();

        Assert.Null(await _db.GetEmailSubmissionAsync("<m6>"));
        Assert.Empty(client.Seen);
    }

    [Fact]
    public async Task MissingMessageIdUsesDeterministicFallback()
    {
        var envelope = new EmailMessageEnvelope("", "client@example.com", "Debit",
            new DateTime(2026, 12, 29, 10, 0, 0, DateTimeKind.Utc),
            EmailFixture.Read("plain-text-complaint.txt"), null, null, []);
        var poller = MakePoller(new FakeClient(new[] { envelope }));

        await poller.PollOnceAsync();
        await poller.PollOnceAsync();

        var submissions = await _db.ListEmailSubmissionsAsync();
        Assert.Single(submissions);
        var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            "client@example.com|2026-12-29T10:00:00.0000000Z|Debit")))[..32];
        Assert.Equal(expected.ToLowerInvariant(), submissions[0].MessageId);
    }

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private static readonly byte[] Png =
        [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 1, 2, 3];

    [Fact]
    public async Task IncludeSeenCapturesAlreadyReadAllowlistedMessages()
    {
        var client = new FakeClient(new[]
        {
            new EmailMessageEnvelope("<read-1>", "client@example.com", "Older complaint",
                DateTime.UtcNow.AddDays(-2), EmailFixture.Read("plain-text-complaint.txt"), null, null, [])
        });
        client.SeenUids.Add(1);
        var options = Options.Create(new EmailInboxOptions { IncludeSeen = true });

        var poller = new EmailInboxPoller(client, _db, _senders,
            new AttachmentStore(options, Path.Combine(_dir, "attachments")),
            options, NullLogger<EmailInboxPoller>.Instance);

        var run = await poller.PollOnceAsync();

        Assert.Equal(1, run.New);
        Assert.NotNull(await _db.GetEmailSubmissionAsync("<read-1>"));
        Assert.Equal(0, await _db.CountAsync());
    }

    private EmailInboxPoller MakePoller(IEmailClientFactory factory) => new(
        factory,
        _db,
        _senders,
        new AttachmentStore(Options.Create(new EmailInboxOptions()), Path.Combine(_dir, "attachments")),
        Options.Create(new EmailInboxOptions()),
        NullLogger<EmailInboxPoller>.Instance);

    private sealed class FakeClient : IEmailClientFactory, IEmailInboxClient
    {
        private readonly Dictionary<long, EmailMessageEnvelope> _messages = new();
        public List<long> Seen { get; } = new();
        public HashSet<long> SeenUids { get; } = new();
        public bool FailOnFetch { get; set; }

        public FakeClient(IReadOnlyList<EmailMessageEnvelope> messages)
        {
            for (var i = 0; i < messages.Count; i++) _messages[i + 1] = messages[i];
        }

        public Task<IEmailInboxClient> OpenAsync(EmailInboxOptions options, CancellationToken ct = default) =>
            Task.FromResult<IEmailInboxClient>(this);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<IReadOnlyList<long>> GetCandidateUidsAsync(
            IReadOnlyCollection<string> allowedSenders, bool includeSeen, CancellationToken ct = default)
        {
            if (FailOnFetch) throw new IOException("Simulated mailbox disconnect.");
            var uids = includeSeen
                ? _messages.Where(kv => allowedSenders.Contains(
                    kv.Value.Sender.Trim().ToLowerInvariant())).Select(kv => kv.Key)
                : _messages.Keys.Where(uid => !SeenUids.Contains(uid));
            return Task.FromResult<IReadOnlyList<long>>(uids.ToList());
        }

        public Task<IReadOnlyList<EmailMessageHeader>> GetRecentHeadersAsync(
            int limit, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<EmailMessageHeader>>(Array.Empty<EmailMessageHeader>());

        public Task<EmailMessageEnvelope?> GetMessageAsync(long uid, CancellationToken ct = default)
        {
            if (FailOnFetch) throw new IOException("Simulated mailbox disconnect.");
            return Task.FromResult(_messages.GetValueOrDefault(uid));
        }

        public Task MarkSeenAsync(long uid, CancellationToken ct = default)
        {
            Seen.Add(uid);
            return Task.CompletedTask;
        }
    }
}
