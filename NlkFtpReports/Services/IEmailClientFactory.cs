using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>One message read from the review intake mailbox.</summary>
public sealed record EmailMessageEnvelope(
    string? MessageId,
    string Sender,
    string? Subject,
    DateTime? ReceivedUtc,
    string? BodyText,
    string? BodyHtml,
    string? AuthenticationResults,
    IReadOnlyList<EmailAttachmentCandidate> Attachments);

/// <summary>Header-only summary of one mailbox message (read-only).</summary>
public sealed record EmailMessageHeader(
    long Uid, string? MessageId, string Sender, string? Subject,
    DateTime? ReceivedUtc, bool IsSeen);

/// <summary>Short-lived IMAP connection for one poll or inbox preview.</summary>
public interface IEmailInboxClient : IAsyncDisposable
{
    Task<IReadOnlyList<long>> GetCandidateUidsAsync(
        IReadOnlyCollection<string> allowedSenders, bool includeSeen, CancellationToken ct = default);
    Task<IReadOnlyList<EmailMessageHeader>> GetRecentHeadersAsync(
        int limit, CancellationToken ct = default);
    Task<EmailMessageEnvelope?> GetMessageAsync(long uid, CancellationToken ct = default);
    Task MarkSeenAsync(long uid, CancellationToken ct = default);
}

/// <summary>Creates an IMAP client; keeps MailKit behind a testable boundary.</summary>
public interface IEmailClientFactory
{
    Task<IEmailInboxClient> OpenAsync(EmailInboxOptions options, CancellationToken ct = default);
}

/// <summary>SQLite persistence for the review queue, poll runs, dead letters and lease.</summary>
public interface IEmailSubmissionStore
{
    Task<bool> HasEmailSubmissionAsync(string messageId);
    Task<bool> SaveEmailSubmissionWithAttachmentsAsync(
        EmailSubmissionRecord submission, IReadOnlyList<EmailAttachmentRecord> attachments);
    Task UpdateEmailSubmissionAsync(EmailSubmissionRecord submission);
    Task<EmailSubmissionRecord?> GetEmailSubmissionAsync(string messageId);
    Task<EmailSubmissionRecord?> GetEmailSubmissionByTicketIdAsync(long ticketId);
    Task<List<EmailSubmissionRecord>> ListEmailSubmissionsAsync(string? status = null);
    Task<Dictionary<string, int>> EmailStatusCountsAsync();
    Task RecordEmailPollRunAsync(EmailPollRunRecord run);
    Task<EmailPollRunRecord?> GetLastEmailPollRunAsync();
    Task RecordEmailDeadLetterAsync(EmailDeadLetterRecord deadLetter);
    Task<List<EmailDeadLetterRecord>> ListEmailDeadLettersAsync(int limit = 50);
    Task<bool> TryAcquireInboxLeaseAsync(string owner, TimeSpan duration);
    Task ReleaseInboxLeaseAsync(string owner);
    Task AddTicketEventAsync(long ticketId, string message);
    Task InsertEmailAttachmentAsync(EmailAttachmentRecord record);
    Task<List<EmailAttachmentRecord>> ListEmailAttachmentsAsync(string messageId);
}
