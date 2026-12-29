using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// Polls the allowlisted intake mailbox into the operator review queue.
/// Never calls TicketService: a ticket is created only on operator approval.
/// </summary>
public sealed class EmailInboxPoller : BackgroundService
{
    private readonly IEmailClientFactory _clientFactory;
    private readonly IEmailSubmissionStore _store;
    private readonly SenderRegistry _senders;
    private readonly IAttachmentStore _attachments;
    private readonly EmailInboxOptions _options;
    private readonly ILogger<EmailInboxPoller> _logger;
    private readonly string _owner = Environment.MachineName + ":" + Guid.NewGuid().ToString("N")[..8];

    public EmailInboxPoller(
        IEmailClientFactory clientFactory,
        IEmailSubmissionStore store,
        SenderRegistry senders,
        IAttachmentStore attachments,
        IOptions<EmailInboxOptions> options,
        ILogger<EmailInboxPoller> logger)
    {
        _clientFactory = clientFactory;
        _store = store;
        _senders = senders;
        _attachments = attachments;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PollOnceAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Email intake poll crashed; will retry after {Seconds}s", _options.PollSeconds);
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Max(5, _options.PollSeconds)), stoppingToken);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }

    /// <summary>One bounded poll under the single-instance lease.</summary>
    public async Task<EmailPollRunRecord> PollOnceAsync(CancellationToken ct = default)
    {
        var run = new EmailPollRunRecord { StartedUtc = DateTime.UtcNow };
        if (!await _store.TryAcquireInboxLeaseAsync(_owner, TimeSpan.FromMinutes(5)))
        {
            _logger.LogDebug("Email intake lease held by another instance; skipping poll");
            run.FinishedUtc = DateTime.UtcNow;
            return run;
        }

        try
        {
            await using var client = await _clientFactory.OpenAsync(_options, ct);
            var allowedSenders = _senders.Load().Select(e => e.Email).ToArray();
            var uids = await client.GetCandidateUidsAsync(allowedSenders, _options.IncludeSeen, ct);
            var limit = Math.Min(uids.Count, Math.Max(1, _options.MaxMessagesPerPoll));
            for (var i = 0; i < limit; i++)
            {
                var uid = uids[i];
                ct.ThrowIfCancellationRequested();
                string? messageId = null;
                try
                {
                    run.Polled++;
                    var envelope = await client.GetMessageAsync(uid, ct);
                    if (envelope == null) continue;
                    messageId = NormalizeMessageId(envelope);

                    // Never mark unrelated mail as read; leave it unseen for the operator.
                    if (_senders.ResolveMerchant(envelope.Sender) == null)
                    {
                        _logger.LogDebug("Ignoring email outside sender allowlist");
                        continue;
                    }

                    if (await _store.HasEmailSubmissionAsync(messageId))
                    {
                        run.Duplicate++;
                        await MarkSeenAsync(client, uid);
                        continue;
                    }

                    var saved = await _attachments.SaveAsync(messageId, envelope.Attachments, ct);
                    var body = EmailContentNormalizer.Normalize(
                        envelope.BodyText, envelope.BodyHtml, _options.MaxBodyChars);
                    var parsed = EmailComplaintParser.Parse(
                        envelope.BodyText, envelope.BodyHtml, _senders, envelope.Sender,
                        _options.SenderMerchantConflictPolicy, _options.MaxBodyChars, saved.Saved.Count);

                    var warning = JoinWarnings(new[] { parsed.ParseWarning }.Concat(saved.Warnings));
                    var now = DateTime.UtcNow;
                    var submission = new EmailSubmissionRecord
                    {
                        MessageId = messageId,
                        Sender = envelope.Sender.Trim().ToLowerInvariant(),
                        Subject = envelope.Subject,
                        ReceivedUtc = envelope.ReceivedUtc,
                        BodyText = body,
                        BodyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))),
                        Status = "AwaitingReview",
                        MerchantName = parsed.Item.MerchantName,
                        DerivedJson = JsonSerializer.Serialize(parsed.Item),
                        ParseWarning = warning,
                        CreatedUtc = now,
                        UpdatedUtc = now
                    };
                    var rows = saved.Saved.Select(a => new EmailAttachmentRecord
                    {
                        MessageId = messageId,
                        FileName = a.FileName,
                        ContentType = a.ContentType,
                        Bytes = a.Bytes,
                        StoredPath = a.StoredPath,
                        Sha256 = a.Sha256,
                        IsImage = a.IsImage
                    }).ToList();

                    // Commit before \Seen so a crash before MarkSeen is deduped next poll.
                    if (!await _store.SaveEmailSubmissionWithAttachmentsAsync(submission, rows))
                    {
                        run.Duplicate++;
                        await MarkSeenAsync(client, uid);
                        continue;
                    }

                    run.New++;
                    await MarkSeenAsync(client, uid);
                    _logger.LogInformation(
                        "Email intake captured MessageId={MessageId} Sender={Sender} Images={Images} Warning={HasWarning}",
                        messageId, submission.Sender, rows.Count, warning != null);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    run.Failed++;
                    var reason = $"{ex.GetType().Name}: {Truncate(ex.Message, 300)}";
                    run.ErrorMessage ??= reason;
                    await DeadLetterAsync(messageId, reason);
                    _logger.LogWarning("Email intake failed MessageId={MessageId}: {Reason}", messageId, reason);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            run.Failed++;
            run.ErrorMessage = $"{ex.GetType().Name}: {Truncate(ex.Message, 300)}";
            await DeadLetterAsync(null, run.ErrorMessage);
            _logger.LogError("Email intake mailbox poll failed: {Reason}", run.ErrorMessage);
        }
        finally
        {
            run.FinishedUtc = DateTime.UtcNow;
            await _store.RecordEmailPollRunAsync(run);
            await _store.ReleaseInboxLeaseAsync(_owner);
        }

        return run;
    }

    private string NormalizeMessageId(EmailMessageEnvelope envelope)
    {
        var id = envelope.MessageId?.Trim();
        if (!string.IsNullOrWhiteSpace(id)) return id;
        var key = $"{envelope.Sender}|{envelope.ReceivedUtc:O}|{envelope.Subject}";
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)))[..32].ToLowerInvariant();
    }

    private async Task MarkSeenAsync(IEmailInboxClient client, long uid)
    {
        if (!_options.MarkAsRead) return;
        try
        {
            await client.MarkSeenAsync(uid);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Could not mark mailbox message as seen: {Reason}", ex.GetType().Name);
        }
    }

    private async Task DeadLetterAsync(string? messageId, string reason)
    {
        if (messageId != null)
        {
            var existing = await _store.ListEmailDeadLettersAsync(1000);
            if (existing.Count(d => d.MessageId == messageId) >= Math.Max(1, _options.MaxAttempts))
                return;
        }
        await _store.RecordEmailDeadLetterAsync(new EmailDeadLetterRecord
        {
            MessageId = messageId,
            Reason = reason,
            CapturedUtc = DateTime.UtcNow,
            Replayable = true
        });
    }

    private static string? JoinWarnings(IEnumerable<string?> parts)
    {
        var joined = string.Join(" ", parts.Where(p => !string.IsNullOrWhiteSpace(p)));
        return joined.Length == 0 ? null : joined;
    }

    private static string Truncate(string? value, int max) =>
        string.IsNullOrEmpty(value) ? "" : value.Length <= max ? value : value[..max];
}
