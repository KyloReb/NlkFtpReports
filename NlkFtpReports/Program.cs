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
app.MapGet("/diagnostics", () =>
{
    return Results.Content($@"<!DOCTYPE html>
<html lang=""en"">
<head><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width,initial-scale=1.0"">
<title>NlkFtpReports – Diagnostics</title>
<style>
  *{{box-sizing:border-box;margin:0;padding:0}}
  body{{font-family:'Segoe UI',system-ui,sans-serif;background:#f5f5f8;color:#1a1a22;padding:20px;margin:0}}
  header{{display:flex;align-items:center;gap:12px;margin-bottom:20px}}
  header h1{{font-size:1.1rem;font-weight:700}}
  header .badge{{font-size:0.6rem;padding:2px 8px;border-radius:4px;background:#eaeaef;color:#888;font-weight:600}}
  .grid{{display:grid;grid-template-columns:repeat(3,1fr);gap:12px;margin-bottom:12px}}
  .card{{background:#fff;border:1px solid #ddd;border-radius:8px;padding:14px}}
  .card.full{{grid-column:1/-1}}
  .card h2{{font-size:0.75rem;font-weight:600;margin-bottom:8px;color:#888;text-transform:uppercase;letter-spacing:0.04em}}
  .row{{display:flex;justify-content:space-between;padding:3px 0;font-size:0.78rem;border-bottom:1px solid #f0f0f3}}
  .row:last-child{{border-bottom:none}}
  .label{{color:#888}}
  .value{{font-weight:600;font-variant-numeric:tabular-nums}}
  .ok{{color:#3d7a30}} .warning{{color:#c08030}} .danger{{color:#c03040}}
  .bar{{height:4px;border-radius:2px;background:#eaeaef;margin:4px 0 6px;overflow:hidden}}
  .bar-fill{{height:100%;border-radius:2px;transition:width 0.5s ease}}
  .footer{{font-size:0.6rem;color:#aaa;text-align:center;margin-top:16px;padding-top:12px;border-top:1px solid #eee}}
  .tip{{font-size:0.72rem;color:#666;line-height:1.5;padding:2px 0}}
  .tip::before{{content:""\2022 "";color:#ccc}}
  .live-dot{{display:inline-block;width:6px;height:6px;border-radius:50%;background:#3d7a30;margin-right:6px;animation:pulse 1.5s infinite}}
  @@keyframes pulse{{0%,100%{{opacity:1}}50%{{opacity:0.3}}}}
  @@media(max-width:700px){{.grid{{grid-template-columns:1fr}}}}
</style></head>
<body>
<header>
  <span class=""live-dot""></span>
  <h1>&#x1F4CA; Diagnostics</h1>
  <span class=""badge"">live</span>
  <span style=""font-size:0.65rem;color:#aaa;margin-left:auto"" id=""lastUpdate"">updating...</span>
</header>

<div class=""grid"">
  <div class=""card"">
    <h2>&#x1F9F1; Memory</h2>
    <div class=""row""><span class=""label"">GC Heap</span><span class=""value"" id=""mem"">-</span></div>
    <div class=""bar""><div class=""bar-fill"" id=""memBar"" style=""width:0%""></div></div>
    <div class=""row""><span class=""label"">Working Set</span><span class=""value"" id=""ws"">-</span></div>
    <div class=""bar""><div class=""bar-fill"" id=""wsBar"" style=""width:0%""></div></div>
    <div class=""row""><span class=""label"">GC Collections</span><span class=""value"" id=""gc"">-</span></div>
  </div>

  <div class=""card"">
    <h2>&#x1F504; Circuits</h2>
    <div class=""row""><span class=""label"">Active</span><span class=""value"" id=""circuits"">-</span></div>
    <div class=""row""><span class=""label"">Disconnected</span><span class=""value"" id=""disconn"">-</span></div>
    <div class=""row""><span class=""label"">Archives Loaded</span><span class=""value"" id=""archives"">-</span></div>
    <div class=""row""><span class=""label"">Open Tabs</span><span class=""value"" id=""tabs"">-</span></div>
  </div>

  <div class=""card"">
    <h2>&#x2699; Server</h2>
    <div class=""row""><span class=""label"">CPU Time</span><span class=""value"" id=""cpu"">-</span></div>
    <div class=""row""><span class=""label"">Threads</span><span class=""value"" id=""threads"">-</span></div>
    <div class=""row""><span class=""label"">Uptime</span><span class=""value"" id=""uptime"">-</span></div>
    <div class=""row""><span class=""label"">.NET</span><span class=""value"" id=""dotnet"">-</span></div>
  </div>
</div>

<div class=""grid"">
  <div class=""card full"">
    <h2>&#x2139; Tips</h2>
    <div class=""tip"">GC Heap &gt; 300 MB means too many files open in tabs. Close unused tabs.</div>
    <div class=""tip"">Slow requests (&gt;500ms) appear as warnings in the server console terminal.</div>
    <div class=""tip"">Check this page while experiencing lag — if memory spikes, server is the cause.</div>
  </div>
</div>

<div class=""footer"">NlkFtpReports &mdash; data refreshes every 3 seconds</div>

<script>
async function fetchStats() {{
  try {{
    var r = await fetch('/diagnostics/stats');
    var d = await r.json();

    document.getElementById('lastUpdate').textContent = new Date().toLocaleTimeString();
    document.getElementById('mem').textContent = d.mem + ' MB';
    document.getElementById('mem').className = 'value ' + d.memClass;
    document.getElementById('memBar').style.width = Math.min(100, d.mem / 5) + '%';
    document.getElementById('memBar').className = 'bar-fill ' + d.memClass;

    document.getElementById('ws').textContent = d.ws + ' MB';
    document.getElementById('ws').className = 'value ' + d.wsClass;
    document.getElementById('wsBar').style.width = Math.min(100, d.ws / 8) + '%';
    document.getElementById('wsBar').className = 'bar-fill ' + d.wsClass;

    document.getElementById('gc').textContent = d.gc;
    document.getElementById('circuits').textContent = d.circuits;
    document.getElementById('disconn').textContent = d.disconnected;
    document.getElementById('archives').textContent = d.archives;
    document.getElementById('tabs').textContent = d.tabs;
    document.getElementById('cpu').textContent = d.cpu + 's';
    document.getElementById('threads').textContent = d.threads;
    document.getElementById('uptime').textContent = d.uptime;
    document.getElementById('dotnet').textContent = d.dotnet;
  }} catch(e) {{
    document.getElementById('lastUpdate').textContent = 'error';
  }}
}}
fetchStats();
setInterval(fetchStats, 3000);
</script>
</body></html>", "text/html");
});

app.MapGet("/diagnostics/stats", () =>
{
    var mem = GC.GetTotalMemory(false);
    var proc = System.Diagnostics.Process.GetCurrentProcess();
    var memMb = (int)(mem / 1024 / 1024);
    var wsMb = (int)(proc.WorkingSet64 / 1024 / 1024);

    return Results.Json(new
    {
        mem = memMb,
        memClass = memMb > 300 ? "danger" : memMb > 150 ? "warning" : "ok",
        ws = wsMb,
        wsClass = wsMb > 500 ? "danger" : wsMb > 250 ? "warning" : "ok",
        gc = $"{GC.CollectionCount(0)}(0) {GC.CollectionCount(1)}(1) {GC.CollectionCount(2)}(2)",
        circuits = "-",
        disconnected = "-",
        archives = "-",
        tabs = "-",
        cpu = $"{proc.TotalProcessorTime.TotalSeconds:F1}",
        threads = proc.Threads.Count,
        uptime = $"{(DateTime.Now - proc.StartTime):dd\\d\\ hh\\:mm\\:ss}",
        dotnet = Environment.Version.ToString()
    });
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
