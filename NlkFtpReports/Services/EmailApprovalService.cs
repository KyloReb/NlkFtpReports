using System.Text.Json;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

public sealed record EmailReviewResult(bool Ok, string? Error, long? TicketId);

/// <summary>
/// Operator-only bridge from a reviewed email to the existing TicketService pipeline.
/// The poller never calls this service; no ticket exists without explicit approval.
/// </summary>
public sealed class EmailApprovalService
{
    private readonly IEmailSubmissionStore _store;
    private readonly TicketService _tickets;

    public EmailApprovalService(IEmailSubmissionStore store, TicketService tickets)
    {
        _store = store;
        _tickets = tickets;
    }

    public async Task<EmailReviewResult> ApproveAsync(
        string messageId, TicketSubmitItem? edited = null, CancellationToken ct = default)
    {
        var submission = await _store.GetEmailSubmissionAsync(messageId);
        if (submission == null) return new(false, "Email submission not found.", null);
        if (submission.Status != "AwaitingReview")
            return new(false, "Only emails awaiting review can be approved.", submission.TicketId);

        var item = edited ?? JsonSerializer.Deserialize<TicketSubmitItem>(submission.DerivedJson ?? "{}") ?? new();
        if (string.IsNullOrWhiteSpace(item.MerchantName))
            item.MerchantName = submission.MerchantName ?? "";
        if (string.IsNullOrWhiteSpace(item.MerchantName))
            return new(false, "Merchant name is required before approval.", null);
        var error = TicketValidator.Validate(item);
        if (error != null) return new(false, error, null);

        long ticketId;
        if (submission.TicketId.HasValue)
        {
            // A previous approval attempt already queued this ticket: retry in place.
            ticketId = submission.TicketId.Value;
            await _tickets.ReprocessAsync(ticketId);
        }
        else
        {
            var queued = await _tickets.QueueAsync(new[] { item }, ct);
            ticketId = queued[0].Id;
            submission.TicketId = ticketId;
            submission.UpdatedUtc = DateTime.UtcNow;
            await _store.UpdateEmailSubmissionAsync(submission);
            await _tickets.ProcessPendingAsync(ct: ct);
        }

        var ticket = await _tickets.GetAsync(ticketId);
        if (ticket == null || ticket.Status == TicketStatus.Failed)
            return new(false, ticket?.FailureReason ?? "Verification failed; retry after reports are available.", ticketId);

        submission.Status = "Approved";
        submission.TicketId = ticketId;
        submission.ReviewedAtUtc = DateTime.UtcNow;
        submission.UpdatedUtc = DateTime.UtcNow;
        await _store.UpdateEmailSubmissionAsync(submission);
        return new(true, null, ticketId);
    }

    public async Task<EmailReviewResult> RejectAsync(string messageId, string? note = null)
    {
        var submission = await _store.GetEmailSubmissionAsync(messageId);
        if (submission == null) return new(false, "Email submission not found.", null);
        if (submission.Status == "Approved")
            return new(false, "Approved emails cannot be rejected.", submission.TicketId);

        if (submission.TicketId.HasValue)
            await _tickets.DeleteAsync(submission.TicketId.Value);

        submission.Status = "Rejected";
        submission.ReviewNote = note?.Trim();
        submission.ReviewedAtUtc = DateTime.UtcNow;
        submission.UpdatedUtc = DateTime.UtcNow;
        await _store.UpdateEmailSubmissionAsync(submission);
        return new(true, null, null);
    }
}
