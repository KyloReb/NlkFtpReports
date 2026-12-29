using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class EmailReplyTemplatesTests
{
    private static readonly DateTime Today = new(2026, 12, 29);

    [Fact]
    public void PayableTemplateMatchesPlanExactly()
    {
        var ticket = new TicketRecord { Status = TicketStatus.Verified, BssProcessed = true, Remarks = "Payable" };
        var reply = EmailReplyTemplates.Select(ticket, "UBP", "12/23/2026", Today);

        Assert.Equal("Payable", reply!.TemplateKey);
        Assert.Equal(
            "Upon review, this transaction has already been reported to the issuing bank's recon. " +
            "Please check the account for the credit within 2 to 3 banking days.", reply!.Body);
    }

    [Fact]
    public void ReversalWithinThreeDaysUsesShortTemplate()
    {
        var ticket = new TicketRecord
        {
            Status = TicketStatus.Verified, BssProcessed = true, Remarks = "REVERSAL",
            TransactionDate = Today.AddDays(-3)
        };
        var reply = EmailReplyTemplates.Select(ticket, "UBP", "12/26/2026", Today);

        Assert.Equal("ReversalWithin3Days", reply!.TemplateKey);
        Assert.Contains("The transaction has been reversed. Please ask the cardholder to check their account", reply!.Body);
        Assert.DoesNotContain("bank statement", reply!.Body);
    }

    [Fact]
    public void ReversalAfterThreeDaysIncludesStatementRequestAndBankMnemonic()
    {
        var ticket = new TicketRecord
        {
            Status = TicketStatus.Verified, BssProcessed = true, Remarks = "REVERSAL",
            TransactionDate = Today.AddDays(-4)
        };
        var reply = EmailReplyTemplates.Select(ticket, "UBP", "12/25/2026", Today);

        Assert.Equal("ReversalAfter3Days", reply!.TemplateKey);
        Assert.Contains("within 2 to 3 banking days.\n\nIf the amount remains uncredited", reply!.Body);
        Assert.Contains("investigate further with UBP.", reply!.Body);
        Assert.DoesNotContain("(BANK MNEMONIC)", reply!.Body);
    }

    [Fact]
    public void NotFoundTemplateMatchesPlanExactly()
    {
        var ticket = new TicketRecord { Status = TicketStatus.NotFound, ReviewReason = "CardNotFound" };
        var reply = EmailReplyTemplates.Select(ticket, null, null, Today);

        Assert.Equal("NotFound", reply!.TemplateKey);
        Assert.Equal(
            "Since we cannot find the complaint in our reports or the Bancnet system. " +
            "We recommend that the client visits the nearest bank branch to file a formal complaint.", reply!.Body);
    }

    [Fact]
    public void SuccessfulTemplateSubstitutesDate()
    {
        var ticket = new TicketRecord
        {
            Status = TicketStatus.Verified, BssProcessed = true, Remarks = "Successful",
            TransactionDate = new DateTime(2026, 12, 23)
        };
        var reply = EmailReplyTemplates.Select(ticket, "UBP", "12/23/2026", Today);

        Assert.Equal("Successful", reply!.TemplateKey);
        Assert.Contains("included in the 12/23/2026 settlement", reply!.Body);
        Assert.DoesNotContain("(DATE)", reply!.Body);
    }

    [Fact]
    public void InternalReportsOnlyTemplateMatchesPlanExactly()
    {
        var ticket = new TicketRecord { Status = TicketStatus.Verified, BssProcessed = false };
        var reply = EmailReplyTemplates.Select(ticket, null, null, Today);

        Assert.Equal("InternalReportsOnly", reply!.TemplateKey);
        Assert.Equal(
            "This transaction is successfully rejected and the account is not debited. " +
            "Please ask the cardholder to check their account. If its debited ,kindly provide a copy " +
            "of the cardholder's bank statement or proof of debit so we can investigate further",
            reply!.Body);
    }

    [Fact]
    public void AwaitingReportsTicketGetsNextDayTemplateNotNotFound()
    {
        var ticket = new TicketRecord
        {
            Status = TicketStatus.NotFound, ReviewReason = "AwaitingReports",
            TransactionDate = Today
        };
        var reply = EmailReplyTemplates.Select(ticket, null, null, Today);

        Assert.Equal("AwaitingReports", reply!.TemplateKey);
        Assert.Contains("tomorrow", reply!.Body);
    }

    [Fact]
    public void SubjectAndHeadersThreadWithOriginalMessage()
    {
        Assert.Equal("Re: Disputed debit", EmailReplyTemplates.Subject("Disputed debit"));
        Assert.Equal("Re: Disputed debit", EmailReplyTemplates.Subject("Re: Disputed debit"));
    }
}
