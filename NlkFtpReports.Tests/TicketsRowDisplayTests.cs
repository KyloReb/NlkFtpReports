using NlkFtpReports.Components.Pages;
using NlkFtpReports.Models;
using NlkFtpReports.Services;
using Xunit;

namespace NlkFtpReports.Tests;

public class TicketsRowDisplayTests
{
    [Fact]
    public void ReviewMarkup_ShowsAccountConflictAndReversalChipsWhenUnprocessed()
    {
        var ticket = new TicketRecord
        {
            ReviewReason = "AccountConflict",
            HasReversal = true,
            BssProcessed = false
        };

        var html = Tickets.ReviewMarkup(ticket).Value;

        Assert.Contains("<span class=\"tk-badge warn\">AccountConflict</span>", html);
        Assert.Contains("<span class=\"tk-badge reversal\">REVERSAL</span>", html);
    }

    [Fact]
    public void ReviewMarkup_HidesAccountConflictOnceProcessed()
    {
        var ticket = new TicketRecord
        {
            ReviewReason = "AccountConflict",
            HasReversal = false,
            BssProcessed = true
        };

        Assert.Equal("", Tickets.ReviewMarkup(ticket).Value);
    }

    [Fact]
    public void ReviewMarkup_ShowsOnlyReversalChipWhenProcessedWithReversal()
    {
        var ticket = new TicketRecord
        {
            ReviewReason = "AccountConflict",
            HasReversal = true,
            BssProcessed = true
        };

        var html = Tickets.ReviewMarkup(ticket).Value;

        Assert.DoesNotContain("AccountConflict", html);
        Assert.Equal("<span class=\"tk-badge reversal\">REVERSAL</span>", html);
    }

    [Theory]
    [InlineData("CardNotFound")]
    [InlineData("NotFound")]
    public void ReviewMarkup_ShowsNotFoundChip(string reason)
    {
        var ticket = new TicketRecord
        {
            Status = TicketStatus.NotFound,
            ReviewReason = reason,
            BssProcessed = false
        };

        var html = Tickets.ReviewMarkup(ticket).Value;

        Assert.Contains("tk-badge fail", html);
        Assert.Contains(reason, html);
    }

    [Fact]
    public void ReviewMarkup_KeepsOtherReasonsHtmlEncoded()
    {
        var ticket = new TicketRecord
        {
            ReviewReason = "Validation <script>",
            HasReversal = false,
            BssProcessed = false
        };

        Assert.Equal("Validation &lt;script&gt;", Tickets.ReviewMarkup(ticket).Value);
    }

    [Fact]
    public void ReviewMarkup_IgnoresTraceMismatchAndKeepsReversalChip()
    {
        var ticket = new TicketRecord
        {
            ReviewReason = "TraceMismatch",
            Remarks = "REVERSAL",
            BssProcessed = true
        };

        Assert.Equal("<span class=\"tk-badge reversal\">REVERSAL</span>",
            Tickets.ReviewMarkup(ticket).Value);
    }

    [Fact]
    public void ReviewMarkup_IgnoresInformationalAccountBasedReason()
    {
        var ticket = new TicketRecord { ReviewReason = "AccountBased" };

        Assert.Equal("", Tickets.ReviewMarkup(ticket).Value);
    }

    [Fact]
    public void PartitionDay_UsesSubmittedDateWhenSortedBySubmitted()
    {
        var ticket = new TicketRecord
        {
            SubmittedAtUtc = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc),
            TransactionDate = new DateTime(2026, 12, 10)
        };

