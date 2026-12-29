using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

/// <summary>SMTP send boundary for operator-triggered replies only.</summary>
public interface IEmailSmtpSender
{
    Task<string> SendAsync(MimeMessage message, EmailSmtpOptions options, CancellationToken ct = default);
}

/// <summary>MailKit SMTP sender with TLS 1.2+ and certificate validation always on.</summary>
public sealed class MailKitSmtpSender : IEmailSmtpSender
{
    public async Task<string> SendAsync(
        MimeMessage message, EmailSmtpOptions options, CancellationToken ct = default)
    {
        var password = Environment.GetEnvironmentVariable("NLK_EMAIL_SMTP_PASSWORD");
        if (string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("SMTP password is missing.");
        var errors = options.Validate();
        if (errors.Count > 0)
            throw new InvalidOperationException(string.Join("; ", errors));

        using var client = new SmtpClient { Timeout = 30_000 };
        var socketOptions = options.Port == 465
            ? SecureSocketOptions.SslOnConnect
            : SecureSocketOptions.StartTls;
        await client.ConnectAsync(options.Host, options.Port, socketOptions, ct);
        await client.AuthenticateAsync(options.Username, password, ct);
        var messageId = await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
        return messageId;
    }
}
