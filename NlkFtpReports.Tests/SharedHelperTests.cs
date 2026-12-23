using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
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

public class AmountParserTests
{
    [Theory]
    [InlineData("₱4,218.00", 4218.00)]
    [InlineData("23,400", 23400)]
    [InlineData("(635.00)", 635.00)]
    [InlineData(" 1 234.56 ", 1234.56)]
    public void ParsesAmounts(string input, decimal expected)
    {
        Assert.True(AmountParser.TryParse(input, out var amount));
        Assert.Equal(expected, amount);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    public void ReturnsFalseForInvalid(string input) =>
        Assert.False(AmountParser.TryParse(input, out _));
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
        Assert.Equal("10:40:21", row.Time);
        Assert.Equal("532720", row.Seq);
        Assert.Equal("127002", row.Atm);
        Assert.Equal("BAL", row.Code);
        Assert.Equal("0.00", row.Amount);
        Assert.Equal("0.00", row.Fee);
    }

    [Fact]
    public void RecognizesHeader() =>
        Assert.True(TransactionRowParser.IsHeader(
            "  DATE/TIME   SEQ NO   TRACE NO   ACCOUNT NUMBER   CARD NUMBER  TRAN AMOUNT"));

    [Fact]
    public void IgnoresNonTransactionLine() =>
        Assert.False(TransactionRowParser.TryParse("RUN DATE 1/2/2026", out _));

    [Fact]
    public void KeepsMaskedCardAsPrinted()
    {
        var line = "12/15/2026 08:32:40   732214  120488  120488    CWD   " +
                   "1285038231  474844******0543   4,218.00   51";
        Assert.True(TransactionRowParser.TryParse(line, out var row));
        Assert.Equal("474844******0543", row.Card);
        Assert.Equal("1285038231", row.Account);
    }

    [Fact]
    public void ParsesReversalAmounts()
    {
        var row = "12/19/2026 18:06:02   708174  020613  020613    CWC   " +
                  "2323913841825  5286672320838980   (635.00)   (35.00)";
        Assert.True(TransactionRowParser.TryParse(row, out var parsed));
        Assert.Equal("(635.00)", parsed.Amount);
        Assert.Equal("(35.00)", parsed.Fee);
        Assert.True(parsed.IsReversal);
    }

    [Fact]
    public void ParsesGhlLayoutWithTagAndRateColumns()
    {
        var row = "            12/9/2026 12:11:20    573119  018940  018940    BAL   " +
                  "109651139417      416296******1872               0.00   FLT    10.00       0.00";
        Assert.True(TransactionRowParser.TryParse(row, out var parsed));
        Assert.Equal("0.00", parsed.Amount);
        Assert.Equal("", parsed.Fee);
        Assert.Equal("416296******1872", parsed.Card);
        Assert.False(parsed.IsReversal);

        var nonzero = row.Replace("               0.00", "           1,430.00");
        Assert.True(TransactionRowParser.TryParse(nonzero, out var parsed2));
        Assert.Equal("1,430.00", parsed2.Amount);
        Assert.Equal("", parsed2.Fee);
    }
}

public class PrimaryEvidenceTests
{
    internal const string GhlLine =
        "            12/9/2026 12:11:20    573119  018940  018940    BAL   " +
        "109651139417      416296******1872               0.00   FLT    10.00       0.00";
    internal const string DatrLine =
        "            12/9/2026 12:11:20    573119  018940  018940    BAL   " +
        "109651139417      4162960188571872             0.00           0.00";

    [Fact]
    public void CompletenessRanksFullUnmaskedRowAboveMaskedGhlRow()
    {
        Assert.True(TransactionRowParser.TryParse(GhlLine, out var ghl));
        Assert.True(TransactionRowParser.TryParse(DatrLine, out var datr));
        Assert.True(TransactionRowParser.Completeness(datr) > TransactionRowParser.Completeness(ghl));
    }

