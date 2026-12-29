namespace NlkFtpReports.Models;

/// <summary>
/// Non-secret configuration for the review-first email intake (section "EmailInbox").
/// Secrets are read only from the environment, never from appsettings.json or logs.
/// </summary>
public class EmailInboxOptions
{
    /// <summary>Fail-closed default; the poller is not active until explicitly enabled.</summary>
    public bool Enabled { get; set; }

    public string Host { get; set; } = "";
    public int Port { get; set; } = 993;
    public bool UseSsl { get; set; } = true;
    public string Username { get; set; } = "";
    public string Mailbox { get; set; } = "INBOX";
    public int PollSeconds { get; set; } = 60;
    public int MaxMessagesPerPoll { get; set; } = 25;
    public int MaxBodyChars { get; set; } = 100_000;
    public int MaxImageBytesPerFile { get; set; } = 10 * 1024 * 1024;
    public int MaxImageBytesPerEmail { get; set; } = 30 * 1024 * 1024;
    public int MaxImagesPerEmail { get; set; } = 10;
    public int MaxAttempts { get; set; } = 5;
    public bool RequireAuthenticatedSender { get; set; }
    public bool MarkAsRead { get; set; } = true;
    public string SenderMerchantConflictPolicy { get; set; } = "PreferSender";
    public int? AttachmentRetentionDays { get; set; }
    public string SenderRegistryPath { get; set; } = Path.Combine("Data", "senders.json");

    public static bool HasCredentials() =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NLK_EMAIL_PASSWORD")) ||
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NLK_EMAIL_CLIENT_SECRET"));

    /// <summary>Validation errors when enabled; empty when disabled or fully configured.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (!Enabled) return errors;

        if (string.IsNullOrWhiteSpace(Host)) errors.Add("EmailInbox:Host is required.");
        if (string.IsNullOrWhiteSpace(Username)) errors.Add("EmailInbox:Username is required.");
        if (Port < 1 || Port > 65535) errors.Add("EmailInbox:Port must be between 1 and 65535.");
        if (!UseSsl) errors.Add("EmailInbox:UseSsl must be true (IMAPS TLS 1.2+).");
        if (!HasCredentials())
            errors.Add("Email inbox credentials are missing: set NLK_EMAIL_PASSWORD or NLK_EMAIL_CLIENT_SECRET.");
        if (PollSeconds < 5 || PollSeconds > 3600) errors.Add("EmailInbox:PollSeconds must be between 5 and 3600.");
        if (MaxMessagesPerPoll < 1 || MaxMessagesPerPoll > 100)
            errors.Add("EmailInbox:MaxMessagesPerPoll must be between 1 and 100.");
        if (MaxBodyChars < 1) errors.Add("EmailInbox:MaxBodyChars must be positive.");
        if (MaxImageBytesPerFile < 1) errors.Add("EmailInbox:MaxImageBytesPerFile must be positive.");
        if (MaxImageBytesPerEmail < MaxImageBytesPerFile)
            errors.Add("EmailInbox:MaxImageBytesPerEmail must be at least MaxImageBytesPerFile.");
        if (MaxImagesPerEmail < 1 || MaxImagesPerEmail > 100)
            errors.Add("EmailInbox:MaxImagesPerEmail must be between 1 and 100.");
        if (MaxAttempts < 1 || MaxAttempts > 20) errors.Add("EmailInbox:MaxAttempts must be between 1 and 20.");
        if (SenderMerchantConflictPolicy is not ("PreferSender" or "PreferBody" or "FlagInReview"))
            errors.Add("EmailInbox:SenderMerchantConflictPolicy must be PreferSender, PreferBody or FlagInReview.");

        return errors;
    }
}

/// <summary>
/// Non-secret SMTP defaults for manual, operator-triggered replies.
/// Password is read only from NLK_EMAIL_SMTP_PASSWORD.
/// </summary>
public class EmailSmtpOptions
{
    public string Host { get; set; } = "";
    public int Port { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string Username { get; set; } = "";
    public string From { get; set; } = "";

    public static bool HasCredentials() =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("NLK_EMAIL_SMTP_PASSWORD"));

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(Host)) errors.Add("EmailSmtp:Host is required.");
        if (Port < 1 || Port > 65535) errors.Add("EmailSmtp:Port must be between 1 and 65535.");
        if (!UseSsl) errors.Add("EmailSmtp:UseSsl must be true (TLS 1.2+).");
        if (string.IsNullOrWhiteSpace(From)) errors.Add("EmailSmtp:From is required.");
        if (!HasCredentials()) errors.Add("SMTP password is missing: set NLK_EMAIL_SMTP_PASSWORD.");
        return errors;
    }
}
