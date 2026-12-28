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
             Ctrl+Alt+S capture the full primary screen (Payable or Reversal);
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
    [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();
}
'@
}
[void][BssConsoleHider]::SetProcessDPIAware()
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
        [DllImport("user32.dll")] private static extern uint GetDpiForSystem();
        // Cap at 1.25x: readable and unclipped at 150% DPI without dominating the screen.
        public static readonly float DpiScale = GetDpiForSystem() / 96f;
        public static readonly float UiScale = Math.Min(1.25f, DpiScale);

        public static void ScaleUi(Control form, int width, int height)
        {
            if (UiScale <= 1f) return;
            // GDI already scales point sizes by DPI; only apply the extra UI scale in points.
            float fontFactor = UiScale / DpiScale;
            foreach (Control c in form.Controls)
            {
                c.Location = new Point((int)(c.Left * UiScale), (int)(c.Top * UiScale));
                c.Size = new Size((int)(c.Width * UiScale), (int)(c.Height * UiScale));
                c.Font = new Font(c.Font.FontFamily, c.Font.Size * fontFactor, c.Font.Style);
            }
            form.ClientSize = new Size((int)(width * UiScale), (int)(height * UiScale));
        }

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
            AutoScaleMode = AutoScaleMode.None;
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
            Runner.ScaleUi(this, 340, 108);
        }
    }

    internal sealed class OverlayForm : Form
    {
        private const string ScreenshotDir = @"C:\Users\Administrator\Desktop\POSDWD";
        private static readonly Color Bg = Color.FromArgb(11, 11, 18);
        private static readonly Color Surface = Color.FromArgb(26, 26, 46);
        private static readonly Color SurfaceFocus = Color.FromArgb(36, 36, 62);
        private static readonly Color Gold = Color.FromArgb(240, 208, 96);
        private static readonly Color Ink = Color.FromArgb(232, 232, 240);
        private static readonly Color Muted = Color.FromArgb(148, 148, 174);
        private static readonly Color Success = Color.FromArgb(90, 154, 74);
        private static readonly Color Error = Color.FromArgb(224, 80, 96);
        private readonly string _url;
        private readonly string _baseUrl;
        private readonly TextBox[] _values = new TextBox[5];
        private readonly Button[] _buttons = new Button[5];
        private readonly string[] _data = new string[5];
        private readonly Label _head, _conn, _status, _dirtyLabel;
        private readonly TextBox _bssAmount, _bssTrace;
        private readonly Button _processedBtn, _showNotFoundBtn, _prevBtn, _nextBtn;
        private readonly Button[] _actionBtns;
        private readonly ToolTip _tips = new ToolTip();
        private System.Threading.Timer _poll;
        private string _last = "";
        private string _remarks = "";
        private bool _processed;
        private bool _showNotFound;
        private bool _reversal;
        private bool _fieldsDirty;
        private bool _applying;
        private bool _capturing;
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
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            MinimizeBox = true;
            TopMost = true;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(Math.Max(area.Left, area.Right - 390), area.Top + 36);
            ClientSize = new Size(370, 396);
            BackColor = Bg;
            ForeColor = Ink;
            Font = new Font("Consolas", 9.5F);
            KeyPreview = true;

            int tab = 1;
            _head = new Label {
                Location = new Point(12, 10), Size = new Size(346, 22),
                ForeColor = Gold,
                Font = new Font("Segoe UI", 10F, FontStyle.Bold),
                Text = "BSS Compare"
            };
            Controls.Add(_head);

            _conn = new Label {
                Location = new Point(12, 32), Size = new Size(200, 16),
                ForeColor = Muted,
                Font = new Font("Segoe UI", 8F),
                Text = "Connecting..."
            };
            Controls.Add(_conn);

            _dirtyLabel = new Label {
                Location = new Point(212, 32), Size = new Size(146, 16),
                ForeColor = Gold,
                Font = new Font("Segoe UI", 7.5F, FontStyle.Bold),
                Text = "Edited - save with Reversal/Payable",
                Visible = false
            };
            Controls.Add(_dirtyLabel);

            string[] labels = { "Date (From/To)", "Card", "Account", "Trace (BSS result)", "Amount" };
            for (int i = 0; i < 5; i++)
            {
                int y = 50 + i * 36;
                var lab = new Label {
                    Location = new Point(12, y + 4), Size = new Size(104, 18),
                    ForeColor = Muted,
                    Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                    Text = labels[i]
                };
                var val = new TextBox {
                    Location = new Point(120, y), Size = new Size(182, 24),
                    BackColor = Surface,
                    ForeColor = Ink,
                    BorderStyle = BorderStyle.FixedSingle,
                    Font = new Font("Consolas", 9F),
                    ReadOnly = i == 4,
                    TabIndex = tab++
                };
                WireFocus(val);
                var btn = MakeButton("Copy", 306, y, 52, 24, tab++);
                btn.AccessibleName = "Copy " + labels[i];
                int idx = i;
                val.TextChanged += (s, e) => {
                    if (_applying) return;
                    _fieldsDirty = true;
                    _dirtyLabel.Visible = true;
                    _data[idx] = _values[idx].Text.Trim();
                };
                btn.Click += (s, e) => CopyField(idx);
                _values[i] = val;
                _buttons[i] = btn;
                Controls.Add(lab); Controls.Add(val); Controls.Add(btn);
            }
            _tips.SetToolTip(_values[3], "Trace seen in BSS - saved to the ticket table and complaint sheet.");
            _tips.SetToolTip(_values[4], "Ticket amount from reports or BSS classification (read-only).");

            _prevBtn = MakeButton("< Prev", 12, 230, 64, 24, tab++);
            _prevBtn.Click += (s, e) => Step(-1);
            _showNotFoundBtn = MakeButton("Show not found", 82, 230, 206, 24, tab++);
            _showNotFoundBtn.Click += (s, e) => ToggleShowNotFound(!_showNotFound);
            _nextBtn = MakeButton("Next >", 294, 230, 64, 24, tab++);
            _nextBtn.Click += (s, e) => Step(1);
            Controls.Add(_prevBtn); Controls.Add(_showNotFoundBtn); Controls.Add(_nextBtn);

            var amountLab = new Label {
                Location = new Point(12, 264), Size = new Size(76, 16),
                ForeColor = Muted,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                Text = "BSS Amount"
            };
            _bssAmount = new TextBox {
                Location = new Point(90, 260), Size = new Size(96, 24),
                BackColor = Surface,
                ForeColor = Ink,
                Font = new Font("Consolas", 9F),
                TabIndex = tab++
            };
            WireFocus(_bssAmount);
            var traceLab = new Label {
                Location = new Point(194, 264), Size = new Size(58, 16),
                ForeColor = Muted,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                Text = "BSS Trace"
            };
            _bssTrace = new TextBox {
                Location = new Point(254, 260), Size = new Size(104, 24),
                BackColor = Surface,
                ForeColor = Ink,
                Font = new Font("Consolas", 9F),
                TabIndex = tab++
            };
            WireFocus(_bssTrace);
            Controls.Add(amountLab); Controls.Add(_bssAmount);
            Controls.Add(traceLab); Controls.Add(_bssTrace);
            _tips.SetToolTip(_bssAmount, "Amount shown in BSS for Payable (saved as ticket amount on NotFound).");
            _tips.SetToolTip(_bssTrace, "Trace shown in BSS; fills the ticket trace when the lookup Trace is blank.");

            var payable = MakeButton("Payable", 12, 290, 62, 26, tab++);
            payable.Click += (s, e) => Classify("Payable");
            var successful = MakeButton("Successful", 78, 290, 72, 26, tab++);
            successful.Click += (s, e) => Classify("Successful");
            var reversal = MakeButton("Reversal", 154, 290, 68, 26, tab++);
            reversal.Click += (s, e) => Classify("Reversal");
            var shot = MakeButton("Screenshot", 226, 290, 132, 26, tab++);
            shot.Click += (s, e) => CaptureScreenshot();
            _processedBtn = MakeButton("Mark processed", 12, 320, 346, 26, tab++);
            _processedBtn.Click += (s, e) => ToggleProcessed();
            _actionBtns = new[] { payable, successful, reversal, shot };
            Controls.Add(payable); Controls.Add(successful); Controls.Add(reversal);
            Controls.Add(shot); Controls.Add(_processedBtn);

            _status = new Label {
                Location = new Point(12, 352), Size = new Size(346, 28),
                ForeColor = Gold,
                Font = new Font("Segoe UI", 8F),
                Text = "Remarks: -",
                AutoSize = false
            };
            Controls.Add(_status);

            var hint = new Label {
                Location = new Point(12, 380), Size = new Size(346, 16),
                ForeColor = Muted,
                Font = new Font("Segoe UI", 8F),
                Text = "Ctrl+Alt+D/C/A/T copy  -  L/R step  -  S capture shot"
            };
            Controls.Add(hint);

            var scaled = false;
            Shown += (s, e) =>
            {
                if (scaled) return;
                scaled = true;
                Runner.ScaleUi(this, 370, 396);
                Location = new Point(Math.Max(area.Left, area.Right - (int)(390 * Runner.UiScale)),
                                     area.Top + (int)(36 * Runner.UiScale));
            };

            KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) Hide(); };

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

        private static Button MakeButton(string text, int x, int y, int w, int h, int tabIndex = 0)
        {
            var btn = new Button {
                Location = new Point(x, y), Size = new Size(w, h),
                FlatStyle = FlatStyle.Flat,
                BackColor = Surface,
                ForeColor = Gold,
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                Text = text,
                TabIndex = tabIndex
            };
            btn.FlatAppearance.BorderSize = 1;
            btn.FlatAppearance.BorderColor = Surface;
            btn.Enter += (s, e) => btn.FlatAppearance.BorderColor = Gold;
            btn.Leave += (s, e) => btn.FlatAppearance.BorderColor = Surface;
            return btn;
        }

        private static void WireFocus(TextBox box)
        {
            box.Enter += (s, e) => box.BackColor = SurfaceFocus;
            box.Leave += (s, e) => box.BackColor = Surface;
        }

        private static void SetEnabled(Button btn, bool enabled)
        {
            btn.Enabled = enabled;
            btn.ForeColor = enabled ? Gold : Muted;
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
                    _conn.ForeColor = Error;
                });
            }
        }

        public void Step(int delta, bool force = false)
        {
            if (!force)
            {
                if (delta < 0 && !_prevBtn.Enabled) return;
                if (delta > 0 && !_nextBtn.Enabled) return;
            }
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
                    _conn.ForeColor = Error;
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
                    _showNotFoundBtn.ForeColor = _showNotFound
                        ? Color.FromArgb(110, 200, 110) : Gold;
                }
                if (meta.Length >= 10) _reversal = meta[9] == "1";
                if (string.Equals(_remarks, "REVERSAL", StringComparison.OrdinalIgnoreCase)) _reversal = true;
                if (_reversal && string.IsNullOrWhiteSpace(_remarks))
                {
                    _remarks = "REVERSAL";
                    _status.Text = "Remarks: REVERSAL";
                }
                _status.ForeColor = _reversal ? Error : Gold;
                int pos = 0, total = 0;
                if (meta.Length >= 6)
                {
                    int.TryParse(meta[4], out pos);
                    int.TryParse(meta[5], out total);
                }
                SetEnabled(_prevBtn, total > 0 && (pos == 0 || pos > 1));
                SetEnabled(_nextBtn, total > 0 && (pos == 0 || pos < total));
                if (total == 0)
                {
                    _head.Text = "BSS Compare - All processed (0 of 0)";
                    SetQueueEmpty(true);
                }
                else
                {
                    SetQueueEmpty(false);
                    if (meta[0] != "0" && pos > 0)
                        _head.Text = "Ticket #" + meta[1] + " - " + meta[2] + " (" + pos + " of " + total + ")";
                    else if (meta[0] != "0")
                        _head.Text = "Ticket #" + meta[1] + " - " + meta[2] + " (processed)";
                    else
                        _head.Text = "BSS Compare - no selected ticket";

                    if (ticketChanged)
                    {
                        _bssAmount.Clear();
                        _bssTrace.Clear();
                    }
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
                        _dirtyLabel.Visible = false;
                    }
                }
            }
            if (_reversal) _head.Text += "  · REVERSAL";
            _conn.Text = "Connected - live";
            _conn.ForeColor = Success;
        }

        private void SetQueueEmpty(bool empty)
        {
            for (int i = 0; i < 5; i++)
                _values[i].ReadOnly = empty || i == 4;
            _bssAmount.ReadOnly = empty;
            _bssTrace.ReadOnly = empty;
            foreach (var btn in _buttons) SetEnabled(btn, !empty);
            foreach (var btn in _actionBtns) SetEnabled(btn, !empty);
            SetEnabled(_processedBtn, !empty);
            if (!empty) return;

            _applying = true;
            for (int i = 0; i < 5; i++)
            {
                _data[i] = "";
                _values[i].Text = "";
            }
            _applying = false;
            _bssAmount.Clear();
            _bssTrace.Clear();
            _remarks = "";
            _reversal = false;
            _processed = false;
            _fieldsDirty = false;
            _ticketId = 0;
            _dirtyLabel.Visible = false;
            _status.Text = "All tickets processed - no lookup values.";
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
                    _dirtyLabel.Visible = false;
                    if (string.Equals(kind, "Payable", StringComparison.OrdinalIgnoreCase))
                    {
                        _remarks = "Payable";
                        _reversal = false;
                    }
                    else if (string.Equals(kind, "Reversal", StringComparison.OrdinalIgnoreCase))
                    {
                        _remarks = "REVERSAL";
                        _reversal = true;
                    }
                    _status.Text = "Remarks: " + _remarks;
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
                    // Force a refresh even when this was the last ticket in the queue.
                    Step(1, true);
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
                _showNotFoundBtn.ForeColor = desired ? Color.FromArgb(110, 200, 110) : Gold;
                _last = "";
                if (desired)
                    System.Threading.ThreadPool.QueueUserWorkItem(_ => Poll());
                else
                    System.Threading.ThreadPool.QueueUserWorkItem(_ => Step(1));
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
            if (_capturing) return;
            bool isPayable = string.Equals(_remarks, "Payable", StringComparison.OrdinalIgnoreCase);
            if (!isPayable && !_reversal)
            {
                SetStatus("Screenshot is only for Payable or Reversal transactions.");
                return;
            }

            _capturing = true;
            var capturedTicketId = _ticketId;
            Bitmap bitmap = null;
            try
            {
                // Hide the overlay and capture the whole primary screen.
                Hide();
                Application.DoEvents();
                Thread.Sleep(250);
                var bounds = Screen.PrimaryScreen.Bounds;
                bitmap = new Bitmap(bounds.Width, bounds.Height);
                using (var g = Graphics.FromImage(bitmap))
                    g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
            }
            catch (Exception ex)
            {
                SetStatus("Capture failed: " + ex.Message);
                _capturing = false;
                return;
            }
            finally
            {
                Show(); TopMost = true; BringToFront();
            }

            using (var prompt = new ClientPrompt())
            {
                if (prompt.ShowDialog(this) != DialogResult.OK || string.IsNullOrEmpty(prompt.ClientName))
                {
                    if (bitmap != null) bitmap.Dispose();
                    SetStatus("Screenshot cancelled.");
                    _capturing = false;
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
                    var uploadError = UploadScreenshot(capturedTicketId, fileName, path);
                    SetStatus(uploadError == null
                        ? "Saved " + fileName
                        : "Saved " + fileName + " (upload failed: " + uploadError + ")");
                }
                catch (Exception ex)
                {
                    SetStatus("Save failed: " + ex.Message);
                }
                finally
                {
                    if (bitmap != null) bitmap.Dispose();
                    _capturing = false;
                }
            }
        }

        private string UploadScreenshot(long ticketId, string fileName, string path)
        {
            try
            {
                var bytes = File.ReadAllBytes(path);
                var req = (HttpWebRequest)WebRequest.Create(_baseUrl + "/screenshot?ticketId=" +
                    ticketId + "&name=" + Uri.EscapeDataString(fileName));
                req.Method = "POST";
                req.ContentType = "application/png";
                req.ContentLength = bytes.Length;
                req.Timeout = 10000;
                req.ReadWriteTimeout = 10000;
                using (var stream = req.GetRequestStream())
                    stream.Write(bytes, 0, bytes.Length);
                using (var resp = (HttpWebResponse)req.GetResponse())
                using (var reader = new StreamReader(resp.GetResponseStream()))
                    reader.ReadToEnd();
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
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
