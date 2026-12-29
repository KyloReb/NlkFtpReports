using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class EmailContentNormalizerTests
{
    [Fact]
    public void HtmlOnlyStripsScriptsStylesHiddenElementsAndRemoteImages()
    {
        var text = EmailContentNormalizer.Normalize(null, EmailFixture.Read("html-only-complaint.html"), 100_000);

        Assert.Contains("Card number: 4895 0416 0185 6812", text);
        Assert.Contains("Date of Debit: DECEMBER 15, 2026", text);
        Assert.DoesNotContain("alert(", text);
        Assert.DoesNotContain("hidden-secret", text);
        Assert.DoesNotContain("tracker.example", text);
        Assert.DoesNotContain("<", text);
    }

    [Fact]
    public void QuotedHistoryIsTrimmed()
    {
        var text = EmailContentNormalizer.Normalize(EmailFixture.Read("quoted-reply.txt"), null, 100_000);

        Assert.Contains("1111 2222 3333 4444", text);
        Assert.DoesNotContain("On Mon, 28 Dec 2026", text);
        Assert.DoesNotContain("9999 8888 7777 6666", text);
    }

    [Fact]
    public void NormalizesLineEndingsAndTrailingSpaces()
    {
        Assert.Equal("a\nb\nc", EmailContentNormalizer.Normalize("a\r\nb  \r\nc", null, 100_000));
    }

    [Fact]
    public void CapsBodyLength()
    {
        var text = EmailContentNormalizer.Normalize(new string('x', 50), null, 10);

        Assert.StartsWith(new string('x', 10), text);
        Assert.EndsWith("[truncated]", text);
    }
}
