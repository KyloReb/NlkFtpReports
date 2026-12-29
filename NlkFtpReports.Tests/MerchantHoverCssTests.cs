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

    private static string Rule(string css, string selector)
    {
        var normalized = Regex.Replace(css, @"\s+", " ");
        var match = Regex.Match(normalized, Regex.Escape(selector) + @"\s*\{([^}]*)\}");
        Assert.True(match.Success, $"Missing CSS rule: {selector}");
        return match.Groups[1].Value;
    }

    [Fact]
    public void MerchantHint_IsOutOfFlowAnchoredEightPixelsAfterTheBadges()
    {
        var css = ReadAppCss();
        var cell = Rule(css, ".tk-review-cell");
        var badges = Rule(css, ".tk-review-badges");
        var hint = Rule(css, ".tk-merchant-hint");
        var hover = Rule(css,
            " .tk-table tbody tr:hover .tk-merchant-hint, .tk-table tbody tr:focus-within .tk-merchant-hint");

        Assert.Contains("position: relative;", cell);
        Assert.Contains("position: relative;", badges);
        Assert.Contains("position: absolute;", hint);
        Assert.Contains("left: calc(100% + 8px);", hint);
        Assert.DoesNotContain("right:", hint);
        Assert.DoesNotContain("display:", hint);
        Assert.DoesNotContain("margin-left:", hint);
        Assert.DoesNotContain("display:", hover);
    }

    [Fact]
    public void MerchantHint_SitsInsideTheBadgesSpanSoItsAnchorFollowsTheBadges()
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
    }

    [Fact]
    public void MerchantHover_AnimatesOnlyOpacityAndTransform()
    {
        var css = ReadAppCss();
        var hover = Rule(css,
            " .tk-table tbody tr:hover .tk-merchant-hint, .tk-table tbody tr:focus-within .tk-merchant-hint");

        Assert.Contains("opacity: 1;", hover);
        Assert.Contains("transform: translate(0, -50%);", hover);
        Assert.Contains("pointer-events: auto;", hover);
        Assert.DoesNotContain("width:", hover);
        Assert.DoesNotContain("padding:", hover);
    }

    [Fact]
    public void MerchantHover_UsesTheSmallestShiftThatKeepsDateAndActionsVisible()
    {
        var css = ReadAppCss();
        var shift = Rule(css,
            " .tk-table tbody tr:has(.tk-merchant-hint):is(:hover, :focus-within) > td:not(.tk-review-cell):not(:last-child)");
        var badges = Rule(css,
            " .tk-table tbody tr:has(.tk-merchant-hint):is(:hover, :focus-within) .tk-review-badges");

        Assert.Contains("transform: translateX(-56px);", shift);
        Assert.Contains("transform: translateX(-56px);", badges);
        Assert.DoesNotContain("-128px", css);
        Assert.DoesNotContain("-76px", css);
        Assert.DoesNotContain("width:", shift);
        Assert.DoesNotContain("padding:", shift);
    }
}
