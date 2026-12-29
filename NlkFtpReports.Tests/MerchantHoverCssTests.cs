using System.Text.RegularExpressions;

namespace NlkFtpReports.Tests;

public class MerchantHoverCssTests
{
    private static string ReadAppCss()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "NlkFtpReports", "wwwroot", "css", "app.css");
            if (File.Exists(path)) return File.ReadAllText(path);
        }
        throw new FileNotFoundException("Could not locate NlkFtpReports/wwwroot/css/app.css");
    }

    private static string Rule(string css, string selector)
    {
        var normalized = Regex.Replace(css, @"\s+", " ");
        var match = Regex.Match(normalized, Regex.Escape(selector) + @"\s*\{([^}]*)\}");
        Assert.True(match.Success, $"Missing CSS rule: {selector}");
        return match.Groups[1].Value;
    }

    [Fact]
    public void MerchantHint_IsOutOfFlowInsideRelativeReviewCell()
    {
        var css = ReadAppCss();
        var cell = Rule(css, ".tk-review-cell");
        var hint = Rule(css, ".tk-merchant-hint");
        var hover = Rule(css,
            " .tk-table tbody tr:hover .tk-merchant-hint, .tk-table tbody tr:focus-within .tk-merchant-hint");

        Assert.Contains("position: relative;", cell);
        Assert.Contains("position: absolute;", hint);
        Assert.DoesNotContain("display:", hint);
        Assert.DoesNotContain("margin-left:", hint);
        Assert.DoesNotContain("display:", hover);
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
    public void MerchantHover_PushesOnlyTheHoveredRowsContentLeftEnoughToClearThePill()
    {
        var css = ReadAppCss();
        var shift = Rule(css,
            " .tk-table tbody tr:has(.tk-merchant-hint):is(:hover, :focus-within) > td:not(.tk-review-cell):not(:last-child)");
        var badges = Rule(css,
            " .tk-table tbody tr:has(.tk-merchant-hint):is(:hover, :focus-within) .tk-review-badges");

        Assert.Contains("transform: translateX(-128px);", shift);
        Assert.Contains("transform: translateX(-128px);", badges);
        Assert.DoesNotContain("width:", shift);
        Assert.DoesNotContain("padding:", shift);
    }
}
