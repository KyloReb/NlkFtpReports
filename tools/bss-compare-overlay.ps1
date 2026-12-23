<#
.SYNOPSIS
    Always-on-top desktop overlay showing the BSS Dispute Inquiry lookup values
    for the ticket currently selected in NlkFtpReports, classifying disputes
    (Payable / Successful) and saving Payable screenshots to POSDWD.

.USAGE
    powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\bss-compare-overlay.ps1
    powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\bss-compare-overlay.ps1 -Url http://192.168.1.10:5080/api/bss-compare -AgentPort 5081

    NLK_BSS_COMPARE_URL and NLK_BSS_OVERLAY_AGENT_PORT override the defaults.
    The X button hides the overlay to the system tray; tray menu has Show / Hide / Exit.
    A loopback-only agent on 127.0.0.1:<AgentPort> serves GET /show so the
    "Show overlay" button on /tickets can restore the window.

    Hotkeys: Ctrl+Alt+D/C/A/T copy Date/Card/Account/Trace;
             Ctrl+Alt+Left/Right step Prev/Next;
             Ctrl+Alt+S select a screen region to capture (Payable or Reversal);
             Ctrl+Alt+P toggle the processed flag for the current ticket.
#>
param(
    [string]$Url = $env:NLK_BSS_COMPARE_URL,
    [int]$AgentPort = 0
)

if ($AgentPort -eq 0) {
    if (-not [string]::IsNullOrWhiteSpace($env:NLK_BSS_OVERLAY_AGENT_PORT)) {
        $AgentPort = [int]$env:NLK_BSS_OVERLAY_AGENT_PORT
    } else {
        $AgentPort = 5081
    }
}

if ([string]::IsNullOrWhiteSpace($Url)) {
    $Url = 'http://127.0.0.1:5080/api/bss-compare'
}
if ($Url -notmatch 'format=text') {
    $sep = if ($Url.Contains('?')) { '&' } else { '?' }
    $Url = $Url + $sep + 'format=text'
}

# Hide only the PowerShell console; the WinForms overlay stays visible.
if (-not ('BssConsoleHider' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class BssConsoleHider {
    [DllImport("kernel32.dll")] public static extern IntPtr GetConsoleWindow();
    [DllImport("user32.dll")] public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);
}
'@
}
[void][BssConsoleHider]::ShowWindow([BssConsoleHider]::GetConsoleWindow(), 0)

