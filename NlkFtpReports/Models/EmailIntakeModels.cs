namespace NlkFtpReports.Models;

/// <summary>One email captured into the operator review queue, keyed by Message-Id.</summary>
public sealed class EmailSubmissionRecord
{
    public string MessageId { get; set; } = "";
    public string Sender { get; set; } = "";
    public string? Subject { get; set; }
    public DateTime? ReceivedUtc { get; set; }
    public string? BodyText { get; set; }
    public string? BodyHash { get; set; }
    public string Status { get; set; } = "AwaitingReview";
    public string? MerchantName { get; set; }
    public string? DerivedJson { get; set; }
    public string? ParseWarning { get; set; }
    public string? ReviewNote { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public long? TicketId { get; set; }
    public DateTime? ReplySentUtc { get; set; }
    public string? ReplyTemplate { get; set; }
    public string? ReplyMessageId { get; set; }
    public string? ReplyTo { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}

/// <summary>Metadata for a safe image attachment stored under Data\email-attachments.</summary>
public sealed class EmailAttachmentRecord
{
    public long Id { get; set; }
    public string MessageId { get; set; } = "";
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Bytes { get; set; }
    public string StoredPath { get; set; } = "";
    public string Sha256 { get; set; } = "";
    public bool IsImage { get; set; }
}

/// <summary>One IMAP poll attempt; recorded even when the mailbox is unavailable.</summary>
public sealed class EmailPollRunRecord
{
    public DateTime StartedUtc { get; set; }
    public DateTime? FinishedUtc { get; set; }
    public int Polled { get; set; }
    public int New { get; set; }
    public int Duplicate { get; set; }
    public int Failed { get; set; }
    public string? ErrorMessage { get; set; }
}

/// <summary>Bounded record of a mailbox or attachment failure (never body content).</summary>
public sealed class EmailDeadLetterRecord
{
    public long Id { get; set; }
    public string? MessageId { get; set; }
    public string Reason { get; set; } = "";
    public DateTime CapturedUtc { get; set; }
    public bool Replayable { get; set; }
}
