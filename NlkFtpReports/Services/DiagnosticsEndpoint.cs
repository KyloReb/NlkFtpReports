using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using NlkFtpReports.Models;

namespace NlkFtpReports.Services;

public static class DiagnosticsEndpoint
{
    public static void MapDiagnostics(this WebApplication app)
    {
        app.MapGet("/diagnostics", () =>
        {
            return Results.Content(PageHtml, "text/html");
        });

        app.MapGet("/diagnostics/stats", async (
            [FromServices] IEmailSubmissionStore emailStore,
            [FromServices] IOptions<EmailInboxOptions> inbox,
            [FromServices] TicketDb db) =>
        {
            var mem = GC.GetTotalMemory(false);
            var proc = System.Diagnostics.Process.GetCurrentProcess();
            var memMb = (int)(mem / 1024 / 1024);
            var wsMb = (int)(proc.WorkingSet64 / 1024 / 1024);
            var counts = await emailStore.EmailStatusCountsAsync();
            var lastRun = await db.GetLastEmailPollRunAsync();
            var deadLetters = await emailStore.ListEmailDeadLettersAsync(5);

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
                dotnet = Environment.Version.ToString(),
                intakeEnabled = inbox.Value.Enabled,
                lastEmailPollUtc = lastRun?.FinishedUtc,
                lastEmailPollError = lastRun?.ErrorMessage,
                awaitingEmail = counts.GetValueOrDefault("AwaitingReview", 0),
                approvedEmail = counts.GetValueOrDefault("Approved", 0),
                rejectedEmail = counts.GetValueOrDefault("Rejected", 0),
                deadLetterEmail = counts.GetValueOrDefault("DeadLetter", 0),
                deadLetterReasons = deadLetters.Select(d => d.Reason).ToArray()
            });
        });
    }

    private const string PageHtml = @"<!DOCTYPE html>
