using NlkFtpReports.Models;
using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class MatchedRowAmountTests
{
    private const string ZeroPrimaryLine =
        "            12/18/2026 15:42:52   518031  037992  037992    BAL   " +
        "0407112768        4748440400368764             0.00           0.00";
    private const string ZeroSiblingLine =
        "            12/18/2026 15:45:08   518047  037995  037995    BAL   " +
        "0407112768        4748440400368764             0.00           0.00";
    private const string AmountLine =
        "            12/18/2026 15:45:35   518050  037996  037996    CWD   " +
        "0407112768        4748440400368764        19,418.00          18.00";

    private static TicketEvidence Evidence(string line, bool primary = false, string entry = "DATR_12-18-2026.TXT") =>
        new() { IsPrimary = primary, MatchedLine = line, SourceEntry = entry };

    [Fact]
    public void PrimaryEvidence_PrefersSiblingRowWithNonZeroAmountOverZeroPrimary()
    {
        var zero = Evidence(ZeroPrimaryLine, primary: true);
        var sibling = Evidence(ZeroSiblingLine);
        var withAmount = Evidence(AmountLine);

        Assert.Same(withAmount, TicketEvidencePresenter.PrimaryEvidence(new[] { zero, sibling, withAmount }));
        Assert.Equal(AmountLine, TicketEvidencePresenter.PrimaryLine(new[] { zero, sibling, withAmount }));
        Assert.Equal(19418m, TicketEvidencePresenter.EffectiveAmount(new TicketRecord(), new[] { zero, sibling, withAmount }));
    }

    [Fact]
    public void PrimaryEvidence_FindsNonZeroAmountInAnotherFile()
    {
        var zero = Evidence(ZeroPrimaryLine, primary: true, entry: "DATR_12-18-2026.TXT");
        var otherFile = Evidence(AmountLine, entry: "DATR_009005_12-18-2026.TXT");

        Assert.Same(otherFile, TicketEvidencePresenter.PrimaryEvidence(new[] { zero, otherFile }));
    }

    [Fact]
    public void BssFields_UseTheSelectedAmountRow()
    {
        var evidences = new[] { Evidence(ZeroPrimaryLine, primary: true), Evidence(AmountLine) };
        var line = TicketEvidencePresenter.PrimaryLine(evidences);
        Assert.NotNull(line);
        Assert.True(TransactionRowParser.TryParse(line, out var row));

        var fields = TicketEvidencePresenter.BssFields(new TicketRecord(), row);
        Assert.Equal("19418.00", fields.Amount);
    }

    [Fact]
    public void PrimaryEvidence_KeepsStoredPrimaryWhenEveryRowIsZero()
    {
        var zero = Evidence(ZeroPrimaryLine, primary: true);
        var sibling = Evidence(ZeroSiblingLine);

        Assert.Same(zero, TicketEvidencePresenter.PrimaryEvidence(new[] { zero, sibling }));
    }
}
