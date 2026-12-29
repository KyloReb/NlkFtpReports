namespace NlkFtpReports.Tests;

internal static class EmailFixture
{
    public static string Read(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Emails", name));
}