    [Fact]
    public void PrimaryLinePrefersCompleteSiblingRowForSameTransaction()
    {
        var ghl = new TicketEvidence { IsPrimary = true, MatchedLine = GhlLine };
        var datr = new TicketEvidence { MatchedLine = DatrLine };
        Assert.Equal(DatrLine, TicketEvidencePresenter.PrimaryLine(new[] { ghl, datr }));
        Assert.Same(datr, TicketEvidencePresenter.PrimaryEvidence(new[] { ghl, datr }));
    }

    [Fact]
    public void PrimaryLineIgnoresCompleteRowFromDifferentTransaction()
    {
        var ghl = new TicketEvidence { IsPrimary = true, MatchedLine = GhlLine };
        var other = new TicketEvidence { MatchedLine = DatrLine.Replace("573119", "573120") };
        Assert.Equal(GhlLine, TicketEvidencePresenter.PrimaryLine(new[] { ghl, other }));
    }

    [Fact]
    public void SheetAmountUsesCompletePrimaryLine()
    {
        var evidences = new[]
        {
            new TicketEvidence { IsPrimary = true, MatchedLine = GhlLine },
            new TicketEvidence { MatchedLine = DatrLine }
        };
        var ticket = new TicketRecord
        {
            Status = TicketStatus.Verified,
            MatchBasis = MatchBasis.Account,
            Confidence = Confidence.Medium,
            TransactionDate = new DateTime(2026, 12, 9),
            TraceEntered = "018940",
            CardEntered = "4162960188571872",
            AccountEntered = "109651139417",
            Evidences = evidences.ToList()
        };
        var bins = new BinService(NullLogger<BinService>.Instance, new ConfigurationBuilder().Build());
        var row = ComplaintSheetRow.FromTicket(ticket, evidences, bins, null);
        Assert.Equal(0m, row[4]);
    }
}

public class BssFieldsTests
{
    private const string GhlLine =
        "            12/9/2026 12:11:20    573119  018940  018940    BAL   " +
        "109651139417      416296******1872               0.00   FLT    10.00       0.00";
    private const string DatrLine =
        "            12/9/2026 12:11:20    573119  018940  018940    BAL   " +
        "109651139417      4162960188571872             0.00           0.00";

    [Fact]
    public void FormatsMmDdYyyyAndReadsResolvedTraceWhenEnteredTraceIsBlank()
    {
        var ticket = new TicketRecord
        {
            TransactionDate = new DateTime(2026, 12, 9),
            CardEntered = "4162960188571872",
            AccountEntered = "109651139417",
            TraceEntered = ""
        };
        Assert.True(TransactionRowParser.TryParse(DatrLine, out var row));
        var fields = TicketEvidencePresenter.BssFields(ticket, row);
        Assert.Equal("12/09/2026", fields.Date);
        Assert.Equal("4162960188571872", fields.Card);
        Assert.Equal("109651139417", fields.Account);
        Assert.Equal("018940", fields.Trace);
    }

    [Fact]
    public void SkipsMaskedValuesAndUsesReconciledCard()
    {
        var ticket = new TicketRecord
        {
            TransactionDate = new DateTime(2026, 12, 9),
            CardEntered = "4162960188571872",
            AccountEntered = "109651139417"
        };
        Assert.True(TransactionRowParser.TryParse(GhlLine, out var row));
        var fields = TicketEvidencePresenter.BssFields(ticket, row);
        Assert.Equal("4162960188571872", fields.Card);
        Assert.Equal("018940", fields.Trace);
    }

    [Fact]
    public void NotFoundFallsBackToEnteredFields()
    {
        var ticket = new TicketRecord
        {
            TransactionDate = new DateTime(2026, 12, 16),
            CardEntered = "",
            AccountEntered = "1285038231",
            TraceEntered = ""
        };
        var fields = TicketEvidencePresenter.BssFields(ticket, null);
        Assert.Equal("12/16/2026", fields.Date);
        Assert.Equal("", fields.Card);
        Assert.Equal("1285038231", fields.Account);
        Assert.Equal("", fields.Trace);
    }

