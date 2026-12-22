using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NlkFtpReports.Models;
using NlkFtpReports.Services;
using Xunit;

namespace NlkFtpReports.Tests;

public class ComplaintSheetRowTests
{
    private const string NormalRow =
        "            1/1/2026 10:40:21     532720  127002  127002    BAL   " +
        "0000000075970257  5318260057058725             250.00           0.00";

    private const string ReversalRow =
        "12/19/2026 18:06:02   708174  020613  020613    CWC   " +
        "2323913841825  5286672320838980   (635.00)   (35.00)";

    private static BinService CreateBins()
    {
        var path = Path.Combine(Path.GetTempPath(),
            "nlk-bins-test-" + Guid.NewGuid().ToString("N") + ".csv");
        File.WriteAllText(path,
            "Bin,Bank,Mnemonic,CardName,CardType,Section\n" +
            "531826,Test Bank,TST,Test Card,Debit,Test\n");

        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["NlkFtpSettings:BinDataPath"] = path
            })
            .Build();

        var bins = new BinService(NullLogger<BinService>.Instance, config);
        File.Delete(path);
        return bins;
    }

    private static TicketRecord Ticket(TicketStatus status = TicketStatus.Verified) => new()
    {
        CardEntered = "5318260057058725",
        AccountEntered = "0000000075970257",
        TraceEntered = "127002",
        TransactionDate = new DateTime(2026, 12, 19),
        Status = status
    };

    [Fact]
    public void MapsAllTenColumnsWithRemarksInFindings()
    {
        var ticket = Ticket();
        ticket.MerchantName = "Cavite APC Lending Company Inc.";
        ticket.Remarks = "Payable";
        var evidences = new[] { new TicketEvidence { MatchedLine = NormalRow, IsPrimary = true } };

        var row = ComplaintSheetRow.FromTicket(ticket, evidences, CreateBins(), "JUAN DELA CRUZ");

        Assert.Equal(10, row.Length);
        Assert.Equal("", row[0]);                                    // A — blank
        Assert.Equal("Cavite APC Lending Company Inc.", row[1]);     // B — merchant's name
        Assert.Equal("127002", row[2]);                              // C — trace
        Assert.Equal("19-Dec-26", row[3]);                           // D — dd-MMM-yy
        Assert.Equal(250.00m, row[4]);                               // E — positive amount
        Assert.Equal("5318260057058725", row[5]);                    // F — full card
        Assert.Equal("0000000075970257", row[6]);                    // G — full account
        Assert.Equal("JUAN DELA CRUZ", row[7]);                      // H — account name
        Assert.Equal("Payable", row[8]);                             // I — findings / remarks
        Assert.Equal("TST", row[9]);                                 // J — BIN mnemonic
    }

    [Fact]
    public void ReversalOverridesRemarksInFindings()
    {
        var ticket = Ticket();
        ticket.HasReversal = true;
        ticket.Remarks = "Payable";
        var evidences = new[] { new TicketEvidence { MatchedLine = ReversalRow, IsPrimary = true } };

        var row = ComplaintSheetRow.FromTicket(ticket, evidences, CreateBins(), null);

        Assert.Equal("REVERSAL", row[8]);
    }

    [Fact]
    public void MapsMerchantNameToColumnB()
    {
        var ticket = Ticket();
        ticket.MerchantName = "Cavite APC Lending Company Inc.";
        var evidences = new[] { new TicketEvidence { MatchedLine = NormalRow, IsPrimary = true } };

        var row = ComplaintSheetRow.FromTicket(ticket, evidences, CreateBins(), null);

        Assert.Equal("Cavite APC Lending Company Inc.", row[1]);
    }

    [Fact]
    public void SubmittedAmountOverridesEvidenceAmount()
    {
        var ticket = Ticket();
        ticket.Amount = 999.50m;
        var evidences = new[] { new TicketEvidence { MatchedLine = NormalRow, IsPrimary = true } };

        var row = ComplaintSheetRow.FromTicket(ticket, evidences, CreateBins(), null);

        Assert.Equal(999.50m, row[4]);
    }

    [Fact]
    public void ReversalOverridesFindingsAndStripsParentheses()
    {
        var ticket = Ticket();
        ticket.HasReversal = true;
        var evidences = new[] { new TicketEvidence { MatchedLine = ReversalRow, IsPrimary = true } };

        var row = ComplaintSheetRow.FromTicket(ticket, evidences, CreateBins(), null);

        Assert.Equal(635.00m, row[4]);
        Assert.Equal("REVERSAL", row[8]);
    }

    [Theory]
    [InlineData(TicketStatus.Verified, "pending")]
    [InlineData(TicketStatus.NeedsReview, "pending")]
    [InlineData(TicketStatus.NotFound, "not found")]
    public void FindingsFollowStatus(TicketStatus status, string expected)
    {
        var evidences = new[] { new TicketEvidence { MatchedLine = NormalRow, IsPrimary = true } };

        var row = ComplaintSheetRow.FromTicket(Ticket(status), evidences, CreateBins(), null);

        Assert.Equal(expected, row[8]);
    }

    [Fact]
    public void NoBinMatchLeavesMnemonicBlank()
    {
        var ticket = Ticket();
        ticket.CardEntered = "9999999999999999";
        var evidences = new[] { new TicketEvidence { MatchedLine = NormalRow, IsPrimary = true } };

        var row = ComplaintSheetRow.FromTicket(ticket, evidences, CreateBins(), null);

        Assert.Equal("", row[9]);
    }

    [Fact]
    public void MissingNameAndAmountAreBlank()
    {
        var row = ComplaintSheetRow.FromTicket(Ticket(TicketStatus.NotFound),
            Array.Empty<TicketEvidence>(), CreateBins(), null);

        Assert.Equal("", row[4]);
        Assert.Equal("", row[7]);
    }

    [Theory]
    [InlineData("Name: ARTEMIO L. CLARIDAD", "ARTEMIO L. CLARIDAD")]
    [InlineData("Cardholder's name: Montinod, Christian Hannah V.", "Montinod, Christian Hannah V.")]
    [InlineData("Issuer: LANDBANK\n Name: ROGELIO GASPAR", "ROGELIO GASPAR")]
    public void ExtractsNameFromReferenceLines(string reference, string expected) =>
        Assert.Equal(expected, ComplaintSheetRow.ExtractAccountName(reference));

    [Fact]
    public void ReturnsNoNameWhenClientDidNotSendOne() =>
        Assert.Null(ComplaintSheetRow.ExtractAccountName("Issuer: LANDBANK\nAmount Debited: 100.00"));

    [Fact]
    public void FillsMissingAccountFromPrimaryEvidence()
    {
        var ticket = Ticket();
        ticket.AccountEntered = "";
        ticket.AccountNormalized = "";
        ticket.Evidences.Add(new TicketEvidence { MatchedLine = NormalRow, IsPrimary = true });

        ComplaintSheetRow.ReconcileIdentifiers(ticket);

        Assert.Equal("0000000075970257", ticket.AccountEntered);
        Assert.Equal("0000000075970257", ticket.AccountNormalized);
        Assert.Equal("5318260057058725", ticket.CardEntered);
    }

    [Fact]
    public void FillsMissingCardFromPrimaryEvidence()
    {
        var ticket = Ticket();
        ticket.CardEntered = "";
        ticket.CardNormalized = "";
        ticket.Evidences.Add(new TicketEvidence { MatchedLine = NormalRow, IsPrimary = true });

        ComplaintSheetRow.ReconcileIdentifiers(ticket);

        Assert.Equal("5318260057058725", ticket.CardEntered);
        Assert.Equal("5318260057058725", ticket.CardNormalized);
    }

    [Fact]
    public void ReplacesWrongEnteredAccount()
    {
        var ticket = Ticket();
        ticket.AccountEntered = "9999999999";
        ticket.Evidences.Add(new TicketEvidence { MatchedLine = NormalRow, IsPrimary = true });

        ComplaintSheetRow.ReconcileIdentifiers(ticket);

        Assert.Equal("0000000075970257", ticket.AccountEntered);
    }

    [Fact]
    public void ReplacesMaskedCardWithFullCard()
    {
        var ticket = Ticket();
        ticket.CardEntered = "****8725";
        ticket.Evidences.Add(new TicketEvidence { MatchedLine = NormalRow, IsPrimary = true });

        ComplaintSheetRow.ReconcileIdentifiers(ticket);

        Assert.Equal("5318260057058725", ticket.CardEntered);
    }

    [Fact]
    public void LeadingZeroDifferenceIsNotACorrection()
    {
        var ticket = Ticket();
        ticket.AccountEntered = "75970257";
        ticket.Evidences.Add(new TicketEvidence { MatchedLine = NormalRow, IsPrimary = true });

        ComplaintSheetRow.ReconcileIdentifiers(ticket);

        Assert.Equal("75970257", ticket.AccountEntered);
    }

    [Fact]
    public void ChoosesFullCardOverMaskedPrimaryRow()
    {
        var ticket = Ticket();
        ticket.CardEntered = "474844";
        ticket.Evidences.Add(new TicketEvidence
        {
            IsPrimary = true,
            MatchedLine = "12/15/2026 08:32:40   732214  120488  120488    CWD   " +
                          "1285038231  474844******0543   4,218.00   51"
        });
        ticket.Evidences.Add(new TicketEvidence
        {
            MatchedLine = NormalRow.Replace("5318260057058725", "4748441280180543")
        });

        ComplaintSheetRow.ReconcileIdentifiers(ticket);

        Assert.Equal("4748441280180543", ticket.CardEntered);
    }

    [Fact]
    public void SkipsPlaceholderAccountAndUsesAnotherEvidenceRow()
    {
        var ticket = Ticket();
        ticket.AccountEntered = "";
        ticket.Evidences.Add(new TicketEvidence
        {
            IsPrimary = true,
            MatchedLine = "12/18/2026 15:44:28   518042  037994  037994    CWD   " +
                          "0  4748440400368764   19,418.00   30"
        });
        ticket.Evidences.Add(new TicketEvidence
        {
            MatchedLine = "12/18/2026 15:42:52   518031  037992  037992    BAL   " +
                          "0407112768  4748440400368764   0.00   0.00"
        });

        ComplaintSheetRow.ReconcileIdentifiers(ticket);

        Assert.Equal("0407112768", ticket.AccountEntered);
        Assert.Equal("0407112768", ticket.AccountNormalized);
    }

    [Fact]
    public void NoEvidenceLeavesIdentifiersUnchanged()
    {
        var ticket = Ticket();
        ticket.AccountEntered = "";

        ComplaintSheetRow.ReconcileIdentifiers(ticket);

        Assert.Equal("", ticket.AccountEntered);
    }
}
