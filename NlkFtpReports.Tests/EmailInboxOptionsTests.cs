using NlkFtpReports.Models;

namespace NlkFtpReports.Tests;

[Collection("EmailEnv")]
public class EmailInboxOptionsTests
{
    [Fact]
    public void AllowsBackfillLimitUpTo500()
    {
        Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", "secret");
        try
        {
            var options = ValidOptions();
            options.MaxMessagesPerPoll = 200;
            Assert.Empty(options.Validate());
        }
        finally { Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", null); }
    }

    [Fact]
    public void DefaultsAreFailClosed()
    {
        var options = new EmailInboxOptions();
        Assert.False(options.Enabled);
        Assert.Equal(993, options.Port);
        Assert.True(options.UseSsl);
        Assert.Equal("PreferSender", options.SenderMerchantConflictPolicy);
        Assert.Empty(options.Validate());
    }

    [Fact]
    public void EnabledWithoutCredentialsFailsValidation()
    {
        Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", null);
        Environment.SetEnvironmentVariable("NLK_EMAIL_CLIENT_SECRET", null);
        var options = ValidOptions();

        Assert.Contains(options.Validate(), e => e.Contains("credential", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void EnabledWithoutHostOrUsernameFailsValidation()
    {
        Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", "secret");
        try
        {
            var options = ValidOptions();
            options.Host = "";
            options.Username = "";

            var errors = options.Validate();
            Assert.Contains(errors, e => e.Contains("Host", StringComparison.OrdinalIgnoreCase));
            Assert.Contains(errors, e => e.Contains("Username", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", null);
        }
    }

    [Fact]
    public void EnabledWithCredentialsAndValidHostIsValid()
    {
        Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", "secret");
        try
        {
            Assert.Empty(ValidOptions().Validate());
        }
        finally
        {
            Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", null);
        }
    }

    [Fact]
    public void InconsistentSizeLimitsFailValidation()
    {
        Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", "secret");
        try
        {
            var options = ValidOptions();
            options.MaxImageBytesPerEmail = options.MaxImageBytesPerFile - 1;
            Assert.Contains(options.Validate(), e => e.Contains("MaxImageBytesPerEmail", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", null);
        }
    }

    [Fact]
    public void InvalidConflictPolicyFailsValidation()
    {
        Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", "secret");
        try
        {
            var options = ValidOptions();
            options.SenderMerchantConflictPolicy = "Arbitrary";
            Assert.Contains(options.Validate(), e => e.Contains("SenderMerchantConflictPolicy", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", null);
        }
    }

    private static EmailInboxOptions ValidOptions() => new()
    {
        Enabled = true,
        Host = "imap.example.com",
        Username = "intake@example.com"
    };
}
