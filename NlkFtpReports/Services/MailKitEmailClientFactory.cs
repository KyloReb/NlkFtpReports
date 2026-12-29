using MailKit;
using MailKit.Net.Imap;
using MailKit.Security;
using MimeKit;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>
/// Short-lived IMAPS client with TLS 1.2+ and certificate validation always on.
/// Credentials come only from environment variables and are never logged.
/// </summary>
public sealed class MailKitEmailClientFactory : IEmailClientFactory
{
    public async Task<IEmailInboxClient> OpenAsync(EmailInboxOptions options, CancellationToken ct = default)
    {
        var password = Environment.GetEnvironmentVariable("NLK_EMAIL_PASSWORD")
                       ?? Environment.GetEnvironmentVariable("NLK_EMAIL_CLIENT_SECRET");
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Email inbox credentials are missing.");

        var client = new ImapClient { Timeout = 30_000 };
        try
        {
            var socketOptions = options.UseSsl
                ? SecureSocketOptions.SslOnConnect
                : SecureSocketOptions.StartTls;
            await client.ConnectAsync(options.Host, options.Port, socketOptions, ct);
            await client.AuthenticateAsync(options.Username, password, ct);
            var inbox = client.Inbox ?? throw new InvalidOperationException("INBOX is unavailable.");
            await inbox.OpenAsync(FolderAccess.ReadWrite, ct);
            return new MailKitInboxClient(client, inbox, options);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    private sealed class MailKitInboxClient : IEmailInboxClient
    {
        private readonly ImapClient _client;
        private readonly IMailFolder _inbox;
        private readonly EmailInboxOptions _options;

        public MailKitInboxClient(ImapClient client, IMailFolder inbox, EmailInboxOptions options)
        {
            _client = client;
            _inbox = inbox;
            _options = options;
        }

        public Task<int> GetMessageCountAsync(CancellationToken ct = default) =>
            Task.FromResult(_inbox.Count);

        public async Task<EmailMessageEnvelope?> GetMessageAsync(int index, CancellationToken ct = default)
        {
            if (index < 0 || index >= _inbox.Count) return null;
            var message = await _inbox.GetMessageAsync(index, ct);
            var attachments = new List<EmailAttachmentCandidate>();

            foreach (var part in message.BodyParts)
            {
                if (part is not MimePart mime || mime.Content == null) continue;
                var mimeType = mime.ContentType.MimeType;
                // Non-image attachments are deliberately not stored or displayed.
                if (!mimeType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) continue;

                using var ms = new MemoryStream();
                mime.Content.DecodeTo(ms);
                if (ms.Length > _options.MaxImageBytesPerFile) continue;
                attachments.Add(new EmailAttachmentCandidate(
                    mime.FileName ?? "image", mimeType, ms.ToArray()));
            }

            return new EmailMessageEnvelope(
                message.MessageId,
                message.From.Mailboxes.FirstOrDefault()?.Address ?? "",
                message.Subject,
                message.Date.UtcDateTime,
                message.TextBody,
                message.HtmlBody,
                message.Headers["Authentication-Results"],
                attachments);
        }

        public Task MarkSeenAsync(int index, CancellationToken ct = default) =>
            _inbox.SetFlagsAsync(index, MessageFlags.Seen, true, ct);

        public async ValueTask DisposeAsync()
        {
            try { await _client.DisconnectAsync(true); }
            catch { /* disconnect failures do not affect captured submissions */ }
            _client.Dispose();
        }
    }
}
