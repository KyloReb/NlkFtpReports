using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NlkFtpReports.Services;

/// <summary>Outcome of a complaint sheet write: success and the row used.</summary>
public sealed record SheetSendResult(bool Ok, int StartRow);

/// <summary>
/// Sends processed-ticket rows to the complaint sheet's Apps Script Web App.
/// The /exec URL comes only from the NLK_COMPLAINT_SHEET_URL environment
/// variable; when it is unset, sending is skipped without any HTTP call.
/// All failures are logged and swallowed so they never affect verification.
/// </summary>
public sealed class ComplaintSheetService
{
    private static readonly JsonSerializerOptions ResponseOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private readonly ILogger<ComplaintSheetService> _logger;
    private readonly HttpClient _http;
    private readonly string? _url;

    public ComplaintSheetService(
        ILogger<ComplaintSheetService> logger,
        string? url = null,
        HttpMessageHandler? handler = null)
    {
        _logger = logger;

        var configured = url ?? Environment.GetEnvironmentVariable("NLK_COMPLAINT_SHEET_URL");
        _url = string.IsNullOrWhiteSpace(configured) ? null : configured.Trim();

        _http = new HttpClient(handler ?? new HttpClientHandler())
        {
            Timeout = TimeSpan.FromSeconds(10)
        };
    }

    public bool IsConfigured => _url is not null;

    public Task<SheetSendResult> SendAsync(IReadOnlyList<object[]> rows) => SendAsync(rows, 2026);

    public Task<SheetSendResult> SendAsync(IReadOnlyList<object[]> rows, int year) =>
        SendAsync(rows, year, 0);

    /// <summary>
    /// POSTs rows to the given year's workbook. A positive targetRow updates
    /// that exact row instead of appending; clearYear/clearRow clear a row in
    /// another year's workbook first. Never throws to the caller.
    /// </summary>
    public async Task<SheetSendResult> SendAsync(
        IReadOnlyList<object[]> rows,
        int year,
        int targetRow,
        int clearYear = 0,
        int clearRow = 0)
    {
        if (_url is null || rows.Count == 0) return new SheetSendResult(false, 0);

        var token = Environment.GetEnvironmentVariable("NLK_COMPLAINT_SHEET_TOKEN");
        var payload = new Dictionary<string, object?>
        {
            ["year"] = year,
            ["rows"] = rows,
            ["row"] = targetRow > 0 ? targetRow : null,
            ["clearYear"] = clearYear > 0 ? clearYear : null,
            ["clearRow"] = clearRow > 0 ? clearRow : null
        };
        if (!string.IsNullOrWhiteSpace(token)) payload["token"] = token.Trim();
        var json = JsonSerializer.Serialize(payload);

        for (var attempt = 1; attempt <= 2; attempt++)
        {
            try
            {
                using var content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await _http.PostAsync(_url, content);
                var body = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogWarning("Complaint sheet POST failed (attempt {Attempt}): HTTP {Status}",
                        attempt, (int)response.StatusCode);
                    continue;
                }

                var result = JsonSerializer.Deserialize<SheetResponse>(body, ResponseOptions);
                if (result is { Ok: true })
                    return new SheetSendResult(true,
                        result.StartRow > 0 ? result.StartRow : targetRow);

                _logger.LogWarning("Complaint sheet rejected the payload (attempt {Attempt}): {Error}",
                    attempt, result?.Error ?? body);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Complaint sheet POST error (attempt {Attempt})", attempt);
            }
        }

        return new SheetSendResult(false, 0);
    }

    private sealed record SheetResponse
    {
        [JsonPropertyName("ok")]
        public bool Ok { get; init; }

        [JsonPropertyName("error")]
        public string? Error { get; init; }

        [JsonPropertyName("start")]
        public int StartRow { get; init; }
    }
}
