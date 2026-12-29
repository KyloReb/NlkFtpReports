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

    [Fact]
    public void DetailTitleColumn_FillsTheRowSoActionsReachTheRightEdge()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "NlkFtpReports", "wwwroot", "css", "app.css");
            if (!File.Exists(path)) continue;
            var css = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(path), @"\s+", " ");
            var match = System.Text.RegularExpressions.Regex.Match(css,
                @"\.tk-evidence-title-row > div\s*\{([^}]*)\}");
            Assert.True(match.Success, "Missing .tk-evidence-title-row > div rule");
            Assert.Contains("flex: 1;", match.Groups[1].Value);
            Assert.Contains("min-width: 0;", match.Groups[1].Value);
            return;
        }
        Assert.Fail("Could not locate app.css");
    }
}
