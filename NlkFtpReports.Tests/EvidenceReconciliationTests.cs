using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class EvidenceReconciliationTests
{
    // Real evidence for ticket #1 (Id 20): 5,020.00 CWD row 9274 has the real
    // account and trace; sibling row 7472 has a padded placeholder account.
    private const string PrimaryRow =
        "            12/23/2026 09:37:22   275809  070032  070032    CWD   " +
        "109809402087      4162960125860644         5,020.00          20.00";
    private const string PlaceholderRow =
        "            12/23/2026 09:38:48   275818  070033  070033    CWD   " +
        "0000000000000001   4162960125860644        5,020.00      51      ";

    [Fact]
    public void ReconcileUsesPrimaryEvidenceAccountAndTrace()
    {
        var ticket = new TicketRecord
        {
            CardEntered = "4162960125860644",
            AccountEntered = "0000000000000001",
            AccountNormalized = "0000000000000001",
            TraceEntered = "",
            TraceNormalized = ""
        };
        ticket.Evidences.Add(new TicketEvidence
        {
            IsPrimary = true, MatchedLine = PrimaryRow, LineNumber = 9274, SourceEntry = "DATR_12-23-2026.TXT"
        });
        ticket.Evidences.Add(new TicketEvidence
        {
            MatchedLine = PlaceholderRow, LineNumber = 7472, SourceEntry = "DREJ_12-23-2026.TXT"
        });

        ComplaintSheetRow.ReconcileIdentifiers(ticket);

        Assert.Equal("109809402087", ticket.AccountEntered);
        Assert.Equal("109809402087", ticket.AccountNormalized);
        Assert.Equal("070032", ticket.TraceEntered);
        Assert.Equal("070032", ticket.TraceNormalized);
        Assert.Equal("4162960125860644", ticket.CardEntered);
    }

    [Fact]
    public void ReconcileIsIndependentOfEvidenceOrder()
    {
        var ticket = new TicketRecord
        {
            CardEntered = "4162960125860644",
            AccountEntered = "0000000000000001",
            AccountNormalized = "0000000000000001"
        };
        ticket.Evidences.Add(new TicketEvidence
        {
            IsPrimary = true, MatchedLine = PlaceholderRow, LineNumber = 7472, SourceEntry = "DREJ_12-23-2026.TXT"
        });
        ticket.Evidences.Add(new TicketEvidence
        {
            MatchedLine = PrimaryRow, LineNumber = 9274, SourceEntry = "DATR_12-23-2026.TXT"
        });

        ComplaintSheetRow.ReconcileIdentifiers(ticket);

        Assert.Equal("109809402087", ticket.AccountEntered);
        Assert.Equal("070032", ticket.TraceEntered);
    }

    [Fact]
    public async Task VerificationPrimaryMatchesUiSelectedEvidence()
    {
        var archive = new FakeArchive(new Dictionary<string, string>
        {
            ["NLK_REPORTS_EMV/TXT/DREJ_12-23-2026.TXT"] = PlaceholderRow + "\n",
            ["NLK_REPORTS_EMV/TXT/DATR_12-23-2026.TXT"] = PrimaryRow + "\n"
        });
        var settings = Options.Create(new NlkFtpSettings { TicketDateWindowDays = 3 });
        var verification = new TicketVerificationService(archive, settings, NullLogger<TicketVerificationService>.Instance);

        var result = await verification.VerifyAsync(new TicketSubmitItem
        {
            CardNumber = "4162960125860644",
            Date = new DateTime(2026, 12, 23)
        });

        Assert.Equal(TicketStatus.Verified, result.Status);
        Assert.Equal(PrimaryRow, result.MatchedLine);
        Assert.Equal(TicketEvidencePresenter.PrimaryLine(result.Evidences), result.MatchedLine);
        Assert.Contains(result.Evidences, e => e.IsPrimary && e.MatchedLine == PrimaryRow);
        Assert.Contains("109809402087", result.Evidences.First(e => e.IsPrimary).MatchedLine);
    }

    private sealed class FakeArchive : IArchiveService
    {
        private readonly Dictionary<string, string> _texts;
        public FakeArchive(Dictionary<string, string> texts) => _texts = texts;

        public Task<List<RarPackageInfo>> ScanDirectoryAsync(string directoryPath) =>
            Task.FromResult(new List<RarPackageInfo>
            {
                new("NLK_REPORTS_EMV_12-23-2026.rar", @"C:\fake\NLK_REPORTS_EMV_12-23-2026.rar",
                    "", 1, new DateTime(2026, 12, 23))
            });

        public Task<List<RarEntryInfo>?> ListEntriesAsync(string filePath) =>
            Task.FromResult<List<RarEntryInfo>?>(null);

        public Task<string?> ReadTextEntryAsync(string filePath, string entryKey) =>
            Task.FromResult<string?>(null);

        public Task<Dictionary<string, string>?> ReadMatchingTextEntriesAsync(
            string filePath, IEnumerable<string> nameMasks) =>
            Task.FromResult<Dictionary<string, string>?>(_texts);
    }
}
