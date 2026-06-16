namespace NlkFtpReports.Services;

public static class DiagnosticsEndpoint
{
    public static void MapDiagnostics(this WebApplication app)
    {
        app.MapGet("/diagnostics", () =>
        {
            return Results.Content(PageHtml, "text/html");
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
    }

    private const string PageHtml = @"<!DOCTYPE html>
<html lang=""en"">
<head><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width,initial-scale=1.0"">
<title>NlkFtpReports – Diagnostics</title>
<style>
  *{box-sizing:border-box;margin:0;padding:0}
  body{font-family:'Segoe UI',system-ui,sans-serif;background:#f5f5f8;color:#1a1a22;margin:0;min-height:100vh}
  .app-header{display:flex;align-items:center;gap:10px;padding:0 20px;height:48px;background:#fff;border-bottom:1px solid #e0e0e4;user-select:none}
  .header-brand{display:flex;align-items:center;gap:10px}
  .brand-title{font-weight:700;font-size:0.9rem;background:linear-gradient(135deg,#c8962e,#a07820);-webkit-background-clip:text;-webkit-text-fill-color:transparent;background-clip:text}
  .header-badge{padding:2px 8px;border-radius:4px;font-size:0.55rem;font-weight:600;background:rgba(200,150,46,0.12);color:#c8962e;border:1px solid rgba(200,150,46,0.25)}
  .header-subtitle{font-size:0.65rem;font-weight:500;color:#888;margin-left:auto}
  .diag-link{font-size:0.75rem;padding:4px 10px;border-radius:6px;text-decoration:none;background:rgba(200,150,46,0.12);color:#c8962e;font-weight:600;margin:0 8px;transition:background 0.15s}
  .diag-link:hover{background:rgba(200,150,46,0.25)}
  .body-wrap{padding:20px;max-width:960px;margin:0 auto}
  .grid{display:grid;grid-template-columns:repeat(3,1fr);gap:12px;margin-bottom:12px}
  .card{background:#fff;border:1px solid #ddd;border-radius:8px;padding:14px}
  .card.full{grid-column:1/-1}
  .card h2{font-size:0.75rem;font-weight:600;margin-bottom:8px;color:#888;text-transform:uppercase;letter-spacing:0.04em}
  .row{display:flex;justify-content:space-between;padding:3px 0;font-size:0.78rem;border-bottom:1px solid #f0f0f3}
  .row:last-child{border-bottom:none}
  .label{color:#888}
  .value{font-weight:600;font-variant-numeric:tabular-nums}
  .ok{color:#3d7a30} .warning{color:#c08030} .danger{color:#c03040}
  .bar{height:4px;border-radius:2px;background:#eaeaef;margin:4px 0 6px;overflow:hidden}
  .bar-fill{height:100%;border-radius:2px;transition:width 0.5s ease}
  .footer{font-size:0.6rem;color:#aaa;text-align:center;margin-top:16px;padding-top:12px;border-top:1px solid #eee}
  .tip{font-size:0.72rem;color:#666;line-height:1.5;padding:2px 0}
  .tip::before{content:""\2022 "";color:#ccc}
  .live-dot{display:inline-block;width:6px;height:6px;border-radius:50%;background:#3d7a30;margin-right:6px;animation:pulse 1.5s infinite}
  @keyframes pulse{0%,100%{opacity:1}50%{opacity:0.3}}
  @media(max-width:700px){.grid{grid-template-columns:1fr}}
</style></head>
<body>
<div class=""app-header"">
  <div class=""header-brand"">
    <span class=""brand-title"">NLK FTP Reports</span>
    <span class=""header-badge"">RAR Reader</span>
  </div>
  <a href=""/"" class=""diag-link"">&#x2190; App</a>
  <span class=""header-subtitle"">Diagnostics <span class=""live-dot""></span></span>
  <span style=""font-size:0.6rem;color:#aaa"" id=""lastUpdate"">updating...</span>
</div>
<div class=""body-wrap"">
<div class=""grid"">
  <div class=""card"">
    <h2>🧱 Memory</h2>
    <div class=""row""><span class=""label"">GC Heap</span><span class=""value"" id=""mem"">-</span></div>
    <div class=""bar""><div class=""bar-fill"" id=""memBar"" style=""width:0%""></div></div>
    <div class=""row""><span class=""label"">Working Set</span><span class=""value"" id=""ws"">-</span></div>
    <div class=""bar""><div class=""bar-fill"" id=""wsBar"" style=""width:0%""></div></div>
    <div class=""row""><span class=""label"">GC Collections</span><span class=""value"" id=""gc"">-</span></div>
  </div>
  <div class=""card"">
    <h2>🔄 Circuits</h2>
    <div class=""row""><span class=""label"">Active</span><span class=""value"" id=""circuits"">-</span></div>
    <div class=""row""><span class=""label"">Disconnected</span><span class=""value"" id=""disconn"">-</span></div>
    <div class=""row""><span class=""label"">Archives Loaded</span><span class=""value"" id=""archives"">-</span></div>
    <div class=""row""><span class=""label"">Open Tabs</span><span class=""value"" id=""tabs"">-</span></div>
  </div>
  <div class=""card"">
    <h2>⚙ Server</h2>
    <div class=""row""><span class=""label"">CPU Time</span><span class=""value"" id=""cpu"">-</span></div>
    <div class=""row""><span class=""label"">Threads</span><span class=""value"" id=""threads"">-</span></div>
    <div class=""row""><span class=""label"">Uptime</span><span class=""value"" id=""uptime"">-</span></div>
    <div class=""row""><span class=""label"">.NET</span><span class=""value"" id=""dotnet"">-</span></div>
  </div>
</div>
<div class=""grid"">
  <div class=""card full"">
    <h2>💡 Tips</h2>
    <div class=""tip"">GC Heap &gt; 300 MB means too many files open in tabs. Close unused tabs.</div>
    <div class=""tip"">Slow requests (&gt;500ms) appear as warnings in the server console terminal.</div>
    <div class=""tip"">Check this page while experiencing lag — if memory spikes, server is the cause.</div>
  </div>
</div>
</div>
<div class=""footer"">NlkFtpReports — data refreshes every 3 seconds</div>
<script>
async function fetchStats() {
  try {
    var r = await fetch('/diagnostics/stats');
    var d = await r.json();
    document.getElementById('lastUpdate').textContent = new Date().toLocaleTimeString();
    for (var id of ['mem','ws','gc','circuits','disconn','archives','tabs','cpu','threads','uptime','dotnet'])
      if (d[id]) document.getElementById(id).textContent = d[id];
    document.getElementById('mem').className = 'value ' + d.memClass;
    document.getElementById('memBar').style.width = Math.min(100, d.mem / 5) + '%';
    document.getElementById('memBar').className = 'bar-fill ' + d.memClass;
    document.getElementById('ws').className = 'value ' + d.wsClass;
    document.getElementById('wsBar').style.width = Math.min(100, d.ws / 8) + '%';
    document.getElementById('wsBar').className = 'bar-fill ' + d.wsClass;
  } catch(e) { document.getElementById('lastUpdate').textContent = 'error'; }
}
fetchStats();
setInterval(fetchStats, 3000);
</script>
</body></html>";
}
