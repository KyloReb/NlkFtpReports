using System.Security.Cryptography;
using System.Text;

namespace NlkFtpReports.Services;

/// <summary>
/// Resolves email secrets from environment variables first, then a Windows
/// DPAPI-encrypted file in Data\email-credential.bin (CurrentUser scope).
/// Plaintext secrets are never stored in appsettings.json, logs or the UI.
/// </summary>
public static class EmailCredentialStore
{
    public const string FileName = "email-credential.bin";

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "Data", FileName);

    public static string? ResolvePassword(
        string primaryEnvVar, string? fallbackEnvVar = null, string? path = null) =>
        NonEmpty(Environment.GetEnvironmentVariable(primaryEnvVar)) ??
        (fallbackEnvVar == null ? null : NonEmpty(Environment.GetEnvironmentVariable(fallbackEnvVar))) ??
        ReadDpapiFile(path ?? DefaultPath);

    public static string? ResolveInboxPassword() =>
        ResolvePassword("NLK_EMAIL_PASSWORD", "NLK_EMAIL_CLIENT_SECRET");

    public static string? ResolveSmtpPassword() =>
        ResolvePassword("NLK_EMAIL_SMTP_PASSWORD", "NLK_EMAIL_PASSWORD");

    public static bool HasCredential() => ResolveInboxPassword() != null;

    public static string? ReadDpapiFile(string? path = null)
    {
        if (!OperatingSystem.IsWindows()) return null;
        var file = path ?? DefaultPath;
        if (!File.Exists(file)) return null;
        try
        {
            var plain = ProtectedData.Unprotect(
                File.ReadAllBytes(file), null, DataProtectionScope.CurrentUser);
            return NonEmpty(Encoding.UTF8.GetString(plain));
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    public static void SaveDpapiFile(string password, string? path = null)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DPAPI credential storage requires Windows.");
        var file = path ?? DefaultPath;
        var dir = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var cipher = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(password), null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(file, cipher);
    }

    private static string? NonEmpty(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value;
}
