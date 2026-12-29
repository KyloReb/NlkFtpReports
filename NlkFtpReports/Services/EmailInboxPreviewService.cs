using Microsoft.Extensions.Options;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

public sealed record EmailInboxPreviewItem(
    long Uid, string Sender, string? Subject, DateTime? ReceivedUtc,
    bool IsSeen, string? MerchantName)
{
    public bool IsAllowlisted => MerchantName != null;
}

/// <summary>Read-only preview of the most recent Gmail messages (all senders).</summary>
public sealed class EmailInboxPreviewService
{
    private readonly IEmailClientFactory _clientFactory;
    private readonly SenderRegistry _senders;
    private readonly EmailInboxOptions _options;

    public EmailInboxPreviewService(
        IEmailClientFactory clientFactory, SenderRegistry senders, IOptions<EmailInboxOptions> options)
    {
        _clientFactory = clientFactory;
        _senders = senders;
        _options = options.Value;
    }

    public async Task<IReadOnlyList<EmailInboxPreviewItem>> GetRecentAsync(
        int limit = 50, CancellationToken ct = default)
    {
        await using var client = await _clientFactory.OpenAsync(_options, ct);
        var headers = await client.GetRecentHeadersAsync(Math.Clamp(limit, 1, 100), ct);
        return headers.Select(h => new EmailInboxPreviewItem(
            h.Uid, h.Sender, h.Subject, h.ReceivedUtc, h.IsSeen,
            _senders.ResolveMerchant(h.Sender))).ToList();
    }
}
