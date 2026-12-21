using NlkFtpReports.Services;
using Xunit;

namespace NlkFtpReports.Tests;

public class IdentifierNormalizerTests
{
    [Theory]
    [InlineData("5318260057058725", "5318260057058725")]
    [InlineData("5318 2600 5705 8725", "5318260057058725")]
    [InlineData("5318\n2600\n5705\n8725", "5318260057058725")]
    [InlineData("5318-2600_5705 8725", "5318260057058725")]
    [InlineData("  5318 \t 2600 \r\n 5705 8725  ", "5318260057058725")]
    [InlineData("0000000075970257", "0000000075970257")]
    public void DigitsOnly_IgnoresEverySeparator(string input, string expected) =>
        Assert.Equal(expected, IdentifierNormalizer.DigitsOnly(input));

    [Fact]
    public void Normalize_DetectsMaskedCard()
    {
        var id = IdentifierNormalizer.Normalize("****8725");
        Assert.Equal("8725", id.Digits);
        Assert.True(id.IsMasked);
    }

    [Fact]
    public void Normalize_PlainDigits_NotMasked()
    {
        var id = IdentifierNormalizer.Normalize("5318 2600 5705 8725");
        Assert.Equal("5318260057058725", id.Digits);
        Assert.False(id.IsMasked);
    }

    [Fact]
    public void Matches_ExactCard()
    {
        var id = IdentifierNormalizer.Normalize("5318-2600-5705-8725");
        Assert.True(IdentifierNormalizer.Matches("5318260057058725", id));
        Assert.False(IdentifierNormalizer.Matches("5318260057058726", id));
    }

    [Fact]
    public void Matches_MaskedCard_ByTrailingDigits()
    {
        var id = IdentifierNormalizer.Normalize("****8725");
        Assert.True(IdentifierNormalizer.Matches("5318260057058725", id));
        Assert.False(IdentifierNormalizer.Matches("5318260057058726", id));
    }

    [Fact]
    public void Matches_TooShortMaskedCard_NeverMatches()
    {
        var id = IdentifierNormalizer.Normalize("**25");
        Assert.False(IdentifierNormalizer.Matches("5318260057058725", id));
    }

    [Fact]
    public void AccountAndTraceMatchIgnoreLeadingZeros()
    {
        var account = IdentifierNormalizer.Normalize("0002323913841825");
        Assert.True(IdentifierNormalizer.MatchesIgnoringLeadingZeros("2323913841825", account));
        var trace = IdentifierNormalizer.Normalize("020613");
        Assert.True(IdentifierNormalizer.MatchesIgnoringLeadingZeros("20613", trace));
        var card = IdentifierNormalizer.Normalize("0005286672320838980");
        Assert.False(IdentifierNormalizer.Matches("5286672320838980", card));
    }

    [Fact]
    public void Mask_KeepsLastFour()
    {
        Assert.Equal("••••••••••••0257", IdentifierNormalizer.Mask("0000000075970257"));
    }
}
