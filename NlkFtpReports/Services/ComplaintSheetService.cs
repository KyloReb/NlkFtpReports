using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace NlkFtpReports.Services;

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

    /// <summary>
    /// POSTs one or more A-J rows. Returns true only when the Web App
    /// acknowledged the write; returns false when disabled or on any failure.
    /// </summary>
    public Task<bool> SendAsync(IReadOnlyList<object[]> rows) => SendAsync(rows, 2026);

    /// <summary>
    /// POSTs one or more A-J rows, routed to the workbook for the given year.
    /// Returns true only when the Web App acknowledged the write; returns false
    /// when disabled or on any failure.
    /// </summary>
    public async Task<bool> SendAsync(IReadOnlyList<object[]> rows, int year)
    {
        if (_url is null || rows.Count == 0) return false;

        var json = JsonSerializer.Serialize(new { year, rows });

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
                if (result is { Ok: true }) return true;

                _logger.LogWarning("Complaint sheet rejected the payload (attempt {Attempt}): {Error}",
                    attempt, result?.Error ?? body);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Complaint sheet POST error (attempt {Attempt})", attempt);
            }
        }

        return false;
    }

    private sealed record SheetResponse
    {
        [JsonPropertyName("ok")]
        public bool Ok { get; init; }

        [JsonPropertyName("error")]
        public string? Error { get; init; }
    }
}
