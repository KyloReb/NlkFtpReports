using NlkFtpReports.Models;
using NlkFtpReports.Services;
using Xunit;

namespace NlkFtpReports.Tests;

public class TicketEvidencePresenterTests
{
    private static TicketEvidence Ev(string entry, int line, bool isDefault) => new()
    {
        SourceEntry = entry,
        SourceArchive = @"C:\reports\NLK_Reports_01-01-2026.rar",
        LineNumber = line,
        MatchedLine = $"row {line}",
        IsDefault = isDefault
    };

    [Fact]
    public void OrdersDefaultDatrFirst_ThenOtherDefaults_ThenRest()
    {
        var ordered = TicketEvidencePresenter.Order(new[]
        {
            Ev(@"archive\OTHER\IBFT_x.TXT", 5, false),
            Ev(@"archive\SALE_POS\DREJ_x.TXT", 9, true),
            Ev(@"archive\NLK\TXT\DATR_z.TXT", 40, true),
            Ev(@"archive\NLK\TXT\DATR_a.TXT", 12, true),
            Ev(@"archive\NLK\TXT\DATR_a.TXT", 3, true)
        });

        Assert.Equal(new[] { 3, 12, 40, 9, 5 }, ordered.Select(e => e.LineNumber));
    }

    [Fact]
    public void SnippetWindowClampsToFileBounds()
    {
        Assert.Equal((1, 30), TicketEvidencePresenter.SnippetWindow(10, 100, 20));
        Assert.Equal((1, 23), TicketEvidencePresenter.SnippetWindow(3, 25, 20));
        Assert.Equal((78, 100), TicketEvidencePresenter.SnippetWindow(98, 100, 20));
        Assert.Equal((0, 0), TicketEvidencePresenter.SnippetWindow(1, 0, 20));
    }

    [Fact]
    public void GroupsLinesFromSameFileIntoOneCard()
    {
        var groups = TicketEvidencePresenter.Group(TicketEvidencePresenter.Order(new[]
        {
            Ev(@"archive\NLK\TXT\DATR_a.TXT", 12, true),
            Ev(@"archive\NLK\TXT\DATR_a.TXT", 3, true),
            Ev(@"archive\NLK\TXT\DREJ_a.TXT", 7, true)
        }));

        Assert.Equal(2, groups.Count);
        Assert.Equal("DATR_a.TXT", groups[0].FileName);
        Assert.Equal(new[] { 3, 12 }, groups[0].Lines.Select(e => e.LineNumber));
        Assert.Equal("DREJ_a.TXT", groups[1].FileName);
        Assert.Single(groups[1].Lines);
    }
}
