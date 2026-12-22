<#
.SYNOPSIS
    Always-on-top desktop overlay showing the BSS Dispute Inquiry lookup values
    for the ticket currently selected in NlkFtpReports.

.USAGE
    powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\bss-compare-overlay.ps1
    powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File .\bss-compare-overlay.ps1 -Url http://192.168.1.10:5080/api/bss-compare -AgentPort 5081

    NLK_BSS_COMPARE_URL and NLK_BSS_OVERLAY_AGENT_PORT override the defaults.
    The X button hides the overlay to the system tray; tray menu has Show / Hide / Exit.
    A loopback-only agent on 127.0.0.1:<AgentPort> serves GET /show so the
    "Show overlay" button on /tickets can restore the window.

    Hotkeys: Ctrl+Alt+D/C/A/T copy Date/Card/Account/Trace;
             Ctrl+Alt+Left/Right step to Prev/Next ticket.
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
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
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

    internal sealed class OverlayForm : Form
    {
        private readonly string _url;
        private readonly Label[] _values = new Label[4];
        private readonly Button[] _buttons = new Button[4];
        private readonly string[] _data = new string[4];
        private readonly Label _head, _conn;
        private System.Threading.Timer _poll;
        private string _last = "";
        private int _copied = -1;

        [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint modifiers, uint vk);
        [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
        private const uint MOD_ALT = 0x0001, MOD_CONTROL = 0x0002;
        private const int WM_HOTKEY = 0x0312;

        public OverlayForm(string url)
        {
            _url = url;
            Text = "BSS Compare";
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            TopMost = true;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            var area = Screen.PrimaryScreen.WorkingArea;
            Location = new Point(Math.Max(area.Left, area.Right - 390), area.Top + 36);
            ClientSize = new Size(370, 258);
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

            string[] labels = { "Date (From/To)", "Card", "Account", "Trace" };
            for (int i = 0; i < 4; i++)
            {
                int y = 54 + i * 40;
                var lab = new Label {
                    Location = new Point(12, y + 4), Size = new Size(96, 18),
                    ForeColor = Color.FromArgb(148, 148, 174),
                    Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                    Text = labels[i]
                };
                var val = new Label {
                    Location = new Point(112, y + 2), Size = new Size(190, 22),
                    BackColor = Color.FromArgb(26, 26, 46),
                    ForeColor = Color.FromArgb(232, 232, 240),
                    Padding = new Padding(4, 2, 0, 0),
                    Text = "—"
                };
                var btn = new Button {
                    Location = new Point(306, y), Size = new Size(52, 26),
                    FlatStyle = FlatStyle.Flat,
                    BackColor = Color.FromArgb(26, 26, 46),
                    ForeColor = Color.FromArgb(240, 208, 96),
                    Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                    Text = "Copy"
                };
                int idx = i;
                btn.Click += (s, e) => CopyField(idx);
                _values[i] = val;
                _buttons[i] = btn;
                Controls.Add(lab); Controls.Add(val); Controls.Add(btn);
            }

            var prev = new Button {
                Location = new Point(12, 206), Size = new Size(64, 22),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(26, 26, 46),
                ForeColor = Color.FromArgb(240, 208, 96),
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                Text = "< Prev"
            };
            prev.Click += (s, e) => Step(-1);
            var next = new Button {
                Location = new Point(294, 206), Size = new Size(64, 22),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(26, 26, 46),
                ForeColor = Color.FromArgb(240, 208, 96),
                Font = new Font("Segoe UI", 8F, FontStyle.Bold),
                Text = "Next >"
            };
            next.Click += (s, e) => Step(1);
            Controls.Add(prev); Controls.Add(next);

            var hint = new Label {
                Location = new Point(12, 234), Size = new Size(346, 18),
                ForeColor = Color.FromArgb(148, 148, 174),
                Font = new Font("Segoe UI", 8F),
                Text = "Ctrl+Alt+D/C/A/T copy  -  Left/Right step  -  always on top"
            };
            Controls.Add(hint);

            FormClosed += (s, e) =>
            {
                if (_poll != null) _poll.Dispose();
                for (int id = 1; id <= 6; id++) UnregisterHotKey(Handle, id);
            };
            HandleCreated += (s, e) =>
            {
                RegisterHotKey(Handle, 1, MOD_CONTROL | MOD_ALT, 0x44); // D
                RegisterHotKey(Handle, 2, MOD_CONTROL | MOD_ALT, 0x43); // C
                RegisterHotKey(Handle, 3, MOD_CONTROL | MOD_ALT, 0x41); // A
                RegisterHotKey(Handle, 4, MOD_CONTROL | MOD_ALT, 0x54); // T
                RegisterHotKey(Handle, 5, MOD_CONTROL | MOD_ALT, 0x25); // Left
                RegisterHotKey(Handle, 6, MOD_CONTROL | MOD_ALT, 0x27); // Right
                _poll = new System.Threading.Timer(_ => Poll(), null, 0, 1000);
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
                if (meta.Length >= 6 && meta[0] != "0")
                    _head.Text = "Ticket #" + meta[1] + " - " + meta[2] + " (" + meta[4] + " of " + meta[5] + ")";
                else
                    _head.Text = "BSS Compare - no selected ticket";

                for (int i = 0; i < 4; i++)
                {
                    _data[i] = lines[i + 1].Trim();
                    _values[i].Text = string.IsNullOrEmpty(_data[i]) ? "—" : _data[i];
                }
            }
            _conn.Text = "Connected - live";
            _conn.ForeColor = Color.FromArgb(90, 154, 74);
        }

        private void CopyField(int idx)
        {
            if (idx < 0 || idx > 3 || string.IsNullOrEmpty(_data[idx])) return;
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
                return;
            }
            base.WndProc(ref m);
        }
    }
}
'@
}

[BssCompareOverlay.Runner]::Run($Url, $AgentPort)