if (-not ('BssCompareOverlay.Runner' -as [type])) {
    Add-Type -ReferencedAssemblies 'System.Windows.Forms', 'System.Drawing' -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace BssCompareOverlay
{
    public static class Runner
    {
        public static void Run(string url, int agentPort)
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new OverlayApp(url, agentPort));
        }
    }

    internal sealed class OverlayApp : ApplicationContext
    {
        private readonly OverlayForm _form;
        private readonly NotifyIcon _tray;
        private readonly TcpListener _agent;
        private volatile bool _exiting;

        public OverlayApp(string url, int agentPort)
        {
            _form = new OverlayForm(url);
            _form.FormClosing += OnFormClosing;

            _tray = new NotifyIcon {
                Icon = SystemIcons.Application,
                Text = "BSS Compare overlay",
                Visible = true
            };
            var menu = new ContextMenu();
            menu.MenuItems.Add("Show overlay", (s, e) => ShowForm());
            menu.MenuItems.Add("Hide to tray", (s, e) => _form.Hide());
            menu.MenuItems.Add("-");
            menu.MenuItems.Add("Exit", (s, e) => ExitApp());
            _tray.ContextMenu = menu;
            _tray.DoubleClick += (s, e) => ShowForm();

            _agent = new TcpListener(IPAddress.Loopback, agentPort);
            try { _agent.Start(); } catch { /* port busy; tray menu still works */ }
            var agentThread = new Thread(AgentLoop);
            agentThread.IsBackground = true;
            agentThread.Start();

            _form.Show();
        }

        private void AgentLoop()
        {
            while (!_exiting)
            {
                TcpClient client;
                try { client = _agent.AcceptTcpClient(); }
                catch { break; }
                try
                {
                    client.ReceiveTimeout = 500;
                    var stream = client.GetStream();
                    var buf = new byte[512];
                    var n = stream.Read(buf, 0, buf.Length);
                    var req = Encoding.ASCII.GetString(buf, 0, n > 0 ? n : 0);
                    if (!req.StartsWith("OPTIONS"))
                    {
                        if (req.StartsWith("GET /hide"))
                            SafeUi(() => _form.Hide());
                        else if (req.StartsWith("GET /show") || req.StartsWith("GET /"))
                            SafeUi(() => ShowForm());
                    }

                    var body = "OK";
                    var resp = "HTTP/1.1 200 OK\r\nContent-Type: text/plain\r\n" +
                               "Access-Control-Allow-Origin: *\r\n" +
                               "Access-Control-Allow-Methods: GET, OPTIONS\r\n" +
                               "Access-Control-Allow-Headers: *\r\n" +
                               "Access-Control-Allow-Private-Network: true\r\n" +
                               "Content-Length: " + body.Length +
                               "\r\nConnection: close\r\n\r\n" + body;
                    var bytes = Encoding.ASCII.GetBytes(resp);
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush();
                    try { client.Client.Shutdown(SocketShutdown.Send); } catch { }
                    Thread.Sleep(30);
                }
                catch { }
                finally { try { client.Close(); } catch { } }
            }
        }

        private void SafeUi(Action action)
        {
            try { if (!_exiting && _form.IsHandleCreated) _form.BeginInvoke(action); }
            catch { /* form closing */ }
        }

        private void ShowForm()
        {
            if (_exiting) return;
            _form.Show();
            _form.TopMost = true;
            _form.WindowState = FormWindowState.Normal;
            _form.BringToFront();
            _form.Activate();
        }

        private void OnFormClosing(object sender, FormClosingEventArgs e)
        {
            if (!_exiting)
            {
                e.Cancel = true;
                _form.Hide();
            }
        }

        private void ExitApp()
        {
            _exiting = true;
            try { _agent.Stop(); } catch { }
            _tray.Visible = false;
            _tray.Dispose();
            try { _form.Dispose(); } catch { }
            ExitThread();
        }
    }

    internal sealed class ClientPrompt : Form
    {
        private readonly TextBox _box = new TextBox();
        public string ClientName { get { return _box.Text.Trim(); } }

        public ClientPrompt()
        {
            Text = "Subscriber / client name";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MinimizeBox = false;
            MaximizeBox = false;
            ClientSize = new Size(340, 108);
            BackColor = Color.FromArgb(11, 11, 18);
            ForeColor = Color.FromArgb(232, 232, 240);

            var lab = new Label {
                Location = new Point(14, 14), Size = new Size(312, 18),
                Text = "Subscriber or client name (e.g. DCCCO):"
            };
            _box.Location = new Point(14, 38);
            _box.Size = new Size(312, 22);
            var ok = new Button {
                Location = new Point(188, 70), Size = new Size(68, 26),
                DialogResult = DialogResult.OK, Text = "OK"
            };
            var cancel = new Button {
                Location = new Point(262, 70), Size = new Size(64, 26),
                DialogResult = DialogResult.Cancel, Text = "Cancel"
            };
            AcceptButton = ok;
            CancelButton = cancel;
            Controls.Add(lab); Controls.Add(_box); Controls.Add(ok); Controls.Add(cancel);
        }
    }

    internal sealed class RegionSelectForm : Form
    {
        private Point _start;
        private Point _end;
        private bool _dragging;
        public Rectangle Selection { get; private set; }

        public RegionSelectForm()
        {
            var bounds = Screen.PrimaryScreen.Bounds;
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Location = bounds.Location;
            Size = bounds.Size;
            TopMost = true;
            ShowInTaskbar = false;
            KeyPreview = true;
            Cursor = Cursors.Cross;
            DoubleBuffered = true;
            BackColor = Color.Fuchsia;
            TransparencyKey = Color.Fuchsia;

            var hint = new Label {
                Location = new Point(bounds.Left + 20, bounds.Top + 16),
                Size = new Size(360, 20),
                BackColor = Color.Fuchsia,
                ForeColor = Color.FromArgb(240, 208, 96),
                Font = new Font("Segoe UI", 9F, FontStyle.Bold),
                Text = "Drag to select the BSS area  -  Esc to cancel"
            };
            Controls.Add(hint);

            MouseDown += (s, e) => {
                if (e.Button != MouseButtons.Left) return;
                _start = e.Location;
                _end = e.Location;
                _dragging = true;
                Invalidate();
            };
            MouseMove += (s, e) => {
                if (!_dragging) return;
                _end = e.Location;
                Invalidate();
            };
            MouseUp += (s, e) => {
                if (!_dragging) return;
                _dragging = false;
                var rect = DragRect();
                if (rect.Width >= 10 && rect.Height >= 10)
                {
                    Selection = rect;
                    DialogResult = DialogResult.OK;
                }
                else
                {
                    DialogResult = DialogResult.Cancel;
                }
                Close();
            };
            KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Escape) { DialogResult = DialogResult.Cancel; Close(); }
            };
            Paint += (s, e) => {
                // Leave the form fully transparent until dragging, so the BSS page is visible.
                if (!_dragging) return;
                var rect = DragRect();
                using (var dim = new SolidBrush(Color.FromArgb(40, 40, 48)))
                {
                    e.Graphics.FillRectangle(dim, 0, 0, Width, rect.Top);
                    e.Graphics.FillRectangle(dim, 0, rect.Bottom, Width, Height - rect.Bottom);
                    e.Graphics.FillRectangle(dim, 0, rect.Top, rect.Left, rect.Height);
                    e.Graphics.FillRectangle(dim, rect.Right, rect.Top, Width - rect.Right, rect.Height);
                }
                using (var pen = new Pen(Color.FromArgb(240, 208, 96), 2))
                    e.Graphics.DrawRectangle(pen, rect);
            };
        }

        private Rectangle DragRect()
        {
            return new Rectangle(
                Math.Min(_start.X, _end.X), Math.Min(_start.Y, _end.Y),
                Math.Abs(_end.X - _start.X), Math.Abs(_end.Y - _start.Y));
        }
    }

    internal sealed class OverlayForm : Form
    {
        private const string ScreenshotDir = @"C:\Users\Administrator\Desktop\POSDWD";
        private readonly string _url;
        private readonly string _baseUrl;
        private readonly TextBox[] _values = new TextBox[5];
        private readonly Button[] _buttons = new Button[5];
        private readonly string[] _data = new string[5];
        private readonly Label _head, _conn, _status;
        private readonly TextBox _bssAmount, _bssTrace;
        private readonly Button _processedBtn;
        private readonly Button _showNotFoundBtn;
        private System.Threading.Timer _poll;
        private string _last = "";
        private string _remarks = "";
        private bool _processed;
        private bool _showNotFound;
        private bool _reversal;
        private bool _fieldsDirty;
        private bool _applying;
        private long _ticketId;
        private int _copied = -1;

        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        private const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002;
        private const int WM_HOTKEY = 0x0312;

        public OverlayForm(string url)
        {
            _url = url;
            _baseUrl = url.Split('?')[0];
            Text = "BSS Compare";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            TopMost = true;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(Math.Max(area.Left, area.Right - 390), area.Top + 36);
            ClientSize = new Size(370, 340);
            BackColor = Color.FromArgb(11, 11, 18);
            ForeColor = Color.FromArgb(232, 232, 240);
            Font = new Font("Consolas", 9.5F);

            _head = new Label {
                Location = new Point(12, 10), Size = new Size(346, 22),
                ForeColor = Color.FromArgb(240, 208, 96),
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                Text = "BSS Compare"
            };
            Controls.Add(_head);

            _conn = new Label {
                Location = new Point(12, 32), Size = new Size(346, 16),
                ForeColor = Color.FromArgb(148, 148, 174),
                Font = new Font("Segoe UI", 8F),
                Text = "Connecting..."
            };
            Controls.Add(_conn);

            string[] labels = { "Date (From/To)", "Card", "Account", "Trace", "Amount" };
            for (int i = 0; i < 5; i++)
            {
                int y = 50 + i * 34;
                var lab = new Label {
                    Location = new Point(12, y + 4), Size = new Size(96, 18),
                    ForeColor = Color.FromArgb(148, 148, 174),
                    Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                    Text = labels[i]
                };
                var val = new TextBox {
                    Location = new Point(112, y), Size = new Size(190, 22),
                    BackColor = Color.FromArgb(26, 26, 46),
                    ForeColor = Color.FromArgb(232, 232, 240),
                    BorderStyle = BorderStyle.FixedSingle,
                    Font = new Font("Consolas", 9F),
                    ReadOnly = i == 4
                };
                var btn = new Button {
                    Location = new Point(306, y), Size = new Size(52, 22),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.FromArgb(26, 26, 46),
                    ForeColor = Color.FromArgb(240, 208, 96),
                    Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                    Text = "Copy"
                };
                int idx = i;
                val.TextChanged += (s, e) => {
                    if (_applying) return;
                    _fieldsDirty = true;
                    _data[idx] = _values[idx].Text.Trim();
                };
                btn.Click += (s, e) => CopyField(idx);
                _values[i] = val;
                _buttons[i] = btn;
                Controls.Add(lab); Controls.Add(val); Controls.Add(btn);
            }

            var prev = MakeButton("< Prev", 12, 212, 64, 22);
            prev.Click += (s, e) => Step(-1);
            _showNotFoundBtn = MakeButton("Show not found", 82, 212, 206, 22);
            _showNotFoundBtn.Click += (s, e) => ToggleShowNotFound(!_showNotFound);
            var next = MakeButton("Next >", 294, 212, 64, 22);
            next.Click += (s, e) => Step(1);
            Controls.Add(prev); Controls.Add(_showNotFoundBtn); Controls.Add(next);

            var amountLab = new Label {
                Location = new Point(12, 244), Size = new Size(76, 16),
                ForeColor = Color.FromArgb(148, 148, 174),
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                Text = "BSS Amount"
            };
            _bssAmount = new TextBox {
                Location = new Point(90, 240), Size = new Size(96, 20),
                BackColor = Color.FromArgb(26, 26, 46),
                ForeColor = Color.FromArgb(232, 232, 240),
                Font = new Font("Consolas", 9F)
            };
            var traceLab = new Label {
                Location = new Point(194, 244), Size = new Size(42, 16),
                ForeColor = Color.FromArgb(148, 148, 174),
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                Text = "Trace"
            };
            _bssTrace = new TextBox {
                Location = new Point(238, 240), Size = new Size(120, 20),
                BackColor = Color.FromArgb(26, 26, 46),
                ForeColor = Color.FromArgb(232, 232, 240),
                Font = new Font("Consolas", 9F)
            };
            Controls.Add(amountLab); Controls.Add(_bssAmount);
            Controls.Add(traceLab); Controls.Add(_bssTrace);

            var payable = MakeButton("Payable", 12, 266, 72, 24);
            payable.Click += (s, e) => Classify("Payable");
            var successful = MakeButton("Successful", 90, 266, 78, 24);
            successful.Click += (s, e) => Classify("Successful");
            var shot = MakeButton("Screenshot", 174, 266, 80, 24);
            shot.Click += (s, e) => CaptureScreenshot();
            _processedBtn = MakeButton("Mark processed", 260, 266, 98, 24);
            _processedBtn.Click += (s, e) => ToggleProcessed();
            Controls.Add(payable); Controls.Add(successful); Controls.Add(shot);
            Controls.Add(_processedBtn);

            _status = new Label {
                Location = new Point(12, 296), Size = new Size(346, 16),
                ForeColor = Color.FromArgb(240, 208, 96),
                Font = new Font("Segoe UI", 8F),
                Text = "Remarks: -"
            };
            Controls.Add(_status);

            var hint = new Label {
                Location = new Point(12, 314), Size = new Size(346, 18),
                ForeColor = Color.FromArgb(148, 148, 174),
                Font = new Font("Segoe UI", 8F),
                Text = "Ctrl+Alt+D/C/A/T copy  -  L/R step  -  S select & save shot"
            };
            Controls.Add(hint);

            FormClosed += (s, e) =>
            {
                if (_poll != null) _poll.Dispose();
                for (int id = 1; id <= 8; id++) UnregisterHotKey(Handle, id);
            };
            HandleCreated += (s, e) =>
            {
                RegisterHotKey(Handle, 1, MOD_CONTROL | MOD_ALT, 0x44); // D
                RegisterHotKey(Handle, 2, MOD_CONTROL | MOD_ALT, 0x43); // C
                RegisterHotKey(Handle, 3, MOD_CONTROL | MOD_ALT, 0x41); // A
                RegisterHotKey(Handle, 4, MOD_CONTROL | MOD_ALT, 0x54); // T
                RegisterHotKey(Handle, 5, MOD_CONTROL | MOD_ALT, 0x25); // Left
                RegisterHotKey(Handle, 6, MOD_CONTROL | MOD_ALT, 0x27); // Right
                RegisterHotKey(Handle, 7, MOD_CONTROL | MOD_ALT, 0x53); // S
                RegisterHotKey(Handle, 8, MOD_CONTROL | MOD_ALT, 0x50); // P
                _poll = new System.Threading.Timer(_ => Poll(), null, 0, 1000);
            };
        }

        private static Button MakeButton(string text, int x, int y, int w, int h)
        {
            return new Button {
                Location = new Point(x, y), Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(26, 26, 46),
                ForeColor = Color.FromArgb(240, 208, 96),
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                Text = text
            };
        }

        private void Ui(Action action)
        {
            try { if (!IsDisposed && IsHandleCreated) BeginInvoke(action); }
            catch { /* form closing */ }
        }

        private string Fetch(string url)
        {
            var req = (HttpWebRequest)WebRequest.Create(url);
            req.Timeout = 900;
            req.ReadWriteTimeout = 900;
            req.UserAgent = "NlkBssCompareOverlay/1.0";
            using (var resp = (HttpWebResponse)req.GetResponse())
            using (var reader = new StreamReader(resp.GetResponseStream()))
                return reader.ReadToEnd();
        }

        private void Poll()
        {
            try
            {
                var text = Fetch(_url);
                if (text == _last) return;
                _last = text;
                Ui(() => Apply(text));
            }
            catch
            {
                Ui(() => {
                    _conn.Text = "Disconnected - retrying...";
                    _conn.ForeColor = Color.FromArgb(224, 80, 96);
                });
            }
        }

        public void Step(int delta)
        {
            var url = _url + (_url.Contains("?") ? "&" : "?") + "step=" + delta;
            try
            {
                var text = Fetch(url);
                _last = text;
                Ui(() => Apply(text));
            }
            catch
            {
                Ui(() => {
                    _conn.Text = "Disconnected - retrying...";
                    _conn.ForeColor = Color.FromArgb(224, 80, 96);
                });
            }
        }

        private void Apply(string text)
        {
            var lines = text.Replace("\r", "").Split('\n');
            if (lines.Length >= 5)
            {
                var meta = lines[0].Split('|');
                long incomingId;
                long.TryParse(meta[0], out incomingId);
                bool ticketChanged = incomingId != _ticketId;
                _ticketId = incomingId;
                if (meta.Length >= 7)
                {
                    _remarks = meta[6];
                    _status.Text = "Remarks: " + (string.IsNullOrEmpty(_remarks) ? "-" : _remarks);
                }
                if (meta.Length >= 8) _processed = meta[7] == "1";
                _processedBtn.Text = _processed ? "Processed OK" : "Mark processed";
                if (meta.Length >= 9)
                {
                    _showNotFound = meta[8] == "1";
                    _showNotFoundBtn.Text = _showNotFound ? "Show not found (on)" : "Show not found";
                    _showNotFoundBtn.ForeColor = Color.FromArgb(
                        _showNotFound ? 110 : 240, _showNotFound ? 200 : 208, _showNotFound ? 110 : 96);
                }
                if (meta.Length >= 10) _reversal = meta[9] == "1";
                int pos = 0, total = 0;
                if (meta.Length >= 6)
                {
                    int.TryParse(meta[4], out pos);
                    int.TryParse(meta[5], out total);
                }
                if (total == 0)
                    _head.Text = "BSS Compare - All processed (0 of 0)";
                else if (meta[0] != "0" && pos > 0)
                    _head.Text = "Ticket #" + meta[1] + " - " + meta[2] + " (" + pos + " of " + total + ")";
                else if (meta[0] != "0")
                    _head.Text = "Ticket #" + meta[1] + " - " + meta[2] + " (processed)";
                else
                    _head.Text = "BSS Compare - no selected ticket";

                if (ticketChanged || !_fieldsDirty)
                {
                    _applying = true;
                    int count = Math.Min(5, lines.Length - 1);
                    for (int i = 0; i < count; i++)
                    {
                        _data[i] = lines[i + 1].Trim();
                        _values[i].Text = _data[i];
                    }
                    _applying = false;
                    _fieldsDirty = false;
                }
            }
            _conn.Text = "Connected - live";
            _conn.ForeColor = Color.FromArgb(90, 154, 74);
        }

        private void Classify(string kind)
        {
            if (_ticketId <= 0) { SetStatus("Select a ticket first."); return; }
            var amountRaw = _bssAmount.Text.Trim();
            string amountJson = "null";
            if (amountRaw.Length > 0)
            {
                decimal parsed;
                if (!decimal.TryParse(amountRaw.Replace(",", ""), NumberStyles.Number,
                        CultureInfo.InvariantCulture, out parsed))
                {
                    SetStatus("Invalid BSS amount.");
                    return;
                }
                amountJson = parsed.ToString(CultureInfo.InvariantCulture);
            }
            var trace = _bssTrace.Text.Trim();
            var traceJson = trace.Length > 0 ? Json(trace) : "null";
            var fieldsJson = "{\"date\":" + Json(_data[0]) + ",\"card\":" + Json(_data[1]) +
                             ",\"account\":" + Json(_data[2]) + ",\"trace\":" + Json(_data[3]) + "}";
            var json = "{\"ticketId\":" + _ticketId + ",\"classification\":" + Json(kind) +
                       ",\"bssAmount\":" + amountJson + ",\"bssTrace\":" + traceJson +
                       ",\"fields\":" + fieldsJson + "}";

            try
            {
                var req = (HttpWebRequest)WebRequest.Create(_baseUrl + "/classify");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = 2000;
                req.ReadWriteTimeout = 2000;
                var bytes = Encoding.UTF8.GetBytes(json);
                req.ContentLength = bytes.Length;
                using (var stream = req.GetRequestStream())
                    stream.Write(bytes, 0, bytes.Length);
                string body;
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                    body = reader.ReadToEnd();

                var match = Regex.Match(body, "\"message\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
                var message = match.Success
                    ? match.Groups[1].Value.Replace("\\\"", "\"").Replace("\\\\", "\\")
                    : body;
                SetStatus(body.Contains("\"ok\":true") ? message : "Rejected: " + message);
                if (body.Contains("\"ok\":true"))
                {
                    _fieldsDirty = false;
                    if (string.Equals(kind, "Payable", StringComparison.OrdinalIgnoreCase))
                        _remarks = "Payable";
                }
                _last = "";
            }
            catch (Exception ex)
            {
                SetStatus("Classification failed: " + ex.Message);
            }
        }

        private static string Json(string text)
        {
            var s = (text ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"")
                .Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");
            return "\"" + s + "\"";
        }

        private void ToggleProcessed()
        {
            if (_ticketId <= 0) { SetStatus("Select a ticket first."); return; }
            var desired = !_processed;
            var json = "{\"ticketId\":" + _ticketId + ",\"processed\":" +
                       (desired ? "true" : "false") + "}";
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(_baseUrl + "/processed");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = 2000;
                req.ReadWriteTimeout = 2000;
                var bytes = Encoding.UTF8.GetBytes(json);
                req.ContentLength = bytes.Length;
                using (var stream = req.GetRequestStream())
                    stream.Write(bytes, 0, bytes.Length);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                    reader.ReadToEnd();
                if (desired)
                {
                    // Advance to the next unprocessed ticket now that this one is done.
                    Step(1);
                    Ui(() => SetStatus("Marked processed."));
                }
                else
                {
                    _processed = false;
                    _processedBtn.Text = "Mark processed";
                    SetStatus("Processed flag cleared.");
                    _last = "";
                }
            }
            catch (Exception ex)
            {
                SetStatus("Processed update failed: " + ex.Message);
            }
        }

        private void ToggleShowNotFound(bool desired)
        {
            var json = "{\"showNotFound\":" + (desired ? "true" : "false") + "}";
            try
            {
                var req = (HttpWebRequest)WebRequest.Create(_baseUrl + "/show-not-found");
                req.Method = "POST";
                req.ContentType = "application/json";
                req.Timeout = 2000;
                req.ReadWriteTimeout = 2000;
                var bytes = Encoding.UTF8.GetBytes(json);
                req.ContentLength = bytes.Length;
                using (var stream = req.GetRequestStream())
                    stream.Write(bytes, 0, bytes.Length);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                    reader.ReadToEnd();
                _showNotFound = desired;
                _showNotFoundBtn.Text = desired ? "Show not found (on)" : "Show not found";
                _showNotFoundBtn.ForeColor = Color.FromArgb(
                    desired ? 110 : 240, desired ? 200 : 208, desired ? 110 : 96);
                if (desired)
                {
                    _last = "";
                    Poll();
                }
                else
                {
                    Step(1);
                }
            }
            catch (Exception ex)
            {
                SetStatus("Toggle failed: " + ex.Message);
            }
        }

        private void SetStatus(string message)
        {
            _status.Text = "Remarks: " + (string.IsNullOrEmpty(_remarks) ? "-" : _remarks) + "  |  " + message;
        }

        private void CaptureScreenshot()
        {
            bool isPayable = string.Equals(_remarks, "Payable", StringComparison.OrdinalIgnoreCase);
            if (!isPayable && !_reversal)
            {
                SetStatus("Screenshot is only for Payable or Reversal transactions.");
                return;
            }

            Hide();
            Application.DoEvents();
            Rectangle rect;
            using (var selector = new RegionSelectForm())
            {
                if (selector.ShowDialog() != DialogResult.OK)
                {
                    Show(); TopMost = true; BringToFront();
                    SetStatus("Screenshot cancelled.");
                    return;
                }
                rect = selector.Selection;
            }
            Show(); TopMost = true; BringToFront();

            Bitmap bitmap = null;
            try
            {
                if (rect.Width <= 0 || rect.Height <= 0)
                    throw new InvalidOperationException("Selection has no visible bounds.");
                bitmap = new Bitmap(rect.Width, rect.Height);
                using (var g = Graphics.FromImage(bitmap))
                    g.CopyFromScreen(rect.Left, rect.Top, 0, 0, rect.Size);
            }
            catch (Exception ex)
            {
                SetStatus("Capture failed: " + ex.Message);
                return;
            }

            using (var prompt = new ClientPrompt())
            {
                if (prompt.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(prompt.ClientName))
                {
                    if (bitmap != null) bitmap.Dispose();
                    SetStatus("Screenshot cancelled.");
                    return;
                }

                try
                {
                    var client = Regex.Replace(prompt.ClientName, "[<>:\"/\\\\|?*]", "").Trim();
                    var tag = isPayable ? "PAYABLE" : "REVERSAL";
                    Directory.CreateDirectory(ScreenshotDir);
                    var ticketDate = DateTime.Today;
                    if (!DateTime.TryParseExact(_data[0], "MM/dd/yyyy",
                            CultureInfo.InvariantCulture, DateTimeStyles.None, out ticketDate))
                        ticketDate = DateTime.Today;
                    var dateTag = ticketDate.ToString("MMddyyyy", CultureInfo.InvariantCulture);

                    var pattern = Regex.Escape(client) + "_" + tag + "_(\\d{2})_" + dateTag + ".png";
                    var max = 0;
                    foreach (var file in Directory.GetFiles(ScreenshotDir, client + "_" + tag + "_*_" + dateTag + ".png"))
                    {
                        var m = Regex.Match(Path.GetFileName(file), pattern, RegexOptions.IgnoreCase);
                        if (m.Success)
                        {
                            int seq;
                            if (int.TryParse(m.Groups[1].Value, out seq) && seq > max) max = seq;
                        }
                    }
                    var nextSeq = max + 1;
                    var fileName = client + "_" + tag + "_" + nextSeq.ToString("D2", CultureInfo.InvariantCulture) +
                                   "_" + dateTag + ".png";
                    var path = Path.Combine(ScreenshotDir, fileName);
                    bitmap.Save(path, ImageFormat.Png);
                    SetStatus("Saved " + fileName);
                }
                catch (Exception ex)
                {
                    SetStatus("Save failed: " + ex.Message);
                }
                finally
                {
                    if (bitmap != null) bitmap.Dispose();
                }
            }
        }

        private void CopyField(int idx)
        {
            if (idx < 0 || idx > 4 || string.IsNullOrEmpty(_data[idx])) return;
            Clipboard.SetText(_data[idx]);
            _copied = idx;
            _buttons[idx].Text = "Copied";
            var timer = new System.Windows.Forms.Timer { Interval = 1200 };
            int captured = idx;
            timer.Tick += (s, e) =>
            {
                timer.Dispose();
                if (_copied == captured) { _copied = -1; _buttons[captured].Text = "Copy"; }
            };
            timer.Start();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY)
            {
                int id = m.WParam.ToInt32();
                if (id >= 1 && id <= 4) CopyField(id - 1);
                else if (id == 5) Step(-1);
                else if (id == 6) Step(1);
                else if (id == 7) CaptureScreenshot();
                else if (id == 8) ToggleProcessed();
                return;
            }
            base.WndProc(ref m);
        }
    }
}
'@
}

[BssCompareOverlay.Runner]::Run($Url, $AgentPort)