    [Fact]
    public void MissingValuesReturnEmptyStrings()
    {
        var fields = TicketEvidencePresenter.BssFields(new TicketRecord(), null);
        Assert.Equal(("", "", "", "", ""), fields);
    }

    [Fact]
    public void AmountUsesTicketAmountWhenNoMatchedRow()
    {
        var ticket = new TicketRecord { Amount = 4218m };
        var fields = TicketEvidencePresenter.BssFields(ticket, null);
        Assert.Equal("4218.00", fields.Amount);
    }

    [Fact]
    public void AmountUsesParsedRowWhenTicketAmountIsBlank()
    {
        Assert.True(TransactionRowParser.TryParse(DatrLine, out var row));
        var fields = TicketEvidencePresenter.BssFields(new TicketRecord(), row);
        Assert.Equal("0.00", fields.Amount);
    }
}

public class EffectiveAmountTests
{
    private const string DebitLine =
        "            12/15/2026 08:32:40   732214  120488  120488    CWD   " +
        "1285038231         474844******0543        4,218.00      51";
    private const string ReversalLine =
        "            12/15/2026 08:32:40   732214  120488  120488    CWD   " +
        "1285038231         474844******0543       (635.00)       51";

    [Fact]
    public void SubmittedAmountWinsOverMatchedLine()
    {
        var ticket = new TicketRecord { Amount = 100m, MatchedLine = DebitLine };
        Assert.Equal(100m, TicketEvidencePresenter.EffectiveAmount(ticket));
    }

    [Fact]
    public void FallsBackToMatchedLineAmount()
    {
        var ticket = new TicketRecord { MatchedLine = DebitLine };
        Assert.Equal(4218m, TicketEvidencePresenter.EffectiveAmount(ticket));
    }

    [Fact]
    public void StripsParenthesesOnReversalAmount()
    {
        var ticket = new TicketRecord { MatchedLine = ReversalLine };
        Assert.Equal(635m, TicketEvidencePresenter.EffectiveAmount(ticket));
    }

    [Fact]
    public void ReturnsNullWhenNoAmountExists()
    {
        Assert.Null(TicketEvidencePresenter.EffectiveAmount(new TicketRecord()));
    }

    [Fact]
    public void PicksNonZeroDebitFromEvidencesWhenMatchedLineIsZero()
    {
        var ticket = new TicketRecord { MatchedLine = DebitLine.Replace("4,218.00", "0.00") };
        var evidences = new[]
        {
            new TicketEvidence { MatchedLine = ticket.MatchedLine, IsPrimary = true },
            new TicketEvidence { MatchedLine = DebitLine }
        };
        Assert.Equal(4218m, TicketEvidencePresenter.EffectiveAmount(ticket, evidences));
    }

    [Fact]
    public void PrefersNonReversalDebitOverReversalAmount()
    {
        var ticket = new TicketRecord();
        var evidences = new[]
        {
            new TicketEvidence { MatchedLine = ReversalLine },
            new TicketEvidence { MatchedLine = DebitLine }
        };
        Assert.Equal(4218m, TicketEvidencePresenter.EffectiveAmount(ticket, evidences));
        Assert.Equal(635m, TicketEvidencePresenter.EffectiveAmount(ticket, new[] { evidences[0] }));
    }

    [Fact]
    public void FallsBackToZeroWhenAllAmountsAreZero()
    {
        var ticket = new TicketRecord { MatchedLine = DebitLine.Replace("4,218.00", "0.00") };
        Assert.Equal(0m, TicketEvidencePresenter.EffectiveAmount(ticket,
            new[] { new TicketEvidence { MatchedLine = ticket.MatchedLine } }));
    }
}