        Assert.Equal(new DateTime(2026, 12, 22), Tickets.PartitionDay(ticket, "submitted"));
    }

    [Fact]
    public void MatchedSourceHint_ShowsPrimaryEvidenceFileAndLine()
    {
        var evidences = new[]
        {
            new TicketEvidence
            {
                IsPrimary = true,
                SourceEntry = @"NLK_REPORTS_EMV\2026\DATR_GHL_sample.txt",
                LineNumber = 1234,
                MatchedLine = "12/23/2026 14:28:54 962389 002798 002798 BAL 6707014022 4748446700019015 0.00 0.00"
            }
        };

        Assert.Equal("DATR_GHL_sample.txt · line 1234",
            Tickets.MatchedSourceHint(new TicketRecord(), evidences));
    }

    [Fact]
    public void IsReversal_IncludesBssRemarksWhenFlagMissing()
    {
        var ticket = new TicketRecord { Remarks = "REVERSAL", HasReversal = false };

        Assert.True(Tickets.IsReversal(ticket));
        Assert.False(Tickets.IsReversal(new TicketRecord { Remarks = "Payable" }));
    }

    [Fact]
    public void ReviewMarkup_EmitsReversalChipFromBssRemarks()
    {
        var ticket = new TicketRecord { Remarks = "REVERSAL", HasReversal = false, BssProcessed = true };

        Assert.Equal("<span class=\"tk-badge reversal\">REVERSAL</span>",
            Tickets.ReviewMarkup(ticket).Value);
    }

    [Theory]
    [InlineData("Payable", "payable", "Payable")]
    [InlineData("Successful", "ok", "Successful")]
    [InlineData("REVERSAL", "reversal", "REVERSAL")]
    [InlineData("", "", "")]
    public void ClassificationBadge_SharedByDetailAndRemarks(string remarks, string cls, string label)
    {
        var html = Tickets.ClassificationBadge(new TicketRecord { Remarks = remarks }).Value;
        if (cls.Length == 0)
        {
            Assert.Equal("", html);
            return;
        }
        Assert.Contains($"tk-badge {cls}", html);
        Assert.Contains($">{label}</span>", html);
    }

    [Theory]
    [InlineData("Payable", "payable", "Payable")]
    [InlineData("Successful", "ok", "Successful")]
    public void ReviewMarkup_EmitsBssClassificationChip(string remarks, string cls, string label)
    {
        var ticket = new TicketRecord { Remarks = remarks, BssProcessed = true };

        Assert.Equal($"<span class=\"tk-badge {cls}\">{label}</span>",
            Tickets.ReviewMarkup(ticket).Value);
    }

    [Fact]
    public void BssSuppliedItems_ListsOverlaySuppliedValues()
    {
        var ticket = new TicketRecord
        {
            Remarks = "REVERSAL",
            BssAmount = 11325m,
            BssTrace = "021193",
            Status = TicketStatus.NeedsReview
        };

        Assert.Equal(new[] { "REVERSAL", "Amount 11,325.00", "Trace 021193" },
            Tickets.BssSuppliedItems(ticket));
        Assert.Empty(Tickets.BssSuppliedItems(new TicketRecord()));
    }

    [Fact]
    public void BssSuppliedItems_IncludesLookupFieldsForNotFound()
    {
        var ticket = new TicketRecord
        {
            Remarks = "Payable",
            Status = TicketStatus.NotFound,
            CardEntered = "5049460507029245",
            AccountEntered = "4983498596011"
        };

        Assert.Equal(new[] { "Card 5049460507029245", "Account 4983498596011" },
            Tickets.BssSuppliedItems(ticket));
    }

    [Fact]
    public void BssTraceDiff_ShowsInternalToBssTraceWhenTheyDiffer()
    {
        var ticket = new TicketRecord { BssTrace = "021193" };
        var evidences = new[]
        {
            new TicketEvidence
            {
                IsPrimary = true,
                MatchedLine = "12/23/2026 22:15:07 495095 021192 021192 BAL 4983498596011 5049460507029245 0.00 0.00"
            }
        };

        Assert.Equal("Internal 021192 → BSS 021193", Tickets.BssTraceDiff(ticket, evidences));
        Assert.Null(Tickets.BssTraceDiff(new TicketRecord { BssTrace = "021192" }, evidences));
    }

    [Theory]
    [InlineData("Cavite APC Lending Company Inc.", "Cavite")]
    [InlineData("DCCCO", "DCCCO")]
    [InlineData("  KENZO KEISHA BPRC  ", "KENZO")]
    [InlineData("RB JAMINDAN", "RB JAMINDAN")]
    [InlineData("rb JAMINDAN", "rb JAMINDAN")]
    [InlineData("  RB  JAMINDAN ", "RB JAMINDAN")]
    [InlineData("RB", "RB")]
    [InlineData("A&B Partners", "A&B")]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData(null, null)]
    public void MerchantFirstWord_ReturnsFirstTokenOrNull(string? merchant, string? expected)
        => Assert.Equal(expected, Tickets.MerchantFirstWord(merchant));

    [Fact]
    public void MatchedEvidenceAnchor_UsesPrimaryEvidenceLine()
    {
        var evidences = new[]
        {
            new TicketEvidence { SourceEntry = "DATR_A.txt", LineNumber = 9097, IsPrimary = true },
            new TicketEvidence { SourceEntry = "DATR_B.txt", LineNumber = 12 }
        };

        Assert.Equal("tk-ev-line-9097", Tickets.MatchedEvidenceAnchor(new TicketRecord(), evidences));
        Assert.Null(Tickets.MatchedEvidenceAnchor(new TicketRecord(), Array.Empty<TicketEvidence>()));
    }

    [Fact]
    public void MatchedSourceHint_FallsBackToStoredTicketSource()
    {
        var ticket = new TicketRecord { SourceEntry = "DREJ_2026.txt", LineNumber = 42 };

        Assert.Equal("DREJ_2026.txt · line 42",
            Tickets.MatchedSourceHint(ticket, Array.Empty<TicketEvidence>()));
    }

    [Fact]
    public void PartitionDay_UsesTransactionDateWhenSortedByTxDate()
    {
        var ticket = new TicketRecord
        {
            SubmittedAtUtc = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc),
            TransactionDate = new DateTime(2026, 12, 10)
        };

        Assert.Equal(new DateTime(2026, 12, 10), Tickets.PartitionDay(ticket, "txdate"));
    }
}
