namespace NlkFtpReports.Tests;

public class TicketDetailHeaderTests
{
    [Fact]
    public void DetailActions_ShareTheTitleRowWithTheTicketNumberAndChips()
    {
        var razor = "";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "NlkFtpReports", "Components", "Pages", "Tickets.razor");
            if (File.Exists(path)) { razor = File.ReadAllText(path); break; }
        }
        Assert.NotEmpty(razor);

        var titleStart = razor.IndexOf("<div class=\"tk-detail-title-line\">", StringComparison.Ordinal);
        var subtitleStart = razor.IndexOf("<span class=\"tk-evidence-sub\">", StringComparison.Ordinal);
        var actionsStart = razor.IndexOf("<div class=\"tk-evidence-title-actions\">", StringComparison.Ordinal);

        Assert.True(titleStart >= 0 && subtitleStart > titleStart && actionsStart > titleStart && actionsStart < subtitleStart,
            "Detail action buttons must sit inside the title line, on the same row as Ticket # and its chips");
    }
}
