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
<script>
(function(){
  var t = localStorage.getItem('nlk-theme') || 'light';
  document.documentElement.setAttribute('data-theme', t);
})();
</script>
<style>
  :root{
    --bg-primary:#0b0b12;--bg-secondary:#11111c;--bg-surface:#1a1a2e;--bg-surface-hover:#22223a;
    --border-subtle:rgba(255,255,255,0.06);--border-medium:rgba(255,255,255,0.1);
    --text-primary:#e8e8f0;--text-secondary:#8888a0;--text-muted:#555570;
    --accent:#f0d060;--accent-glow:rgba(240,208,96,0.15);
    --shadow-lg:0 8px 40px rgba(0,0,0,0.5);
    --radius-sm:6px;--radius-md:10px;
  }
  [data-theme=""light""]{
    --bg-primary:#f5f5f8;--bg-secondary:#ffffff;--bg-surface:#eaeaef;--bg-surface-hover:#dddde5;
    --border-subtle:rgba(0,0,0,0.08);--border-medium:rgba(0,0,0,0.12);
    --text-primary:#1a1a22;--text-secondary:#555570;--text-muted:#8888a0;
    --accent:#c8962e;--accent-glow:rgba(200,150,46,0.12);
    --shadow-lg:0 8px 40px rgba(0,0,0,0.12);
  }
  *{box-sizing:border-box;margin:0;padding:0}
  body{font-family:'Segoe UI',system-ui,sans-serif;background:var(--bg-primary);color:var(--text-primary);margin:0;min-height:100vh}
  .app-header{display:flex;align-items:center;gap:10px;padding:0 16px;height:48px;background:var(--bg-secondary);border-bottom:1px solid var(--border-subtle);user-select:none}
  .header-brand{display:flex;align-items:center;gap:10px}
  .brand-title{font-weight:700;font-size:0.9rem;background:linear-gradient(135deg,var(--accent),#d4a843);-webkit-background-clip:text;-webkit-text-fill-color:transparent;background-clip:text}
  .header-badge{padding:2px 8px;border-radius:4px;font-size:0.55rem;font-weight:600;text-transform:uppercase;background:var(--accent-glow);color:var(--accent);border:1px solid rgba(240,208,96,0.25)}
  .header-subtitle{font-size:0.65rem;font-weight:500;color:var(--text-muted);margin-left:auto}
  .nav-link{font-size:0.7rem;padding:4px 10px;border-radius:var(--radius-sm);text-decoration:none;background:var(--bg-surface);color:var(--text-secondary);font-weight:600;transition:background 0.15s;border:1px solid var(--border-medium)}
  .nav-link:hover{background:var(--bg-surface-hover);color:var(--accent);border-color:var(--accent)}
  .body-wrap{padding:20px;max-width:960px;margin:0 auto}
  .grid{display:grid;grid-template-columns:repeat(3,1fr);gap:12px;margin-bottom:12px}
  .card{background:var(--bg-surface);border:1px solid var(--border-subtle);border-radius:var(--radius-md);padding:14px}
  .card.full{grid-column:1/-1}
  .card h2{font-size:0.75rem;font-weight:600;margin-bottom:8px;color:var(--text-muted);text-transform:uppercase;letter-spacing:0.04em}
  .row{display:flex;justify-content:space-between;padding:3px 0;font-size:0.78rem;border-bottom:1px solid var(--border-subtle)}
  .row:last-child{border-bottom:none}
  .label{color:var(--text-muted)}
  .value{font-weight:600;font-variant-numeric:tabular-nums;color:var(--text-primary)}
  .ok{color:#5a9a4a}.warning{color:#e0a040}.danger{color:#e05060}
  .bar{height:4px;border-radius:2px;background:var(--border-medium);margin:4px 0 6px;overflow:hidden}
  .bar-fill{height:100%;border-radius:2px;transition:width 0.5s ease}
  .footer{font-size:0.6rem;color:var(--text-muted);text-align:center;margin-top:16px;padding:12px 20px;border-top:1px solid var(--border-subtle)}
  .tip{font-size:0.72rem;color:var(--text-secondary);line-height:1.5;padding:2px 0}
  .tip::before{content:""\2022 "";color:var(--text-muted)}
  .live-dot{display:inline-block;width:6px;height:6px;border-radius:50%;background:#5a9a4a;margin-right:6px;animation:pulse 1.5s infinite;vertical-align:middle}
  @keyframes pulse{0%,100%{opacity:1}50%{opacity:0.3}}
  @media(max-width:700px){.grid{grid-template-columns:1fr}}
</style></head>
<body>
<div class=""app-header"">
  <div class=""header-brand"">
    <span class=""brand-title"">NLK FTP Reports</span>
    <span class=""header-badge"">RAR Reader</span>
  </div>
  <a href=""/"" class=""nav-link"">&#x2190; Back</a>
  <span class=""header-subtitle"">Diagnostics <span class=""live-dot""></span></span>
  <span style=""font-size:0.6rem;color:var(--text-muted)"" id=""lastUpdate"">updating...</span>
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
