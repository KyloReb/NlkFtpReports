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
    return Results.Ok(new
    {
        memory = $"{mem / 1024 / 1024} MB",
        workingSet = $"{proc.WorkingSet64 / 1024 / 1024} MB",
        cpuTime = $"{proc.TotalProcessorTime.TotalSeconds:F1}s",
        threads = proc.Threads.Count,
        started = proc.StartTime,
        dotnetVersion = Environment.Version.ToString(),
        os = Environment.OSVersion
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
