using System.Net;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

var builder = WebApplication.CreateBuilder(args);

// ── Configuration ──
// Bind NlkFtpSettings from appsettings.json section
builder.Services.Configure<NlkFtpSettings>(
    builder.Configuration.GetSection("NlkFtpSettings"));

// ── DI Registration ──
builder.Services.AddScoped<IArchiveService, ArchiveService>();
builder.Services.AddSingleton<ArchiveWatcherService>();
builder.Services.AddSingleton<SearchService>();
builder.Services.AddScoped<FindService>();
builder.Services.AddSingleton<BinService>();

// ── Ticket verification / persistence ──
builder.Services.AddSingleton<TicketDb>();
builder.Services.AddScoped<TicketVerificationService>();
builder.Services.AddScoped<TicketService>();
builder.Services.AddSingleton<ComplaintSheetService>();
builder.Services.AddSingleton<BssCompareState>();

// ── Blazor Interactive Server ──
builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

// ── Health checks ──
builder.Services.AddHealthChecks();

var app = builder.Build();

// ── Request logging (client IP + duration) ──
app.Use(async (ctx, next) =>
{
    var sw = System.Diagnostics.Stopwatch.StartNew();
    await next();
    sw.Stop();

    var ip = ctx.Connection.RemoteIpAddress;
    if (ip != null && !IPAddress.IsLoopback(ip))
    {
        var dur = sw.ElapsedMilliseconds;
        if (dur > 500)
        {
            var logger = ctx.RequestServices.GetRequiredService<ILogger<Program>>();
            logger.LogWarning("SLOW REQUEST ({Duration}ms): {Method} {Path} from {IP}",
                dur, ctx.Request.Method, ctx.Request.Path, ip);
        }
    }
});

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

// ── Security headers ──
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    await next();
});

app.UseStaticFiles();
app.UseAntiforgery();

app.MapRazorComponents<NlkFtpReports.Components.App>()
    .AddInteractiveServerRenderMode();

// ── Start file watcher ──
var watcher = app.Services.GetRequiredService<ArchiveWatcherService>();
watcher.Start();

// ── Ticket store (creates/updates schema on startup) ──
var ticketDb = app.Services.GetRequiredService<TicketDb>();
app.Services.GetRequiredService<ILogger<Program>>()
    .LogInformation("Ticket database ready at {Path}", ticketDb.DatabasePath);

// ── Health check endpoint ──
app.MapHealthChecks("/health");

// ── Diagnostics dashboard ──
app.MapDiagnostics();

// ── Desktop BSS compare overlay (read-only LAN snapshot) ──
app.MapGet("/api/bss-compare", async (HttpRequest request, BssCompareState state, TicketService tickets) =>
{
    var all = (await tickets.ListAsync())
        .OrderByDescending(t => t.TransactionDate)
        .ThenByDescending(t => t.Id)
        .ToList();

    var step = request.Query["step"].ToString();
    var hasTicket = long.TryParse(request.Query["ticket"], out var id) && id > 0;
    var isStep = step == "-1" || step == "1";
    var snapshot = state.Current ?? new BssCompareSnapshot(0, 0, "", "", "", "", "", DateTime.UtcNow);

    if (isStep || hasTicket)
    {
        TicketRecord? target = null;
        if (isStep)
        {
            var index = all.FindIndex(t => t.Id == snapshot.TicketId);
            if (index < 0) index = 0;
            var next = index + (step == "1" ? 1 : -1);
            target = next >= 0 && next < all.Count ? all[next] : all.Count > 0 ? all[index] : null;
        }
        else
        {
            target = all.FirstOrDefault(t => t.Id == id);
            if (target == null) return Results.NotFound();
        }

        if (target != null)
        {
            var evidences = await tickets.GetEvidencesAsync(target.Id);
            var line = TicketEvidencePresenter.PrimaryLine(evidences) ?? target.MatchedLine;
            TransactionRow? row = null;
            if (!string.IsNullOrWhiteSpace(line) && TransactionRowParser.TryParse(line, out var parsed))
                row = parsed;
            snapshot = state.Set(target, row);
        }
    }

    var pos = snapshot.TicketId > 0 ? all.FindIndex(t => t.Id == snapshot.TicketId) + 1 : 0;

    if (string.Equals(request.Query["format"], "text", StringComparison.OrdinalIgnoreCase))
    {
        var text = $"{snapshot.TicketId}|{snapshot.DailyNumber}|{snapshot.Status}|{snapshot.UpdatedAtUtc.Ticks}|{pos}|{all.Count}|{snapshot.Remarks}|{(snapshot.Processed ? "1" : "0")}\n" +
                   $"{snapshot.Date}\n{snapshot.Card}\n{snapshot.Account}\n{snapshot.Trace}\n";
        return Results.Text(text, "text/plain");
    }

    return Results.Json(snapshot);
});

