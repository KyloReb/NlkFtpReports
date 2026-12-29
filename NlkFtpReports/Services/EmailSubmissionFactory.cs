using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// Builds one AwaitingReview submission per parsed complaint block from an email.
/// Used by the poller and the operator's manual capture from the inbox preview.
/// </summary>
public static class EmailSubmissionFactory
{
    /// <summary>Automated alerts (no-reply / OTP / security) are not complaints.</summary>
    public static bool IsAutomatedSender(string? sender)
    {
        var local = (sender ?? "").Split('@')[0].Trim().ToLowerInvariant();
        return local is "no-reply" or "noreply" or "no_reply" or "donotreply" or "mailer-daemon";
    }

    /// <summary>Strips the block suffix added to multi-complaint submission keys.</summary>
    public static string OriginalMessageId(string messageId)
    {
        var hash = messageId.IndexOf('#');
        return hash > 0 ? messageId[..hash] : messageId;
    }

    public static List<(EmailSubmissionRecord Submission, List<EmailAttachmentRecord> Attachments)> BuildBlocks(
        EmailMessageEnvelope envelope,
        string baseMessageId,
        SenderRegistry senders,
        EmailInboxOptions options,
        EmailAttachmentSaveResult saved,
        IReadOnlyList<string>? extraWarnings = null)
    {
        var body = EmailContentNormalizer.Normalize(
            envelope.BodyText, envelope.BodyHtml, options.MaxBodyChars);
        var bodyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body)));
        var parsed = EmailComplaintParser.ParseAll(
            envelope.BodyText, envelope.BodyHtml, senders, envelope.Sender,
            options.SenderMerchantConflictPolicy, options.MaxBodyChars, saved.Saved.Count);
        var warnings = parsed.Select(p => p.ParseWarning)
            .Concat(saved.Warnings)
            .Concat(extraWarnings ?? Array.Empty<string>())
            .Where(w => !string.IsNullOrWhiteSpace(w))
            .Distinct().ToList();
        var combinedWarning = warnings.Count > 0 ? string.Join(" ", warnings) : null;
        if (parsed.Count > 1)
            combinedWarning = (combinedWarning == null ? "" : combinedWarning + " ") +
                $"Multiple complaint blocks found ({parsed.Count}); each entered separately — verify before approval.";

        var sender = envelope.Sender.Trim().ToLowerInvariant();
        var now = DateTime.UtcNow;
        var result = new List<(EmailSubmissionRecord, List<EmailAttachmentRecord>)>();
        for (var i = 0; i < parsed.Count; i++)
        {
            var messageId = i == 0 ? baseMessageId : $"{baseMessageId}#{i + 1}";
            var submission = new EmailSubmissionRecord
            {
                MessageId = messageId,
                Sender = sender,
                Subject = envelope.Subject,
                ReceivedUtc = envelope.ReceivedUtc,
                BodyText = body,
                BodyHash = bodyHash,
                Status = "AwaitingReview",
                MerchantName = parsed[i].Item.MerchantName,
                DerivedJson = JsonSerializer.Serialize(parsed[i].Item),
                ParseWarning = combinedWarning,
                CreatedUtc = now,
                UpdatedUtc = now
            };
            var attachments = saved.Saved.Select(a => new EmailAttachmentRecord
            {
                MessageId = messageId,
                FileName = a.FileName,
                ContentType = a.ContentType,
                Bytes = a.Bytes,
                StoredPath = a.StoredPath,
                Sha256 = a.Sha256,
                IsImage = a.IsImage
            }).ToList();
            result.Add((submission, attachments));
        }
        return result;
    }
}
