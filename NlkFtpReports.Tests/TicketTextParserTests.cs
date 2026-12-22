using NlkFtpReports.Services;
using Xunit;

namespace NlkFtpReports.Tests;

public class TicketTextParserTests
{
    private const string Format1 =
        "Name: ARTEMIO L. CLARIDAD\n" +
        "Amount Debited: ₱3,918.00\n" +
        "Account No.: 3976-0477-10\n" +
        "Issuer: LANDBANK \n" +
        "\n" +
        "Date of Debit: DECEMBER 15, 2026";

    private const string Format2 =
        "Terminal & Branch:                   01110002 - DUMAGUETE\n" +
        "Cardholder's name:                  Montinod, Christian Hannah V.\n" +
        "Amount Debited:                       Php. 7,510.00\n" +
        "Date and time of transaction:   December 15, 2026 ; 11:54 am\n" +
        "Card number:                           4895 0416 0185 6812\n" +
        "Account number:                      003400555554\n" +
        "Depository Bank:                      BDO";

    private const string Format3 =
        "Date: DECEMBER 10 2026\n" +
        "\n" +
        " Name: ROGELIO GASPAR\n" +
        "ATM: landbank \n" +
        " Account #: SA 4748-4404-0031-3588\n" +
        " Amount: 6,400";

    [Fact]
    public void Format1_AccountOnly_WithInternalBlankLine()
    {
        var result = Assert.Single(TicketTextParser.ParseAll(Format1));
        Assert.NotNull(result.Item);
        Assert.Equal("", result.Item!.CardNumber);
        Assert.Equal("3976047710", result.Item.AccountNo);
        Assert.Equal(new DateTime(2026, 12, 15), result.Item.Date);
        Assert.Equal("", result.Item.TraceNo);
        Assert.Contains("ARTEMIO L. CLARIDAD", result.Item.ReferenceText);
        Assert.Equal("ARTEMIO L. CLARIDAD", result.Item.AccountName);
        Assert.Contains("LANDBANK", result.Item.ReferenceText);
    }

    [Fact]
    public void Format2_CardAndAccount_TerminalIsNotTrace()
    {
        var result = Assert.Single(TicketTextParser.ParseAll(Format2));
        Assert.NotNull(result.Item);
        Assert.Equal("4895041601856812", result.Item!.CardNumber);
        Assert.Equal("003400555554", result.Item.AccountNo);
        Assert.Equal(new DateTime(2026, 12, 15), result.Item.Date);
        Assert.Equal("", result.Item.TraceNo);
        Assert.Contains("01110002", result.Item.ReferenceText);
        Assert.Equal("Montinod, Christian Hannah V.", result.Item.AccountName);
    }

    [Fact]
    public void Format3_StripsSaPrefixAndDashes()
    {
        var result = Assert.Single(TicketTextParser.ParseAll(Format3));
        Assert.NotNull(result.Item);
        Assert.Equal("4748440400313588", result.Item!.AccountNo);
        Assert.Equal(new DateTime(2026, 12, 10), result.Item.Date);
        Assert.Contains("ROGELIO GASPAR", result.Item.ReferenceText);
    }

    [Fact]
    public void MultipleBlocksBecomeSeparateTickets()
    {
        var results = TicketTextParser.ParseAll(Format1 + "\n\n\n" + Format2);
        Assert.Equal(2, results.Count);
        Assert.All(results, r => Assert.NotNull(r.Item));
    }

    [Fact]
    public void AllThreeFormatsTogether_ProduceThreeTickets()
    {
        var results = TicketTextParser.ParseAll(
            Format1 + "\n\n\n" + Format2 + "\n\n\n" + Format3);
        Assert.Equal(3, results.Count);
        Assert.All(results, r => Assert.NotNull(r.Item));
        Assert.Equal("3976047710", results[0].Item!.AccountNo);
        Assert.Equal("4895041601856812", results[1].Item!.CardNumber);
        Assert.Equal("4748440400313588", results[2].Item!.AccountNo);
        Assert.Equal(new DateTime(2026, 12, 10), results[2].Item!.Date);
    }

    [Fact]
    public void BlockWithoutIdentifierIsSkipped()
    {
        var result = Assert.Single(TicketTextParser.ParseAll("Name: Nobody\nDate: December 15, 2026"));
        Assert.Null(result.Item);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public void PastedAmountFillsAmountField()
    {
        const string sample =
            "Name: MERLINA D. ALABA\n" +
            "Amount Debited: ₱4,218.00\n" +
            "Account No.: 1285-0382-31\n" +
            "Date of Debit: DECEMBER 15, 2026";

        var result = Assert.Single(TicketTextParser.ParseAll(sample));

        Assert.NotNull(result.Item);
        Assert.Equal("₱4,218.00", result.Item!.Amount);
    }

    [Fact]
    public void PastedNameFillsAccountNameField()
    {
        const string sample =
            "Name: MERLINA D. ALABA\n" +
            "Amount Debited: ₱4,218.00\n" +
            "Account No.: 1285-0382-31\n" +
            "Issuer: LANDBANK\n" +
            "\n" +
            "Date of Debit: DECEMBER 15, 2026";

        var result = Assert.Single(TicketTextParser.ParseAll(sample));

        Assert.NotNull(result.Item);
        Assert.Equal("MERLINA D. ALABA", result.Item!.AccountName);
        Assert.Equal("1285038231", result.Item.AccountNo);
        Assert.Equal(new DateTime(2026, 12, 15), result.Item.Date);
    }

    private const string CardWithoutColon =
        "NAME: CLYDE SENTI\n" +
        "CARD NO. 4748 4422 4009 2927 \n" +
        "ACCOUNT NO: SA 2245 0061 04\n" +
        "AMOUNT: 23,400\n" +
        "DATE: 12/15/26\n" +
        "CERVANTES BRANCH";

    [Fact]
    public void ParsesCardLabelWithoutColon()
    {
        var result = Assert.Single(TicketTextParser.ParseAll(CardWithoutColon));
        Assert.NotNull(result.Item);
        Assert.Equal("4748442240092927", result.Item!.CardNumber);
        Assert.Equal("2245006104", result.Item.AccountNo);
        Assert.Equal(new DateTime(2026, 12, 15), result.Item.Date);
        Assert.Contains("CLYDE SENTI", result.Item.ReferenceText);
    }

    [Theory]
    [InlineData("CARD NUMBER 4748 4422 4009 2927")]
    [InlineData("CARD NO 4748 4422 4009 2927")]
    [InlineData("CARD #4748442240092927")]
    [InlineData("CARD NO.: 4748 4422 4009 2927")]
    public void ParsesCardLabelVariants(string cardLine)
    {
        var text = cardLine + "\nDATE: 12/15/26";
        var result = Assert.Single(TicketTextParser.ParseAll(text));
        Assert.NotNull(result.Item);
        Assert.Equal("4748442240092927", result.Item!.CardNumber);
        Assert.Equal(new DateTime(2026, 12, 15), result.Item.Date);
    }
}
