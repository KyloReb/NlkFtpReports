using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class EmailInboxPreviewServiceTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nlk-preview-" + Guid.NewGuid().ToString("N"));
    private readonly SenderRegistry _senders;

    public EmailInboxPreviewServiceTests()
    {
        Directory.CreateDirectory(_dir);
        var path = Path.Combine(_dir, "senders.json");
        File.WriteAllText(path,
            """[{ "Email": "client@example.com", "Merchant": "DCCCO", "Enabled": true }]""");
        _senders = new SenderRegistry(path);
    }

    [Fact]
    public async Task ReturnsRecentHeadersAcrossAllSendersWithAllowlistMerchant()
    {
        var client = new FakeClient(new[]
        {
            new EmailMessageHeader(11, "<m11>", "other@example.com", "Newsletter",
                new DateTime(2026, 12, 29, 11, 0, 0, DateTimeKind.Utc), false),
            new EmailMessageHeader(12, "<m12>", "client@example.com", "Debit report",
                new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc), true)
        });
        var service = new EmailInboxPreviewService(
            new FakeFactory(client), _senders, Options.Create(new EmailInboxOptions()));

        var items = await service.GetRecentAsync(50);

        Assert.Equal(2, items.Count);
        Assert.Equal(12, items[0].Uid);
        Assert.Equal("client@example.com", items[0].Sender);
        Assert.Equal("DCCCO", items[0].MerchantName);
        Assert.True(items[0].IsAllowlisted);
        Assert.False(items[1].IsAllowlisted);
        Assert.True(items[0].IsSeen);
        Assert.False(items[1].IsSeen);
    }

    [Fact]
    public async Task BoundsRequestAndNeverMarksMessagesSeen()
    {
        var client = new FakeClient(Enumerable.Range(1, 80)
            .Select(i => new EmailMessageHeader(i, $"<m{i}>", "other@example.com", "Subject",
                DateTime.UtcNow, false)).ToArray());
        var service = new EmailInboxPreviewService(
            new FakeFactory(client), _senders, Options.Create(new EmailInboxOptions()));

        var items = await service.GetRecentAsync(50);

        Assert.Equal(50, items.Count);
        Assert.Equal(50, client.RequestedLimit);
        Assert.Empty(client.MarkedSeen);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private sealed class FakeFactory : IEmailClientFactory
    {
        private readonly IEmailInboxClient _client;
        public FakeFactory(IEmailInboxClient client) => _client = client;
        public Task<IEmailInboxClient> OpenAsync(EmailInboxOptions options, CancellationToken ct = default) =>
            Task.FromResult(_client);
    }

    private sealed class FakeClient : IEmailInboxClient
    {
        private readonly IReadOnlyList<EmailMessageHeader> _headers;
        public int? RequestedLimit { get; private set; }
        public List<long> MarkedSeen { get; } = new();

        public FakeClient(IReadOnlyList<EmailMessageHeader> headers) => _headers = headers;

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;

        public Task<IReadOnlyList<long>> GetCandidateUidsAsync(
            IReadOnlyCollection<string> allowedSenders, bool includeSeen, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<long>>(_headers.Select(h => h.Uid).ToList());

        public Task<IReadOnlyList<EmailMessageHeader>> GetRecentHeadersAsync(
            int limit, CancellationToken ct = default)
        {
            RequestedLimit = limit;
            return Task.FromResult<IReadOnlyList<EmailMessageHeader>>(
                _headers.TakeLast(limit).Reverse().ToList());
        }

        public Task<EmailMessageEnvelope?> GetMessageAsync(long uid, CancellationToken ct = default) =>
            Task.FromResult<EmailMessageEnvelope?>(null);

        public Task MarkSeenAsync(long uid, CancellationToken ct = default)
        {
            MarkedSeen.Add(uid);
            return Task.CompletedTask;
        }
    }
}