<html lang=""en"">
<head><meta charset=""utf-8""><meta name=""viewport"" content=""width=device-width,initial-scale=1.0"">
<title>NlkFtpReports – Diagnostics</title>
<script>
(function(){var t=localStorage.getItem('nlk-theme')||'light';document.documentElement.setAttribute('data-theme',t)})();
</script>
<style>
  :root{--bg-primary:#0b0b12;--bg-secondary:#11111c;--bg-surface:#1a1a2e;--border-subtle:rgba(255,255,255,0.06);--text-primary:#e8e8f0;--text-secondary:#8888a0;--text-muted:#555570;--accent:#f0d060;--accent-glow:rgba(240,208,96,0.15);--radius-sm:6px;--radius-md:10px}
  [data-theme=""light""]{--bg-primary:#f5f5f8;--bg-secondary:#fff;--bg-surface:#eaeaef;--border-subtle:rgba(0,0,0,0.08);--text-primary:#1a1a22;--text-secondary:#555570;--text-muted:#8888a0;--accent:#c8962e;--accent-glow:rgba(200,150,46,0.12)}
  *{box-sizing:border-box;margin:0;padding:0}
  body{font-family:'Segoe UI',system-ui,sans-serif;background:var(--bg-primary);color:var(--text-primary);margin:0}
  .hdr{display:flex;align-items:center;gap:10px;padding:0 16px;height:48px;background:var(--bg-secondary);border-bottom:1px solid var(--border-subtle)}
  .bt{font-size:0.7rem;padding:4px 10px;border-radius:var(--radius-sm);text-decoration:none;background:var(--bg-surface);color:var(--text-secondary);font-weight:600;border:1px solid var(--border-subtle)}
  .bt:hover{color:var(--accent)}
  .hdr .sub{font-size:0.65rem;color:var(--text-muted);margin-left:auto}
  .wrap{padding:16px;max-width:960px;margin:0 auto}
  .grid{display:grid;grid-template-columns:repeat(3,1fr);gap:10px;margin-bottom:10px}
  .card{background:var(--bg-surface);border:1px solid var(--border-subtle);border-radius:var(--radius-md);padding:12px}
  .card h2{font-size:0.7rem;font-weight:600;margin-bottom:6px;color:var(--text-muted);text-transform:uppercase;letter-spacing:0.04em}
  .card .r{display:flex;justify-content:space-between;padding:2px 0;font-size:0.75rem;border-bottom:1px solid var(--border-subtle)}
  .card .r:last-child{border-bottom:none}
  .l{color:var(--text-muted)}.v{font-weight:600;font-variant-numeric:tabular-nums}
  .ok{color:#5a9a4a}.warn{color:#e0a040}.bad{color:#e05060}
  .bar{height:3px;border-radius:2px;background:var(--border-subtle);margin:2px 0 4px;overflow:hidden}
  .bar-fill{height:100%;border-radius:2px;transition:width 0.8s ease}
  .ft{font-size:0.6rem;color:var(--text-muted);text-align:center;padding:12px;border-top:1px solid var(--border-subtle)}
  .dot{display:inline-block;width:6px;height:6px;border-radius:50%;background:#5a9a4a;animation:pulse 1.5s infinite;vertical-align:middle}
  @keyframes pulse{0%,100%{opacity:1}50%{opacity:0.3}}
  @media(max-width:700px){.grid{grid-template-columns:1fr}}
</style></head>
<body>
<div class=""hdr"">
  <span style=""font-weight:700;font-size:0.85rem;background:linear-gradient(135deg,var(--accent),#d4a843);-webkit-background-clip:text;-webkit-text-fill-color:transparent;background-clip:text"">NLK FTP Reports</span>
  <a href=""/"" class=""bt"">&#x2190; App</a>
  <span class=""sub"">Diagnostics <span class=""dot""></span></span>
  <span style=""font-size:0.55rem;color:var(--text-muted)"" id=""upd"">...</span>
</div>
<div class=""wrap"">
<div class=""grid"">
  <div class=""card"">
    <h2>Memory</h2>
    <div class=""r""><span class=""l"">GC Heap</span><span class=""v"" id=""v_mem"">-</span></div>
    <div class=""bar""><div class=""bar-fill"" id=""b_mem"" style=""width:0%""></div></div>
    <div class=""r""><span class=""l"">Working Set</span><span class=""v"" id=""v_ws"">-</span></div>
    <div class=""bar""><div class=""bar-fill"" id=""b_ws"" style=""width:0%""></div></div>
  </div>
  <div class=""card"">
    <h2>CPU</h2>
    <div class=""r""><span class=""l"">Total Time</span><span class=""v"" id=""v_cpu"">-</span></div>
    <div class=""r""><span class=""l"">Process Threads</span><span class=""v"" id=""v_thr"">-</span></div>
    <div class=""r""><span class=""l"">GC Collections</span><span class=""v"" id=""v_gc"">-</span></div>
  </div>
  <div class=""card"">
    <h2>Server</h2>
    <div class=""r""><span class=""l"">Uptime</span><span class=""v"" id=""v_up"">-</span></div>
    <div class=""r""><span class=""l"">.NET Version</span><span class=""v"" id=""v_net"">-</span></div>
    <div class=""r""><span class=""l"">Requests/min</span><span class=""v"" id=""v_req"">-</span></div>
  </div>
</div>
</div>
<div class=""ft"">NlkFtpReports — data refreshes every 3s</div>
<script>
var reqs=0, reqMin=0; setInterval(function(){reqMin=reqs;reqs=0},60000);
(async function(){try{var r=await fetch('/diagnostics/stats');var d=await r.json();window._diagData=d}catch(e){}})();
document.addEventListener('fet',function(){var d=window._diagData;if(!d)return;
  document.getElementById('upd').textContent=new Date().toLocaleTimeString();
  document.getElementById('v_mem').textContent=d.mem+' MB';document.getElementById('v_mem').className='v '+d.memClass;
  document.getElementById('b_mem').style.width=(d.mem/4)+'%';document.getElementById('b_mem').className='bar-fill '+d.memClass;
  document.getElementById('v_ws').textContent=d.ws+' MB';document.getElementById('v_ws').className='v '+d.wsClass;
  document.getElementById('b_ws').style.width=(d.ws/6)+'%';document.getElementById('b_ws').className='bar-fill '+d.wsClass;
  document.getElementById('v_cpu').textContent=d.cpu+'s';
  document.getElementById('v_thr').textContent=d.threads;
  document.getElementById('v_gc').textContent=d.gc;
  document.getElementById('v_up').textContent=d.uptime;
  document.getElementById('v_net').textContent=d.dotnet;
  document.getElementById('v_req').textContent=reqMin+'/min';
});
setInterval(async function(){
  reqs++;
  try{var r=await fetch('/diagnostics/stats');window._diagData=await r.json();document.dispatchEvent(new Event('fet'))}
  catch(e){document.getElementById('upd').textContent='err'}
},3000);
</script>
</body></html>";
}
