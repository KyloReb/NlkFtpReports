using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class EmailComplaintParserTests
{
    [Fact]
    public void PlainTextFixtureExtractsAllFields()
    {
        var result = EmailComplaintParser.Parse(
            EmailFixture.Read("plain-text-complaint.txt"), null, null, null);

        Assert.Equal("4895041601856812", result.Item.CardNumber);
        Assert.Equal("003400555554", result.Item.AccountNo);
        Assert.Equal("001234", result.Item.TraceNo);
        Assert.Equal(new DateTime(2026, 12, 15), result.Item.Date);
        Assert.Contains("1,250.00", result.Item.Amount);
        Assert.Equal("REDACTED CARDHOLDER", result.Item.AccountName);
        Assert.Contains("Unlisted sender", result.ParseWarning);
    }

    [Fact]
    public void HtmlOnlyFixtureExtractsFieldsWithoutHtmlArtifacts()
    {
        var result = EmailComplaintParser.Parse(
            null, EmailFixture.Read("html-only-complaint.html"), null, null);

        Assert.Equal("4895041601856812", result.Item.CardNumber);
        Assert.Equal(new DateTime(2026, 12, 15), result.Item.Date);
        Assert.Contains("1,250.00", result.Item.Amount);
        Assert.DoesNotContain("hidden-secret", result.Item.ReferenceText);
        Assert.Contains("Unlisted sender", result.ParseWarning);
    }

    [Fact]
    public void QuotedReplyFixtureUsesOnlyNewComplaint()
    {
        var result = EmailComplaintParser.Parse(
            EmailFixture.Read("quoted-reply.txt"), null, null, null);

        Assert.Equal("1111222233334444", result.Item.CardNumber);
        Assert.Equal(new DateTime(2026, 12, 16), result.Item.Date);
        Assert.DoesNotContain("9999", result.Item.CardNumber);
        Assert.Contains("Unlisted sender", result.ParseWarning);
    }

    [Fact]
    public void MultipleComplaintsFixtureWarnsAndPrefillsFirst()
    {
        var result = EmailComplaintParser.Parse(
            EmailFixture.Read("multiple-complaints.txt"), null, null, null);

        Assert.Equal("3976047710", result.Item.AccountNo);
        Assert.Equal(new DateTime(2026, 12, 15), result.Item.Date);
        Assert.Contains("Multiple", result.ParseWarning);
    }

    [Fact]
    public void ScreenshotOnlyFixtureWarnsAndLeavesFieldsBlank()
    {
        var result = EmailComplaintParser.Parse(
            EmailFixture.Read("screenshot-only.txt"), null, null, null, imageCount: 1);

        Assert.Equal("", result.Item.CardNumber);
        Assert.Equal("", result.Item.AccountNo);
        Assert.Null(result.Item.Date);
        Assert.Contains("screenshots attached", result.ParseWarning);
        Assert.Contains("enter manually", result.ParseWarning);
    }

    [Fact]
    public void CardImageFixtureWarnsForOperatorInspection()
    {
        var result = EmailComplaintParser.Parse(
            EmailFixture.Read("card-image.txt"), null, null, null, imageCount: 2);

        Assert.Equal("", result.Item.CardNumber);
        Assert.Contains("screenshots", result.ParseWarning, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TabSeparatedFixtureExtractsMerchantAndAccountName()
    {
        var result = EmailComplaintParser.Parse(
            EmailFixture.Read("tab-separated-complaints.txt"), null, null, null);

        Assert.Equal("4895041601856812", result.Item.CardNumber);
        Assert.Equal("BODY MERCHANT", result.Item.MerchantName);
        Assert.Equal("REDACTED CARDHOLDER", result.Item.AccountName);
        Assert.Equal("001234", result.Item.TraceNo);
    }

    [Theory]
    [InlineData("PreferSender", "REGISTRY MERCHANT", "conflict")]
    [InlineData("PreferBody", "BODY MERCHANT", "conflict")]
    [InlineData("FlagInReview", "REGISTRY MERCHANT", "confirm")]
    public void ConflictPolicyResolvesBodyVersusSenderMerchant(
        string policy, string expectedMerchant, string expectedWarning)
    {
        using var senders = new TempSenderFile();
        var registry = new SenderRegistry(senders.Path);

        var result = EmailComplaintParser.Parse(
            EmailFixture.Read("tab-separated-complaints.txt"), null,
            registry, "client@example.com", conflictPolicy: policy);

        Assert.Equal(expectedMerchant, result.Item.MerchantName);
        Assert.Contains(expectedWarning, result.ParseWarning, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SenderRegistryAutoFillsMerchant()
    {
        using var senders = new TempSenderFile();
        var registry = new SenderRegistry(senders.Path);

        var result = EmailComplaintParser.Parse(
            EmailFixture.Read("plain-text-complaint.txt"), null,
            registry, "CLIENT@EXAMPLE.COM");

        Assert.Equal("REGISTRY MERCHANT", result.Item.MerchantName);
    }

    [Fact]
    public void PartialFieldsProduceSpecificWarning()
    {
        var result = EmailComplaintParser.Parse(
            "Card number: 4895 0416 0185 6812", null, null, null, imageCount: 1);

        Assert.Contains("date", result.ParseWarning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("screenshots attached", result.ParseWarning);
    }

    private sealed class TempSenderFile : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "nlk-parser-senders-" + Guid.NewGuid().ToString("N") + ".json");

        public TempSenderFile() => File.WriteAllText(Path,
            """[{ "Email": "client@example.com", "Merchant": "REGISTRY MERCHANT", "Enabled": true }]""");

        public void Dispose()
        {
            if (File.Exists(Path)) File.Delete(Path);
        }
    }
}
