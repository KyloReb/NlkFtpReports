using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class EmailCredentialStoreTests
{
    [Fact]
    public void DpapiFileRoundTripsPassword()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = TempPath();
        try
        {
            EmailCredentialStore.SaveDpapiFile("secret-app-password", path);
            Assert.Equal("secret-app-password", EmailCredentialStore.ReadDpapiFile(path));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    [Fact]
    public void EnvVarTakesPrecedenceOverDpapiFile()
    {
        if (!OperatingSystem.IsWindows()) return;
        var path = TempPath();
        var previous = Environment.GetEnvironmentVariable("NLK_EMAIL_PASSWORD");
        try
        {
            EmailCredentialStore.SaveDpapiFile("file-password", path);
            Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", "env-password");
            Assert.Equal("env-password", EmailCredentialStore.ResolvePassword("NLK_EMAIL_PASSWORD", "NLK_EMAIL_CLIENT_SECRET", path));
        }
        finally
        {
            Environment.SetEnvironmentVariable("NLK_EMAIL_PASSWORD", previous);
            if (File.Exists(path)) File.Delete(path);
        }
    }

    [Fact]
    public void CorruptDpapiFileReturnsNull()
    {
        var path = TempPath();
        try
        {
            File.WriteAllBytes(path, [1, 2, 3, 4]);
            Assert.Null(EmailCredentialStore.ReadDpapiFile(path));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private static string TempPath() =>
        Path.Combine(Path.GetTempPath(), "nlk-cred-" + Guid.NewGuid().ToString("N") + ".bin");
}