public class BssCompareStateTests
{
    [Fact]
    public void SnapshotCarriesResolvedBssFields()
    {
        Assert.True(TransactionRowParser.TryParse(PrimaryEvidenceTests.DatrLine, out var row));
        var ticket = new TicketRecord
        {
            Id = 5,
            DailyNumber = 2,
            Status = TicketStatus.Verified,
            TransactionDate = new DateTime(2026, 12, 9),
            CardEntered = "4162960188571872",
            AccountEntered = "109651139417"
        };
        var state = new BssCompareState();
        var snapshot = state.Set(ticket, row);

        Assert.Equal(5, snapshot.TicketId);
        Assert.Equal(2, snapshot.DailyNumber);
        Assert.Equal("Verified", snapshot.Status);
        Assert.Equal("12/09/2026", snapshot.Date);
        Assert.Equal("4162960188571872", snapshot.Card);
        Assert.Equal("109651139417", snapshot.Account);
        Assert.Equal("018940", snapshot.Trace);
        Assert.Equal("0.00", snapshot.Amount);
        Assert.Same(snapshot, state.Current);
    }

    [Fact]
    public void SnapshotCarriesReversalFlag()
    {
        var state = new BssCompareState();
        var snapshot = state.Set(new TicketRecord { Id = 7, HasReversal = true }, null);
        Assert.True(snapshot.HasReversal);
        Assert.True(state.SetRemarks("")!.HasReversal);
    }
}

public class BssClassificationTests
{
    private const string ZeroDatr =
        "            12/9/2026 12:11:20    573119  018940  018940    BAL   " +
        "109651139417      4162960188571872             0.00           0.00";
    private const string DebitDatr =
        "            12/15/2026 08:32:40   732214  120488  120488    CWD   " +
        "1285038231         474844******0543        4,218.00      51";

    [Fact]
    public void PayableWhenDatrAmountIsZeroAndBssHasAmount()
    {
        Assert.True(TransactionRowParser.TryParse(ZeroDatr, out var row));
        var result = BssClassification.Evaluate("Payable", row, 9210m, null);
        Assert.True(result.Ok);
        Assert.Equal("Payable", result.Remarks);
    }

    [Fact]
    public void PayableRejectsNonZeroDatrOrMissingBssAmount()
    {
        Assert.True(TransactionRowParser.TryParse(DebitDatr, out var row));
        Assert.False(BssClassification.Evaluate("Payable", row, 4218m, null).Ok);
        Assert.True(TransactionRowParser.TryParse(ZeroDatr, out var zero));
        Assert.False(BssClassification.Evaluate("Payable", zero, null, null).Ok);
    }

    [Fact]
    public void SuccessfulWhenTraceAndAmountMatch()
    {
        Assert.True(TransactionRowParser.TryParse(DebitDatr, out var row));
        var result = BssClassification.Evaluate("Successful", row, 4218.00m, "120488");
        Assert.True(result.Ok);
        Assert.Equal("Successful", result.Remarks);
    }

    [Fact]
    public void SuccessfulRejectsMismatchedAmountOrTrace()
    {
        Assert.True(TransactionRowParser.TryParse(DebitDatr, out var row));
        Assert.False(BssClassification.Evaluate("Successful", row, 4000m, "120488").Ok);
        Assert.False(BssClassification.Evaluate("Successful", row, 4218m, "999999").Ok);
    }

    [Fact]
    public void PayableWithoutDatrRowRequiresBssAmount()
    {
        var result = BssClassification.Evaluate("Payable", null, 9210m, null);
        Assert.True(result.Ok);
        Assert.Equal("Payable", result.Remarks);
        Assert.False(BssClassification.Evaluate("Payable", null, null, null).Ok);
        Assert.False(BssClassification.Evaluate("Payable", null, 0m, null).Ok);
    }

    [Fact]
    public void SuccessfulWithoutDatrRowIsRejected()
    {
        Assert.False(BssClassification.Evaluate("Successful", null, 4218m, "120488").Ok);
    }

    [Fact]
    public void ReversalAcceptedWithoutDatrRowOrBssAmount()
    {
        var result = BssClassification.Evaluate("Reversal", null, null, null);
        Assert.True(result.Ok);
        Assert.Equal("REVERSAL", result.Remarks);
    }
}
