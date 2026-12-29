using System.Net;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;
using NlkFtpReports.Services;

var builder = WebApplication.CreateBuilder(args);

// ── Configuration ──
// Bind NlkFtpSettings from appsettings.json section
builder.Services.Configure<NlkFtpSettings>(
    builder.Configuration.GetSection("NlkFtpSettings"));
builder.Services.Configure<EmailInboxOptions>(
    builder.Configuration.GetSection("EmailInbox"));
builder.Services.Configure<EmailSmtpOptions>(
    builder.Configuration.GetSection("EmailSmtp"));

var emailStartupOptions = builder.Configuration.GetSection("EmailInbox").Get<EmailInboxOptions>() ?? new();
var emailStartupErrors = emailStartupOptions.Validate();
if (emailStartupErrors.Count > 0)
    builder.Services.PostConfigure<EmailInboxOptions>(o => o.Enabled = false);

builder.Services.AddSingleton<SenderRegistry>(sp => new SenderRegistry(
    sp.GetRequiredService<IOptions<EmailInboxOptions>>().Value.SenderRegistryPath,
    sp.GetRequiredService<ILogger<SenderRegistry>>()));
builder.Services.AddSingleton<IAttachmentStore, AttachmentStore>();
builder.Services.AddSingleton<IEmailClientFactory, MailKitEmailClientFactory>();
builder.Services.AddScoped<EmailInboxPreviewService>();
builder.Services.AddSingleton<IEmailSmtpSender, MailKitSmtpSender>();
builder.Services.AddScoped<EmailApprovalService>();
builder.Services.AddScoped<EmailReplyService>();
if (emailStartupErrors.Count == 0 && emailStartupOptions.Enabled)
    builder.Services.AddHostedService<EmailInboxPoller>();

// ── DI Registration ──
builder.Services.AddScoped<IArchiveService, ArchiveService>();
builder.Services.AddSingleton<ArchiveWatcherService>();
builder.Services.AddSingleton<SearchService>();
builder.Services.AddScoped<FindService>();
builder.Services.AddSingleton<BinService>();

// ── Ticket verification / persistence ──
builder.Services.AddSingleton<TicketDb>();
builder.Services.AddSingleton<IEmailSubmissionStore>(sp => sp.GetRequiredService<TicketDb>());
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

// ── Email intake startup validation (fail-closed: invalid config stops only intake) ──
if (emailStartupErrors.Count > 0)
{
    app.Services.GetRequiredService<ILogger<Program>>()
        .LogWarning("Email intake disabled by startup validation: {Errors}", string.Join("; ", emailStartupErrors));
}
else if (emailStartupOptions.Enabled)
{
    app.Services.GetRequiredService<ILogger<Program>>()
        .LogInformation("Email intake enabled for {Host}:{Port}", emailStartupOptions.Host, emailStartupOptions.Port);
}

// ── LAN-only image attachments for operator review (never a static path) ──
app.MapGet("/api/email-attachments/{messageId}/{id:long}", async (
    string messageId, long id, HttpContext ctx, TicketDb db) =>
{
    var row = (await db.ListEmailAttachmentsAsync(messageId))
        .FirstOrDefault(a => a.Id == id && a.IsImage);
    if (row == null) return Results.NotFound();
    var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Data", "email-attachments"));
    var full = Path.GetFullPath(row.StoredPath);
    if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) ||
        !File.Exists(full)) return Results.NotFound();
    var contentType = row.ContentType is "image/png" or "image/jpeg" or "image/gif" or "image/webp"
        ? row.ContentType : "application/octet-stream";
    ctx.Response.Headers.CacheControl = "no-store";
    return Results.File(full, contentType);
});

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
    var all = await tickets.ListAsync();
    var remaining = BssCompareQueue.Remaining(all, state.ShowNotFound);

    var step = request.Query["step"].ToString();
    var hasTicket = long.TryParse(request.Query["ticket"], out var id) && id > 0;
    var isStep = step == "-1" || step == "1";
    var snapshot = state.Current ?? new BssCompareSnapshot(0, 0, "", "", "", "", "", DateTime.UtcNow);

    if (isStep)
    {
        var target = BssCompareQueue.Step(remaining, snapshot.TicketId, step == "1" ? 1 : -1);
        snapshot = state.Set(target, await ResolveBssRowAsync(tickets, target));
    }
    else if (hasTicket)
    {
        var target = all.FirstOrDefault(t => t.Id == id);
        if (target == null) return Results.NotFound();
        snapshot = state.Set(target, await ResolveBssRowAsync(tickets, target));
    }

    var pos = BssCompareQueue.Position(remaining, snapshot.TicketId);

    if (string.Equals(request.Query["format"], "text", StringComparison.OrdinalIgnoreCase))
    {
        var text = $"{snapshot.TicketId}|{snapshot.DailyNumber}|{snapshot.Status}|{snapshot.UpdatedAtUtc.Ticks}|{pos}|{remaining.Count}|{snapshot.Remarks}|{(snapshot.Processed ? "1" : "0")}|{(state.ShowNotFound ? "1" : "0")}|{(snapshot.HasReversal ? "1" : "0")}\n" +
                   $"{snapshot.Date}\n{snapshot.Card}\n{snapshot.Account}\n{snapshot.Trace}\n{snapshot.Amount}\n";
        return Results.Text(text, "text/plain");
    }

    return Results.Json(snapshot);
});

