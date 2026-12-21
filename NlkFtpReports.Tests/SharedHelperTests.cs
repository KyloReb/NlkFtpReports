using NlkFtpReports.Models;
using NlkFtpReports.Services;
using Xunit;

namespace NlkFtpReports.Tests;

public class TicketValidatorTests
{
    [Fact]
    public void RequiresCardOrAccount() =>
        Assert.Equal("Enter a card number or an account number.",
            TicketValidator.Validate(new TicketSubmitItem { Date = DateTime.Today }));

    [Fact]
    public void RequiresDate() =>
        Assert.Equal("Select the transaction date.",
            TicketValidator.Validate(new TicketSubmitItem { CardNumber = "5318260057058725" }));

    [Fact]
    public void RejectsTooShortMaskedCard() =>
        Assert.Contains("at least 4 digits", TicketValidator.Validate(new TicketSubmitItem
        {
            CardNumber = "**25",
            Date = DateTime.Today
        })!);

    [Fact]
    public void RejectsTooManyDigits() =>
        Assert.Contains("more than 19 digits", TicketValidator.Validate(new TicketSubmitItem
        {
            CardNumber = "12345678901234567890",
            Date = DateTime.Today
        })!);

    [Fact]
    public void AcceptsValidSeparatedCard() =>
        Assert.Null(TicketValidator.Validate(new TicketSubmitItem
        {
            CardNumber = "5318 2600\n5705-8725",
            Date = DateTime.Today,
            TraceNo = "127 002"
        }));
}

public class ArchiveDateParserTests
{
    [Theory]
    [InlineData("NLK_Reports_01-01-2026.rar", 2026, 1, 1)]
    [InlineData("DATR_000003_10000127_01-01-2026.TXT", 2026, 1, 1)]
    [InlineData("NLK_Reports_12-31-2025.rar", 2025, 12, 31)]
    public void ParsesFilenames(string name, int year, int month, int day)
    {
        Assert.True(ArchiveDateParser.TryParseFileNameDate(name, out var date));
        Assert.Equal(new DateTime(year, month, day), date);
    }

    [Fact]
    public void ReturnsFalseWithoutDate() =>
        Assert.False(ArchiveDateParser.TryParseFileNameDate("report.txt", out _));
}

public class TransactionRowParserTests
{
    private const string RealRow =
        "            1/1/2026 10:40:21     532720  127002  127002    BAL   " +
        "0000000075970257  5318260057058725             0.00           0.00";

    [Fact]
    public void ParsesRealTransactionRow()
    {
        Assert.True(TransactionRowParser.TryParse(RealRow, out var row));
        Assert.Equal(new DateTime(2026, 1, 1), row.Date);
        Assert.Equal("127002", row.Trace);
        Assert.Equal("0000000075970257", row.Account);
        Assert.Equal("5318260057058725", row.Card);
    }

    [Fact]
    public void RecognizesHeader() =>
        Assert.True(TransactionRowParser.IsHeader(
            "  DATE/TIME   SEQ NO   TRACE NO   ACCOUNT NUMBER   CARD NUMBER  TRAN AMOUNT"));

    [Fact]
    public void IgnoresNonTransactionLine() =>
        Assert.False(TransactionRowParser.TryParse("RUN DATE 1/2/2026", out _));
}
