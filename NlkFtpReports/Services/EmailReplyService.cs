using System.Globalization;
using Microsoft.Extensions.Options;
using MimeKit;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

public sealed record EmailReplyResult(bool Ok, string? Error, string? MessageId);

/// <summary>
/// Sends operator-approved replies only. Threaded with the original Message-Id,
/// audited on EmailSubmissions and TicketEvents; failures never mark a reply sent.
/// </summary>
public sealed class EmailReplyService
{
    private readonly IEmailSubmissionStore _store;
    private readonly TicketService _tickets;
    private readonly IEmailSmtpSender _sender;
    private readonly BinService _bins;
    private readonly EmailSmtpOptions _options;

    public EmailReplyService(
        IEmailSubmissionStore store,
        TicketService tickets,
        IEmailSmtpSender sender,
        BinService bins,
        IOptions<EmailSmtpOptions> options)
    {
        _store = store;
        _tickets = tickets;
        _sender = sender;
        _bins = bins;
        _options = options.Value;
    }

    /// <summary>Pre-filled template for the operator's editable preview; sends nothing.</summary>
    public async Task<EmailReplySelection?> GetSuggestedTemplateAsync(long ticketId)
    {
        var ticket = await _tickets.GetAsync(ticketId);
        if (ticket == null) return null;
        var evidences = await _tickets.GetEvidencesAsync(ticketId);
        var line = TicketEvidencePresenter.PrimaryLine(evidences) ?? ticket.MatchedLine;
        var dateText = !string.IsNullOrWhiteSpace(line) &&
                       TransactionRowParser.TryParse(line, out var row) && row.Date != default
            ? row.Date.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture)
            : ticket.TransactionDate != default
                ? ticket.TransactionDate.ToString("MM/dd/yyyy", CultureInfo.InvariantCulture)
                : null;
        var mnemonic = BinResolver.Resolve(ticket.CardEntered, _bins).Info?.Mnemonic;
        return EmailReplyTemplates.Select(ticket, mnemonic, dateText);
    }

    public async Task<EmailReplyResult> SendAsync(
        long ticketId, string body, string? templateKey,
        bool allowResend = false, CancellationToken ct = default)
    {
        var ticket = await _tickets.GetAsync(ticketId);
        if (ticket == null) return new(false, "Ticket not found.", null);
        var submission = await _store.GetEmailSubmissionByTicketIdAsync(ticketId);
        if (submission == null)
            return new(false, "Only tickets created from an email can be replied to.", null);
        if (submission.ReplySentUtc.HasValue && !allowResend)
            return new(false, "A reply was already sent. Use Send again to override.", null);
        if (string.IsNullOrWhiteSpace(body))
            return new(false, "Reply body is required.", null);
        if (string.IsNullOrWhiteSpace(submission.Sender))
            return new(false, "Original sender address is missing.", null);

        var from = string.IsNullOrWhiteSpace(_options.From) ? _options.Username : _options.From;
        var message = new MimeMessage();
        message.From.Add(MailboxAddress.Parse(from));
        message.To.Add(MailboxAddress.Parse(submission.Sender));
        message.Subject = EmailReplyTemplates.Subject(submission.Subject);
        message.Body = new TextPart("plain") { Text = body.Replace("\r\n", "\n") + "\n" };
        if (!string.IsNullOrWhiteSpace(submission.MessageId))
        {
            var originalId = EmailSubmissionFactory.OriginalMessageId(submission.MessageId);
            message.Headers["In-Reply-To"] = originalId;
            message.Headers["References"] = originalId;
        }

        string messageId;
        try
        {
            messageId = await _sender.SendAsync(message, _options, ct);
        }
        catch (Exception ex)
        {
            return new(false, ex.Message, null);
        }

        submission.ReplySentUtc = DateTime.UtcNow;
        submission.ReplyTemplate = templateKey;
        submission.ReplyMessageId = messageId;
        submission.ReplyTo = submission.Sender;
        submission.UpdatedUtc = DateTime.UtcNow;
        await _store.UpdateEmailSubmissionAsync(submission);
        await _store.AddTicketEventAsync(ticketId,
            $"Email reply sent ({templateKey ?? "Custom"}) to {submission.Sender}");
        return new(true, null, messageId);
    }
}
