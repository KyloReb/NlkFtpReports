using System.Net;
using Microsoft.Extensions.Logging.Abstractions;
using NlkFtpReports.Services;
using Xunit;

namespace NlkFtpReports.Tests;

public class ComplaintSheetServiceTests
{
    private sealed class FakeHandler : HttpMessageHandler
    {
        private readonly Queue<(HttpStatusCode Code, string Body)> _responses;

        public FakeHandler(params (HttpStatusCode Code, string Body)[] responses) =>
            _responses = new Queue<(HttpStatusCode, string)>(responses);

        public int Calls { get; private set; }
        public string? LastJson { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls++;
            LastJson = request.Content == null
                ? null
                : await request.Content.ReadAsStringAsync(cancellationToken);

            var (code, body) = _responses.Count > 0
                ? _responses.Dequeue()
                : (HttpStatusCode.OK, "{\"ok\":true}");
            return new HttpResponseMessage(code) { Content = new StringContent(body) };
        }
    }

    private static ComplaintSheetService Service(string? url, HttpMessageHandler handler) =>
        new(NullLogger<ComplaintSheetService>.Instance, url, handler);

    [Fact]
    public async Task BlankUrlSkipsWithoutAnyHttpCall()
    {
        var handler = new FakeHandler();
        var service = Service("", handler);

        var ok = await service.SendAsync(new[] { new object[] { "", "row" } });

        Assert.False(ok.Ok);
        Assert.False(service.IsConfigured);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task IncludesWriteTokenWhenConfigured()
    {
        Environment.SetEnvironmentVariable("NLK_COMPLAINT_SHEET_TOKEN", "sheet-write-token");
        try
        {
            var handler = new FakeHandler((HttpStatusCode.OK, "{\"ok\":true,\"start\":308,\"rows\":1}"));
            var service = Service("https://example.test/exec", handler);

            var ok = await service.SendAsync(new[] { new object[] { "", "row" } });

            Assert.True(ok.Ok);
            Assert.Contains("\"token\":\"sheet-write-token\"", handler.LastJson);
        }
        finally { Environment.SetEnvironmentVariable("NLK_COMPLAINT_SHEET_TOKEN", null); }
    }

    [Fact]
    public async Task SuccessPostsOneJsonArrayOfRows()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, "{\"ok\":true,\"start\":283,\"rows\":1}"));
        var service = Service("https://example.test/exec", handler);

        var ok = await service.SendAsync(new[]
        {
            new object[] { "", "", "127002", "19-Dec-26", 635.00m, "card", "account", "name", "REVERSAL", "TST" }
        });

        Assert.True(ok.Ok);
        Assert.Equal(1, handler.Calls);
        Assert.StartsWith("{\"year\":2026,\"rows\":[[", handler.LastJson);
        Assert.Contains("\"19-Dec-26\"", handler.LastJson);
        Assert.Contains("635.00", handler.LastJson);
    }

    [Fact]
    public async Task PayloadCarriesTransactionYear()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, "{\"ok\":true,\"v\":3}"));
        var service = Service("https://example.test/exec", handler);

        var ok = await service.SendAsync(new[] { new object[] { "", "row" } }, 2027);

        Assert.True(ok.Ok);
        Assert.StartsWith("{\"year\":2027,\"rows\":[[", handler.LastJson);
    }

    [Fact]
    public async Task RejectedPayloadRetriesAndDoesNotThrow()
    {
        var rejected = (HttpStatusCode.OK, "{\"ok\":false,\"error\":\"boom\"}");
        var handler = new FakeHandler(rejected, rejected);
        var service = Service("https://example.test/exec", handler);

        var ok = await service.SendAsync(new[] { new object[] { "", "row" } });

        Assert.False(ok.Ok);
        Assert.Equal(2, handler.Calls);
    }

    [Fact]
    public async Task UpdatePayloadCarriesTargetRowAndClear()
    {
        var handler = new FakeHandler((HttpStatusCode.OK, "{\"ok\":true,\"start\":6,\"v\":4}"));
        var service = Service("https://example.test/exec", handler);

        var result = await service.SendAsync(
            new[] { new object[] { "", "row" } }, 2027, 6, 2026, 284);

        Assert.True(result.Ok);
        Assert.Equal(6, result.StartRow);
        Assert.Contains("\"row\":6", handler.LastJson);
        Assert.Contains("\"clearYear\":2026", handler.LastJson);
        Assert.Contains("\"clearRow\":284", handler.LastJson);
    }

    [Fact]
    public async Task HttpErrorRetriesAndDoesNotThrow()
    {
        var error = (HttpStatusCode.InternalServerError, "server error");
        var handler = new FakeHandler(error, error);
        var service = Service("https://example.test/exec", handler);

        var ok = await service.SendAsync(new[] { new object[] { "", "row" } });

        Assert.False(ok.Ok);
        Assert.Equal(2, handler.Calls);
    }
}
