using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>Versioned, deterministic reply templates for operator-triggered email replies.</summary>
public sealed record EmailReplySelection(string TemplateKey, string Body);

public static class EmailReplyTemplates
{
    public const string PayableText =
        "Upon review, this transaction has already been reported to the issuing bank's recon. " +
        "Please check the account for the credit within 2 to 3 banking days.";

    public const string ReversalWithin3DaysText =
        "The transaction has been reversed. Please ask the cardholder to check their account, " +
        "as the usual processing period has passed. If the amount is not yet credited, " +
        "please recheck within 2 to 3 banking days.";

    public const string ReversalAfter3DaysText =
        "The transaction has been reversed. Please advise the cardholder to check their account " +
        "again within 2 to 3 banking days.\n\n" +
        "If the amount remains uncredited after this period, kindly provide a copy of the " +
        "cardholder's bank statement or proof of debit so we can investigate further with " +
        "(BANK MNEMONIC). We have also reached out to the issuing bank for additional details " +
        "and will share an update as soon as we receive their response.";

    public const string NotFoundText =
        "Since we cannot find the complaint in our reports or the Bancnet system. " +
        "We recommend that the client visits the nearest bank branch to file a formal complaint.";

    public const string SuccessfulText =
        "Upon checking, this was a successful transaction and is included in the (DATE) settlement. " +
        "Please ask the cardholder to check their account. If it was debited, kindly provide a copy " +
        "of the cardholder's bank statement or proof of debit so we can investigate further.";

    public const string InternalReportsOnlyText =
        "This transaction is successfully rejected and the account is not debited. " +
        "Please ask the cardholder to check their account. If its debited ,kindly provide a copy " +
        "of the cardholder's bank statement or proof of debit so we can investigate further";

    public const string AwaitingReportsText =
        "The transaction date is today, so the settlement reports are not yet available. " +
        "We will verify this transaction once tomorrow's reports are published and follow up with the result.";

    public static EmailReplySelection? Select(
        TicketRecord ticket, string? bankMnemonic, string? settlementDate, DateTime? nowUtc = null)
    {
        if (ticket.ReviewReason == "AwaitingReports")
            return new("AwaitingReports", AwaitingReportsText);

        if (ticket.BssProcessed)
        {
            if (string.Equals(ticket.Remarks, "Payable", StringComparison.OrdinalIgnoreCase))
                return new("Payable", PayableText);

            if (string.Equals(ticket.Remarks, "REVERSAL", StringComparison.OrdinalIgnoreCase))
            {
                var days = ((nowUtc ?? DateTime.UtcNow).Date - ticket.TransactionDate.Date).Days;
                return days <= 3
                    ? new EmailReplySelection("ReversalWithin3Days", ReversalWithin3DaysText)
                    : new EmailReplySelection("ReversalAfter3Days",
                        Substitute(ReversalAfter3DaysText, bankMnemonic, settlementDate));
            }

            if (string.Equals(ticket.Remarks, "Successful", StringComparison.OrdinalIgnoreCase))
                return new("Successful", Substitute(SuccessfulText, bankMnemonic, settlementDate));
        }

        if (ticket.Status == TicketStatus.NotFound ||
            ticket.ReviewReason is "NotFound" or "CardNotFound")
            return new("NotFound", NotFoundText);

        if (!ticket.BssProcessed && ticket.Status == TicketStatus.Verified &&
            string.IsNullOrWhiteSpace(ticket.Remarks))
            return new("InternalReportsOnly", InternalReportsOnlyText);

        return null;
    }

    public static string Substitute(string template, string? bankMnemonic, string? settlementDate)
    {
        var date = !string.IsNullOrWhiteSpace(settlementDate)
            ? settlementDate
            : "";
        return template
            .Replace("(BANK MNEMONIC)", string.IsNullOrWhiteSpace(bankMnemonic) ? "" : bankMnemonic.Trim())
            .Replace("(DATE)", date);
    }

    /// <summary>Subject for a threaded reply; avoids doubling "Re: ".</summary>
    public static string Subject(string? originalSubject)
    {
        var subject = (originalSubject ?? "").Trim();
        return subject.StartsWith("Re:", StringComparison.OrdinalIgnoreCase)
            ? subject
            : "Re: " + subject;
    }
}
