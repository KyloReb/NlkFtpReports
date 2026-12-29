using System.Text.RegularExpressions;

namespace NlkFtpReports.Tests;

public class MerchantHoverCssTests
{
    private static string ReadAsset(params string[] parts)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(new[] { dir.FullName }.Concat(parts).ToArray());
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new FileNotFoundException("Could not locate " + Path.Combine(parts));
    }

    private static string ReadAppCss() => ReadAsset("NlkFtpReports", "wwwroot", "css", "app.css");
    private static string ReadTicketsRazor() => ReadAsset("NlkFtpReports", "Components", "Pages", "Tickets.razor");

    private static string Normalized(string text) => Regex.Replace(text, @"\s+", " ");

    private static string Rule(string css, string selector)
    {
        var match = Regex.Match(Normalized(css), Regex.Escape(selector) + @"\s*\{([^}]*)\}");
        Assert.True(match.Success, $"Missing CSS rule: {selector}");
        return match.Groups[1].Value;
    }

    [Fact]
    public void MerchantHint_IsOutOfFlowAnchoredAfterTheBadges()
    {
        var css = ReadAppCss();
        var badges = Rule(css, ".tk-review-badges");
        var hint = Rule(css, ".tk-merchant-hint");

        Assert.Contains("position: relative;", badges);
        Assert.Contains("position: absolute;", hint);
        Assert.Contains("left: calc(100% +", hint);
        Assert.DoesNotContain("right:", hint);
        Assert.DoesNotContain("display:", hint);
        Assert.DoesNotContain("margin-left:", hint);
    }

    [Fact]
    public void MerchantHint_SitsInsideTheBadgesSpanAndIsHiddenFromAssistiveTech()
    {
        var razor = ReadTicketsRazor();
        var badgesOpen = razor.IndexOf("<span class=\"tk-review-badges\">", StringComparison.Ordinal);
        Assert.True(badgesOpen >= 0, "Missing badges span");
        var depth = 0;
        var badgesClose = -1;
        var pos = badgesOpen;
        while (pos < razor.Length)
        {
            var open = razor.IndexOf("<span", pos, StringComparison.Ordinal);
            var close = razor.IndexOf("</span>", pos, StringComparison.Ordinal);
            if (close < 0) break;
            if (open >= 0 && open < close) { depth++; pos = open + 5; }
            else { depth--; pos = close + 7; if (depth == 0) { badgesClose = close; break; } }
        }
        var hint = razor.IndexOf("<span class=\"tk-merchant-hint\"", StringComparison.Ordinal);

        Assert.True(hint > badgesOpen && badgesClose > 0 && hint < badgesClose,
            "Merchant hint must be inside the badges span");
        Assert.Contains("aria-hidden=\"true\"", razor[hint..badgesClose]);
    }

    [Fact]
    public void MerchantHover_RevealsThePillWithOpacityAndTransformOnly()
    {
        var css = ReadAppCss();
        var hover = Rule(css,
            " .tk-table tbody tr:hover .tk-merchant-hint, .tk-table tbody tr:focus-within .tk-merchant-hint");

        Assert.Contains("opacity: 1;", hover);
        Assert.Contains("transform: translate(0, -50%);", hover);
        Assert.Contains("pointer-events: auto;", hover);
        Assert.DoesNotContain("display:", hover);
        Assert.DoesNotContain("width:", hover);
        Assert.DoesNotContain("padding:", hover);
    }

    [Fact]
    public void MerchantHover_NeverShiftsAnyRowCells()
    {
        var css = Normalized(ReadAppCss());

        Assert.DoesNotContain(":has(.tk-merchant-hint):is(:hover, :focus-within) > td", css);
        Assert.DoesNotContain(":has(.tk-merchant-hint):is(:hover, :focus-within) .tk-review-badges", css);
        Assert.DoesNotContain(".tk-review-cell { position: relative;", css);
    }

    [Fact]
    public void TablePinsRemarksWidthSoThePillGapNeverStretches()
    {
        var css = Normalized(ReadAppCss());

        Assert.Contains("min-width: 1044px;", Rule(css, ".tk-table"));
        Assert.DoesNotContain("table-layout: fixed;", Rule(css, ".tk-table"));
        Assert.Contains(".tk-table th:nth-child(3), .tk-table td:nth-child(3) { width: calc((100% - 370px)", css);
        Assert.Contains(".tk-table th:nth-child(10), .tk-table td.tk-review-cell { width: 240px; }", css);
        Assert.Contains(".tk-table th:nth-child(11), .tk-table td:last-child { width: 46px; }", css);
        Assert.DoesNotContain(".tk-review-cell { min-width:", css);
        Assert.DoesNotContain("justify-content: flex-end;", Rule(css, ".tk-review-inner"));
        Assert.Contains("z-index: 1;", Rule(css, ".tk-row-menu"));
        Assert.DoesNotContain(".tk-row-menu .tk-menu-btn", css);
    }
}
