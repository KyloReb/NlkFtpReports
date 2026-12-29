using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// Stores only PNG/JPEG/GIF/WebP images under Data\email-attachments\&lt;safe-message-id&gt;\.
/// Extension and magic bytes must agree; non-image, oversized and unsafe files are
/// logged by name only (never content) and never written to disk.
/// </summary>
public sealed class AttachmentStore : IAttachmentStore
{
    private readonly EmailInboxOptions _options;
    private readonly string _root;

    public AttachmentStore(IOptions<EmailInboxOptions> options, string? root = null)
    {
        _options = options.Value;
        _root = root ?? Path.Combine(AppContext.BaseDirectory, "Data", "email-attachments");
    }

    public async Task<EmailAttachmentSaveResult> SaveAsync(
        string messageId,
        IReadOnlyList<EmailAttachmentCandidate> attachments,
        CancellationToken cancellationToken = default)
    {
        var saved = new List<StoredEmailAttachment>();
        var warnings = new List<string>();
        if (attachments.Count == 0) return new(saved, warnings);

        var dir = Path.Combine(_root, SafeSegment(messageId));
        var totalBytes = 0L;
        var index = 0;

        foreach (var candidate in attachments)
        {
            index++;
            var name = SafeFileName(candidate.FileName);
            if (DetectImageType(candidate.Bytes) is not { } detected ||
                !ExtensionMatches(name, detected))
            {
                warnings.Add($"Ignored non-image or unsafe attachment '{name}'.");
                continue;
            }
            if (candidate.Bytes.Length > _options.MaxImageBytesPerFile)
            {
                warnings.Add($"Ignored oversized attachment '{name}' ({candidate.Bytes.Length} bytes).");
                continue;
            }
            if (saved.Count >= _options.MaxImagesPerEmail)
            {
                warnings.Add($"Ignored attachment '{name}': image count limit {_options.MaxImagesPerEmail} reached.");
                continue;
            }
            if (totalBytes + candidate.Bytes.Length > _options.MaxImageBytesPerEmail)
            {
                warnings.Add($"Ignored attachment '{name}': per-email byte limit reached.");
                continue;
            }

            Directory.CreateDirectory(dir);
            var filePath = Path.Combine(dir, $"{index}-{name}");
            await File.WriteAllBytesAsync(filePath, candidate.Bytes, cancellationToken);
            totalBytes += candidate.Bytes.Length;
            saved.Add(new StoredEmailAttachment(
                name,
                detected.Mime,
                candidate.Bytes.Length,
                filePath,
                Convert.ToHexString(SHA256.HashData(candidate.Bytes)),
                true));
        }

        return new(saved, warnings);
    }

    private static (string Extension, string Mime)? DetectImageType(byte[] bytes)
    {
        if (bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            return (".png", "image/png");
        if (bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF)
            return (".jpg", "image/jpeg");
        if (bytes.Length >= 6 && (bytes.AsSpan(0, 6).SequenceEqual("GIF87a"u8) ||
                                  bytes.AsSpan(0, 6).SequenceEqual("GIF89a"u8)))
            return (".gif", "image/gif");
        if (bytes.Length >= 12 && bytes.AsSpan(0, 4).SequenceEqual("RIFF"u8) &&
            bytes.AsSpan(8, 4).SequenceEqual("WEBP"u8))
            return (".webp", "image/webp");
        return null;
    }

    private static bool ExtensionMatches(string fileName, (string Extension, string Mime) detected)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        return ext == detected.Extension ||
               (ext == ".jpeg" && detected.Extension == ".jpg");
    }

    private static string SafeFileName(string? name)
    {
        var leaf = (name ?? "image").Replace('\\', '/').Split('/')[^1];
        var cleaned = new string(leaf.Select(c =>
            char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray())
            .Trim('.', '_');
        if (cleaned.Length == 0) cleaned = "image";
        if (cleaned.Length > 100) cleaned = cleaned[..100];
        return cleaned;
    }

    private static string SafeSegment(string? messageId)
    {
        var id = messageId ?? "unknown";
        var cleaned = new string(id.Select(c =>
            char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_').ToArray());
        if (cleaned.Length > 64) cleaned = cleaned[..64];
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id)))[..12].ToLowerInvariant();
        return cleaned + "-" + hash;
    }
}
