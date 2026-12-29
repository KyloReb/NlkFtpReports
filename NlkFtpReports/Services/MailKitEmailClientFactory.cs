using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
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
        var password = EmailCredentialStore.ResolveInboxPassword();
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

        public async Task<IReadOnlyList<long>> GetCandidateUidsAsync(
            IReadOnlyCollection<string> allowedSenders, bool includeSeen, CancellationToken ct = default)
        {
            // Gmail SEARCH FROM is a substring filter; the poller re-checks exact addresses.
            var query = includeSeen && allowedSenders.Count > 0
                ? allowedSenders.Select(s => (SearchQuery)SearchQuery.FromContains(s))
                    .Aggregate((a, b) => a.Or(b))
                : SearchQuery.NotSeen;
            var uids = await _inbox.SearchAsync(query, ct);
            var ids = uids.Select(u => (long)u.Id).ToList();
            return includeSeen ? ids.OrderDescending().ToList() : ids;
        }

        public async Task<IReadOnlyList<EmailMessageHeader>> GetRecentHeadersAsync(
            int limit, CancellationToken ct = default)
        {
            var all = await _inbox.SearchAsync(SearchQuery.All, ct);
            var selected = all.OrderDescending().Take(Math.Max(1, limit))
                .Select(u => new UniqueId(u.Id)).ToList();
            if (selected.Count == 0) return Array.Empty<EmailMessageHeader>();

            var summaries = await _inbox.FetchAsync(selected,
                MessageSummaryItems.UniqueId | MessageSummaryItems.Flags | MessageSummaryItems.Headers, ct);
            var result = new List<EmailMessageHeader>();
            foreach (var s in summaries)
            {
                var headers = s.Headers;
                var sender = "";
                var from = headers?["From"];
                if (!string.IsNullOrWhiteSpace(from))
                    sender = InternetAddressList.Parse(from).Mailboxes.FirstOrDefault()?.Address ?? "";
                var date = headers?["Date"];
                DateTime? received = null;
                if (!string.IsNullOrWhiteSpace(date) &&
                    DateTimeOffset.TryParse(date, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.AssumeUniversal, out var parsed))
                    received = parsed.UtcDateTime;
                result.Add(new EmailMessageHeader(
                    s.UniqueId.Id,
                    headers?["Message-ID"],
                    sender,
                    headers?["Subject"],
                    received,
                    s.Flags?.HasFlag(MessageFlags.Seen) ?? false));
            }
            return result.OrderByDescending(r => r.Uid).ToList();
        }

        public async Task<EmailMessageEnvelope?> GetMessageAsync(long uid, CancellationToken ct = default)
        {
            var message = await _inbox.GetMessageAsync(new UniqueId((uint)uid), ct);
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

        public Task MarkSeenAsync(long uid, CancellationToken ct = default) =>
            _inbox.SetFlagsAsync(new UniqueId((uint)uid), MessageFlags.Seen, true, ct);

        public async ValueTask DisposeAsync()
        {
            try { await _client.DisconnectAsync(true); }
            catch { /* disconnect failures do not affect captured submissions */ }
            _client.Dispose();
        }
    }
}