static async Task<TransactionRow?> ResolveBssRowAsync(TicketService tickets, TicketRecord? target)
{
    if (target == null) return null;
    var evidences = await tickets.GetEvidencesAsync(target.Id);
    var line = TicketEvidencePresenter.PrimaryLine(evidences) ?? target.MatchedLine;
    return !string.IsNullOrWhiteSpace(line) && TransactionRowParser.TryParse(line, out var parsed)
        ? parsed
        : null;
}

app.MapPost("/api/bss-compare/classify", async (HttpRequest request, TicketService tickets, BssCompareState state) =>
{
    BssClassificationRequest? body;
    try { body = await request.ReadFromJsonAsync<BssClassificationRequest>(); }
    catch { return Results.BadRequest(new { ok = false, message = "Invalid JSON." }); }

    if (body == null || body.TicketId <= 0)
        return Results.BadRequest(new { ok = false, message = "Ticket is required." });

    var result = await tickets.ClassifyBssAsync(
        body.TicketId, body.Classification ?? "", body.BssAmount, body.BssTrace, body.Fields);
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

app.MapPost("/api/bss-compare/show-not-found", async (HttpRequest request, BssCompareState state) =>
{
    BssShowNotFoundRequest? body;
    try { body = await request.ReadFromJsonAsync<BssShowNotFoundRequest>(); }
    catch { return Results.BadRequest(new { ok = false, message = "Invalid JSON." }); }

    if (body == null) return Results.BadRequest(new { ok = false, message = "Body is required." });

    var show = state.SetShowNotFound(body.ShowNotFound);
    return Results.Json(new { ok = true, showNotFound = show });
});

app.MapPost("/api/bss-compare/screenshot", async (HttpRequest request, TicketService tickets, TicketDb db) =>
{
    long.TryParse(request.Query["ticketId"], out var id);
    var name = request.Query["name"].ToString();
    if (id <= 0 || !BssScreenshotStore.IsSafeFileName(name))
        return Results.BadRequest(new { ok = false, message = "Invalid ticket or filename." });
    if (await db.GetAsync(id) == null)
        return Results.NotFound(new { ok = false, message = "Ticket not found." });

    using var ms = new MemoryStream();
    var buffer = new byte[81920];
    int read;
    while ((read = await request.Body.ReadAsync(buffer)) > 0)
    {
        if (ms.Length + read > BssScreenshotStore.MaxBytes)
            return Results.BadRequest(new { ok = false, message = "Screenshot too large." });
        ms.Write(buffer, 0, read);
    }
    var bytes = ms.ToArray();
    if (!BssScreenshotStore.IsPng(bytes))
        return Results.BadRequest(new { ok = false, message = "Not a PNG image." });

    var dir = Path.Combine(AppContext.BaseDirectory, "Data", "screenshots");
    var stored = await BssScreenshotStore.SaveAsync(dir, id, name, bytes);
    await tickets.SetBssScreenshotAsync(id, stored);
    return Results.Json(new { ok = true, file = stored });
});

app.MapGet("/api/tickets/{id:long}/screenshot", async (long id, HttpContext ctx, TicketDb db) =>
{
    var ticket = await db.GetAsync(id);
    var dir = Path.Combine(AppContext.BaseDirectory, "Data", "screenshots");
    var path = ticket == null ? null : BssScreenshotStore.ResolvePath(dir, ticket.BssScreenshot);
    if (path == null) return Results.NotFound();
    ctx.Response.Headers.CacheControl = "no-store";
    return Results.File(path, "image/png");
});

app.MapGet("/api/bss-compare/posdwd-screenshot", (HttpRequest request, HttpContext ctx) =>
{
    ctx.Response.Headers.CacheControl = "no-store";
    var name = request.Query["name"].ToString();
    var path = BssScreenshotStore.ResolvePath(BssScreenshotStore.PosdwdDir, name);
    return path == null ? Results.NotFound() : Results.File(path, "image/png");
});

app.Run();

sealed record BssClassificationRequest(
    long TicketId, string Classification, decimal? BssAmount, string? BssTrace, BssFieldEdit? Fields);
sealed record BssProcessedRequest(long TicketId, bool Processed);
sealed record BssShowNotFoundRequest(bool ShowNotFound);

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
