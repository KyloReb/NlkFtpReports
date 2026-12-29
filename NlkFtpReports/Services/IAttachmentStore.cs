namespace NlkFtpReports.Services;

/// <summary>One email attachment candidate extracted from a MIME message.</summary>
public sealed record EmailAttachmentCandidate(string FileName, string ContentType, byte[] Bytes);

/// <summary>One validated image written to disk for operator inspection.</summary>
public sealed record StoredEmailAttachment(
    string FileName, string ContentType, long Bytes, string StoredPath, string Sha256, bool IsImage);

public sealed record EmailAttachmentSaveResult(
    List<StoredEmailAttachment> Saved, List<string> Warnings);

/// <summary>Validates and stores safe image attachments; never exposes non-images.</summary>
public interface IAttachmentStore
{
    Task<EmailAttachmentSaveResult> SaveAsync(
        string messageId,
        IReadOnlyList<EmailAttachmentCandidate> attachments,
        CancellationToken cancellationToken = default);
}
