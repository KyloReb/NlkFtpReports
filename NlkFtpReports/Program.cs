using System.Net;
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

// ── Health check endpoint ──
app.MapHealthChecks("/health");

// ── Diagnostics ──
app.MapGet("/diagnostics", (ILogger<Program> logger) =>
{
    var mem = GC.GetTotalMemory(false);
    var proc = System.Diagnostics.Process.GetCurrentProcess();
    var memMb = mem / 1024 / 1024;
    var wsMb = proc.WorkingSet64 / 1024 / 1024;
    var cpu = proc.TotalProcessorTime.TotalSeconds;
    var memClass = memMb > 300 ? "danger" : memMb > 150 ? "warning" : "ok";
    var wsClass = wsMb > 500 ? "danger" : wsMb > 250 ? "warning" : "ok";

    var html = $@"<!DOCTYPE html>
<html lang=""en"">
<head><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width,initial-scale=1.0"">
<title>NlkFtpReports – Diagnostics</title>
<style>
  *{{box-sizing:border-box;margin:0;padding:0}}
  body{{font-family:'Segoe UI',system-ui,sans-serif;background:#f5f5f8;color:#1a1a22;padding:24px;max-width:720px;margin:0 auto}}
  h1{{font-size:1.2rem;font-weight:700;margin-bottom:4px}}
  .sub{{font-size:0.75rem;color:#888;margin-bottom:20px}}
  .card{{background:#fff;border:1px solid #ddd;border-radius:8px;padding:16px;margin-bottom:12px}}
  .card h2{{font-size:0.85rem;font-weight:600;margin-bottom:8px;color:#555}}
  .row{{display:flex;justify-content:space-between;padding:4px 0;font-size:0.8rem;border-bottom:1px solid #f0f0f3}}
  .row:last-child{{border-bottom:none}}
  .label{{color:#888}}
  .value{{font-weight:600}}
  .ok{{color:#3d7a30}}
  .warning{{color:#c08030}}
  .danger{{color:#c03040}}
  .bar{{height:6px;border-radius:3px;background:#eaeaef;margin-top:4px;overflow:hidden}}
  .bar-fill{{height:100%;border-radius:3px;transition:width 0.5s}}
  .footer{{font-size:0.65rem;color:#aaa;text-align:center;margin-top:24px}}
</style></head>
<body>
<h1>&#x1F4CA; Diagnostics</h1>
<p class=""sub"">NlkFtpReports server status</p>

<div class=""card"">
  <h2>&#x1F9F1; Memory</h2>
  <div class=""row""><span class=""label"">GC Heap</span><span class=""value {memClass}"">{memMb} MB</span></div>
  <div class=""bar""><div class=""bar-fill {memClass}"" style=""width:{Math.Min(100, memMb / 5)}%""></div></div>
  <div class=""row"" style=""margin-top:8px""><span class=""label"">Working Set</span><span class=""value {wsClass}"">{wsMb} MB</span></div>
  <div class=""bar""><div class=""bar-fill {wsClass}"" style=""width:{Math.Min(100, wsMb / 8)}%""></div></div>
</div>

<div class=""card"">
  <h2>&#x2699; Server</h2>
  <div class=""row""><span class=""label"">CPU Time</span><span class=""value"">{cpu:F1}s</span></div>
  <div class=""row""><span class=""label"">Threads</span><span class=""value"">{proc.Threads.Count}</span></div>
  <div class=""row""><span class=""label"">Started</span><span class=""value"">{proc.StartTime:yyyy-MM-dd HH:mm:ss}</span></div>
  <div class=""row""><span class=""label"">Uptime</span><span class=""value"">{(DateTime.Now - proc.StartTime):dd\d\ hh\:mm\:ss}</span></div>
  <div class=""row""><span class=""label"">.NET Version</span><span class=""value"">{Environment.Version}</span></div>
  <div class=""row""><span class=""label"">OS</span><span class=""value"">{Environment.OSVersion}</span></div>
</div>

<div class=""card"">
  <h2>&#x2139; Tips</h2>
  <div style=""font-size:0.75rem;color:#666;line-height:1.6"">
    <p>&#x2022; If <strong>GC Heap</strong> is above 300 MB, too many tabs may be open with large files.</p>
    <p>&#x2022; If <strong>Working Set</strong> is above 500 MB, the server process is using significant RAM.</p>
    <p>&#x2022; Slow requests (>500ms) appear as warnings in the server console with the client IP.</p>
    <p>&#x2022; Refresh this page every few seconds while experiencing lag to spot memory spikes.</p>
  </div>
</div>

<div class=""footer"">NlkFtpReports &mdash; Refresh the page to update stats</div>
</body></html>";

    return Results.Content(html, "text/html");
});

app.Run();

/// <summary>
/// Strongly-typed settings from appsettings.json section "NlkFtpSettings".
/// Centralized here so all services read from one source.
/// </summary>
public class NlkFtpSettings
{
    /// <summary>Path to the folder containing .rar files.</summary>
    public string WatchDirectory { get; set; } = string.Empty;

    /// <summary>Path to UnRAR.exe. Defaults to Program Files\WinRAR\UnRAR.exe.</summary>
    public string UnrarPath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "WinRAR", "UnRAR.exe");

    /// <summary>
    /// Patterns for auto-open tabs. Each entry specifies a Folder (substring match),
    /// optional SubFolder, and Prefixes (filename starts with).
    /// </summary>
    public List<AutoOpenPattern> AutoOpenPatterns { get; set; } = new()
    {
        new() { Folder = "NLK_REPORTS_EMV", SubFolder = "TXT", Prefixes = new[] { "DATR", "DREJ", "DUNR" } },
        new() { Folder = "SALE_POS",         Prefixes = new[] { "DATR_GHL", "DREJ" } },
        new() { Folder = "SALE_DCCCO",       Prefixes = new[] { "DATR_WIZAR", "DTNS_WIZAR" } }
    };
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