app.MapPost("/api/bss-compare/classify", async (HttpRequest request, TicketService tickets, BssCompareState state) =>
{
    BssClassificationRequest? body;
    try { body = await request.ReadFromJsonAsync<BssClassificationRequest>(); }
    catch { return Results.BadRequest(new { ok = false, message = "Invalid JSON." }); }

    if (body == null || body.TicketId <= 0)
        return Results.BadRequest(new { ok = false, message = "Ticket is required." });

    var result = await tickets.ClassifyBssAsync(
        body.TicketId, body.Classification ?? "", body.BssAmount, body.BssTrace);
    if (result.Ok && state.Current?.TicketId == body.TicketId)
        state.SetRemarks(result.Remarks);
    return Results.Json(new { ok = result.Ok, remarks = result.Remarks, message = result.Message });
});

app.MapPost("/api/bss-compare/processed", async (HttpRequest request, TicketService tickets, BssCompareState state) =>
{
    BssProcessedRequest? body;
    try { body = await request.ReadFromJsonAsync<BssProcessedRequest>(); }
    catch { return Results.BadRequest(new { ok = false, message = "Invalid JSON." }); }

    if (body == null || body.TicketId <= 0)
        return Results.BadRequest(new { ok = false, message = "Ticket is required." });

    var ok = await tickets.SetBssProcessedAsync(body.TicketId, body.Processed);
    if (ok && state.Current?.TicketId == body.TicketId)
        state.SetProcessed(body.Processed);
    return Results.Json(new { ok, processed = body.Processed });
});

app.Run();

sealed record BssClassificationRequest(long TicketId, string Classification, decimal? BssAmount, string? BssTrace);
sealed record BssProcessedRequest(long TicketId, bool Processed);

/// <summary>
/// Strongly-typed settings from appsettings.json section "NlkFtpSettings".
/// Centralized here so all services read from one source.
/// </summary>
public class NlkFtpSettings
{
    /// <summary>Path to the folder containing .rar files.</summary>
    public string WatchDirectory { get; set; } = string.Empty;

    /// <summary>Folder watched for newly downloaded archives.</summary>
    public string DownloadsDirectory { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    /// <summary>Backup copy folder for downloaded archives. Relative to the app folder.</summary>
    public string BackupDirectory { get; set; } = "Backups";

    /// <summary>Path to UnRAR.exe. Defaults to Program Files\WinRAR\UnRAR.exe.</summary>
    public string UnrarPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinRAR", "UnRAR.exe");

    /// <summary>Normalized BIN lookup table. Relative to the app folder.</summary>
    public string BinDataPath { get; set; } = Path.Combine("Data", "bins.csv");

    /// <summary>Links shown in the viewer status bar quick-links popover.</summary>
    public List<QuickLink> QuickLinks { get; set; } = new();

    /// <summary>SQLite database for submitted tickets. Relative to the app folder.</summary>
    public string TicketDbPath { get; set; } = Path.Combine("Data", "tickets.db");

    /// <summary>Days either side of the ticket date to scan for archives.</summary>
    public int TicketDateWindowDays { get; set; } = 3;

    /// <summary>Report filename prefixes eligible for transaction verification.</summary>
    public string[] TicketReportPrefixes { get; set; } =
        { "DATR", "DREJ", "DUNR", "DABN", "DTNS", "DUNR_WIZAR" };

    /// <summary>
    /// Patterns for auto-open tabs. Each entry specifies a Folder (substring match),
    /// optional SubFolder, and Prefixes (filename starts with).
    /// </summary>
    public List<AutoOpenPattern> AutoOpenPatterns { get; set; } = new()
    {
        new() { Folder = "NLK_REPORTS_EMV", SubFolder = "TXT", Prefixes = new[] { "DATR", "DREJ", "DUNR", "DABN" } },
        new() { Folder = "SALE_POS",         Prefixes = new[] { "DATR_GHL", "DREJ" } },
        new() { Folder = "SALE_DCCCO",       Prefixes = new[] { "DATR_WIZAR", "DTNS_WIZAR" } },
        new() { Folder = "CASHOUT_POS",      Prefixes = new[] { "DREJ" } }
    };
}

public class QuickLink
{
    public string Label { get; set; } = "";
    public string Url { get; set; } = "";
    public string Subtitle { get; set; } = "";
}

public class AutoOpenPattern
{
    /// <summary>Entry key must contain this folder name (e.g. "NLK_REPORTS_EMV").</summary>
    public string Folder { get; set; } = "";

    /// <summary>Optional subfolder filter (e.g. "TXT").</summary>
    public string? SubFolder { get; set; }

    /// <summary>Filenames must start with one of these prefixes.</summary>
    public string[] Prefixes { get; set; } = Array.Empty<string>();
}
