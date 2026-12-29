using NlkFtpReports.Services;

namespace NlkFtpReports.Tests;

public class SenderRegistryTests
{
    [Fact]
    public void SeedFileHasSevenEnabledSenderMerchantPairs()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Data", "senders.json");
        var registry = new SenderRegistry(path);

        var entries = registry.Load();
        Assert.Equal(7, entries.Count);
        Assert.Equal("DCCCO", registry.ResolveMerchant("atmcentercards@dccco.coop"));
        Assert.Equal("KENZO KEISHA BPRC", registry.ResolveMerchant("sundaemush25@gmail.com"));
        Assert.Equal("SMPCC", registry.ResolveMerchant("smpc.latrinidad2018@gmail.com"));
        Assert.Equal("RB JAMINDAN", registry.ResolveMerchant("lasernalovely@gmail.com"));
        Assert.Equal("SUYO MPC BITALAG", registry.ResolveMerchant("smpcbitalag@yahoo.com"));
        Assert.Equal("RB DOLORES", registry.ResolveMerchant("apluscavite@gmail.com"));
        Assert.Equal("DJHARS REMITTANCE SER.", registry.ResolveMerchant("dnasrimah@gmail.com"));
    }

    [Fact]
    public void ResolveRequiresExactAddressAndIgnoresDisplayName()
    {
        using var temp = new TempFile("[]");
        var registry = new SenderRegistry(temp.Path);

        temp.Write("""[{ "Email": " Client@Example.COM ", "Merchant": "ACME", "Enabled": true }]""");

        Assert.Equal("ACME", registry.ResolveMerchant("client@example.com"));
        Assert.Null(registry.ResolveMerchant("ACME <client@example.com>"));
        Assert.Null(registry.ResolveMerchant("other@example.com"));
    }

    [Fact]
    public void HotReloadPicksUpDisableAndDeletionWithoutRestart()
    {
        using var temp = new TempFile("""[{ "Email": "a@example.com", "Merchant": "FIRST", "Enabled": true }]""");
        var registry = new SenderRegistry(temp.Path);
        Assert.Equal("FIRST", registry.ResolveMerchant("a@example.com"));

        temp.Write("""[{ "Email": "a@example.com", "Merchant": "FIRST", "Enabled": false }]""");
        Assert.Null(registry.ResolveMerchant("a@example.com"));

        temp.Write("[]");
        Assert.Null(registry.ResolveMerchant("a@example.com"));
    }

    [Fact]
    public void MalformedDuplicateAndOverCapRowsAreSkipped()
    {
        using var temp = new TempFile("[]");
        var rows = new List<string>
        {
            """{ "Email": "bad-address", "Merchant": "BAD", "Enabled": true }""",
            """{ "Email": "ok@example.com", "Merchant": "", "Enabled": true }""",
            """{ "Email": "ok@example.com", "Merchant": "FIRST", "Enabled": true }""",
            """{ "Email": "ok@example.com", "Merchant": "SECOND", "Enabled": true }"""
        };
        for (var i = 0; i < SenderRegistry.MaxSenders + 5; i++)
            rows.Add($$"""{ "Email": "s{{i}}@example.com", "Merchant": "M{{i}}", "Enabled": true }""");

        temp.Write("[" + string.Join(",", rows) + "]");
        var registry = new SenderRegistry(temp.Path);
        var entries = registry.Load();

        Assert.Equal(SenderRegistry.MaxSenders, entries.Count);
        Assert.Equal("FIRST", registry.ResolveMerchant("ok@example.com"));
        Assert.NotEmpty(registry.LastWarnings);
    }

    private sealed class TempFile : IDisposable
    {
        private long _ticks = 638_000_000_000_000_000L;
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
            "nlk-senders-" + Guid.NewGuid().ToString("N") + ".json");

        public TempFile(string content) => Write(content);

        public void Write(string content)
        {
            File.WriteAllText(Path, content);
            File.SetLastWriteTimeUtc(Path, new DateTime(++_ticks, DateTimeKind.Utc));
        }

        public void Dispose()
        {
            if (File.Exists(Path)) File.Delete(Path);
        }
    }
}
