using System.Diagnostics;

namespace TraderDashBridge;

/// <summary>
/// Status window: Chrome extension / bridge / ZeroPro worker state, current
/// symbol, live log. Minimize -> taskbar; the X button hides to tray (quit from
/// the tray menu). Shows a "Set up extension" button when the browser extension
/// isn't active. Layout is container-based (auto-sizing table + docked log) so
/// it renders correctly at any display scaling.
/// </summary>
public sealed class StatusForm : Form
{
    private static readonly Color Green = Color.FromArgb(37, 194, 110);
    private static readonly Color Red = Color.FromArgb(222, 76, 76);
    private static readonly Color Amber = Color.FromArgb(201, 162, 39);

    // Trader Dash's 9 link colours (mirrors LINK_COLORS in the extension).
    private static readonly Dictionary<string, string> LinkColorNames = new()
    {
        ["2,157,255"] = "blue",
        ["4,213,255"] = "light blue",
        ["1,255,247"] = "cyan",
        ["0,236,125"] = "green",
        ["211,231,87"] = "yellow",
        ["255,163,59"] = "orange",
        ["255,88,96"] = "red",
        ["255,109,246"] = "pink",
        ["126,109,255"] = "purple",
    };

    private readonly BridgeServer _server;
    private readonly string _extDir;
    private readonly Label _valBridge;
    private readonly Label _valExt;
    private readonly Label _valDash;
    private readonly Label _valZeroPro;
    private readonly Panel _swatch;
    private readonly Label _valColor;
    private readonly Label _valSymbol;
    private readonly Button _btnInstall;
    private readonly TextBox _log;
    private volatile bool _dashTabSeen;
    private volatile bool _extInstalled;

    public event Action<string>? TrayTipChanged;

    public StatusForm(BridgeServer server, Icon icon)
    {
        _server = server;
        // Extension source folder: 'extension' next to the exe when shipped,
        // else the repo's chrome_extension folder during development.
        _extDir = Path.Combine(AppContext.BaseDirectory, "extension");
        if (!Directory.Exists(_extDir))
        {
            var repoExt = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "chrome_extension"));
            if (Directory.Exists(repoExt)) _extDir = repoExt;
        }

        SuspendLayout();

        Text = "TraderDash Bridge";
        Font = new Font("Segoe UI", 10F);
        StartPosition = FormStartPosition.CenterScreen;
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        MinimizeBox = true;
        ShowInTaskbar = true;
        Icon = icon;

        // Status rows: caption | value | (filler + setup button). All cells
        // auto-size from the font, so nothing clips or overlaps at any DPI.
        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            ColumnCount = 3,
            RowCount = 6,
            Padding = new Padding(10, 10, 10, 6),
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        _valBridge = AddRow(grid, 0, "Bridge:");
        _valExt = AddRow(grid, 1, "Chrome Extension:");
        _valDash = AddRow(grid, 2, "TraderDash:");
        // Order Entry App row: coloured online/offline + "(ZeroPro)" in the
        // normal text colour.
        grid.Controls.Add(new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 3, 10, 3),
            Text = "Order Entry App:",
        }, 0, 3);
        var zpCell = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 3, 0, 3),
            WrapContents = false,
        };
        _valZeroPro = new Label { AutoSize = true, Margin = Padding.Empty };
        zpCell.Controls.Add(_valZeroPro);
        zpCell.Controls.Add(new Label { AutoSize = true, Margin = new Padding(4, 0, 0, 0), Text = "(ZeroPro)" });
        grid.Controls.Add(zpCell, 1, 3);

        // Link colour row: a small swatch of the actual colour + its name.
        grid.Controls.Add(new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 3, 10, 3),
            Text = "Link color:",
        }, 0, 4);
        var colorCell = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 3, 0, 3),
            WrapContents = false,
        };
        _swatch = new Panel
        {
            Size = new Size(15, 15),
            Margin = new Padding(0, 2, 6, 0),
            BorderStyle = BorderStyle.FixedSingle,
            Visible = false,
        };
        _valColor = new Label { AutoSize = true, Margin = Padding.Empty, Text = "(none)" };
        colorCell.Controls.Add(_swatch);
        colorCell.Controls.Add(_valColor);
        grid.Controls.Add(colorCell, 1, 4);

        _valSymbol = AddRow(grid, 5, "Current symbol:");
        _valSymbol.ForeColor = ForeColor;

        _btnInstall = new Button
        {
            Text = "Set up extension",
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(16, 0, 0, 0),
            Visible = false,
        };
        _btnInstall.Click += (_, _) => ShowInstallHelp();
        grid.Controls.Add(_btnInstall, 2, 1);   // on the Chrome Extension row

        _log = new TextBox
        {
            Dock = DockStyle.Fill,
            Margin = new Padding(12, 4, 12, 12),
            Multiline = true,
            ReadOnly = true,
            ScrollBars = ScrollBars.Vertical,
            BackColor = Color.FromArgb(20, 24, 34),
            ForeColor = Color.Gainsboro,
            Font = new Font("Consolas", 9F),
        };

        // Root: status grid on top (auto height), log fills the rest.
        var root = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2,
        };
        root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        root.Controls.Add(grid, 0, 0);
        root.Controls.Add(_log, 0, 1);

        // Designer-style auto-scale block: dimensions + mode + design-time size,
        // then ResumeLayout below actually applies the DPI scale factor.
        AutoScaleDimensions = new SizeF(96F, 96F);
        AutoScaleMode = AutoScaleMode.Dpi;
        ClientSize = new Size(474, 460);
        Controls.Add(root);

        // X hides to tray instead of quitting.
        FormClosing += (_, e) =>
        {
            if (e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true;
                Hide();
            }
        };

        ResumeLayout(false);
        PerformLayout();

        var timer = new System.Windows.Forms.Timer { Interval = 1500 };
        timer.Tick += (_, _) => Refresh_();
        timer.Start();
        Refresh_();

        // Detects the dash tab and the installed extension even when nothing is
        // pinging us. Off the UI thread - UIA scans can be slow.
        var probe = new Thread(() =>
        {
            while (!IsDisposed)
            {
                _dashTabSeen = _server.DashOnline || ChromeProbe.IsDashTabOpen();
                _extInstalled = ChromeProbe.IsExtensionInstalled();
                Thread.Sleep(4000);
            }
        }) { IsBackground = true, Name = "chrome-probe" };
        probe.Start();
    }

    /// <summary>One status row: caption in the default text colour, value in the shared column.</summary>
    private static Label AddRow(TableLayoutPanel grid, int row, string caption)
    {
        grid.Controls.Add(new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 3, 10, 3),
            Text = caption,
        }, 0, row);
        var value = new Label
        {
            AutoSize = true,
            Anchor = AnchorStyles.Left,
            Margin = new Padding(0, 3, 0, 3),
        };
        grid.Controls.Add(value, 1, row);
        return value;
    }

    private static void SetStatus(Label value, bool ok, string okText, string badText)
    {
        value.Text = ok ? okText : badText;
        value.ForeColor = ok ? Green : Red;
    }

    /// <summary>"rgb(2, 157, 255)" -> the Color plus a human name, or null if unparsable.</summary>
    private static (Color Color, string Name)? ParseLinkColor(string? rgb)
    {
        if (string.IsNullOrEmpty(rgb)) return null;
        var m = System.Text.RegularExpressions.Regex.Match(rgb, @"(\d{1,3}),\s*(\d{1,3}),\s*(\d{1,3})");
        if (!m.Success) return null;
        int r = int.Parse(m.Groups[1].Value), g = int.Parse(m.Groups[2].Value), b = int.Parse(m.Groups[3].Value);
        if (r > 255 || g > 255 || b > 255) return null;
        var name = LinkColorNames.TryGetValue($"{r},{g},{b}", out var n) ? n : $"rgb({r}, {g}, {b})";
        return (Color.FromArgb(r, g, b), name);
    }

    private void Refresh_()
    {
        var symbol = _server.LastSymbol;
        _valSymbol.Text = string.IsNullOrEmpty(symbol) ? "(none yet)" : symbol;

        SetStatus(_valBridge, _server.IsRunning, "online", "offline");
        SetStatus(_valDash, _server.DashOnline || _dashTabSeen, "online", "offline");

        // Extension: green online (installed AND the dash tab is connected),
        // yellow installed (in Chrome but the dash tab isn't running), red
        // offline (not installed).
        var extConnected = _server.DashOnline;
        var extPresent = extConnected || _server.ExtOnline || _extInstalled;
        if (extConnected) SetStatus(_valExt, true, "online", "");
        else if (extPresent) { _valExt.Text = "installed"; _valExt.ForeColor = Amber; }
        else SetStatus(_valExt, false, "", "offline");

        var zpProcs = Process.GetProcessesByName("ZeroPro");
        var zpRunning = zpProcs.Length > 0;
        foreach (var p in zpProcs) p.Dispose();
        SetStatus(_valZeroPro, zpRunning, "online", "offline");

        if (ParseLinkColor(_server.LastLinkColor) is { } link)
        {
            _swatch.BackColor = link.Color;
            _swatch.Visible = true;
            _valColor.Text = link.Name;
        }
        else
        {
            _swatch.Visible = false;
            _valColor.Text = "(none)";
        }

        _btnInstall.Visible = !extPresent;
        string tip;
        if (extConnected)
        {
            tip = "TraderDash Bridge - ready";
            if (!string.IsNullOrEmpty(symbol)) tip += $" - {symbol}";
        }
        else
        {
            tip = extPresent ? "TraderDash Bridge - extension idle" : "TraderDash Bridge - extension offline";
        }
        TrayTipChanged?.Invoke(tip.Length > 63 ? tip[..63] : tip);   // NotifyIcon.Text limit

        var text = Log.Text;
        if (_log.Text != text)
        {
            _log.Text = text;
            _log.SelectionStart = _log.Text.Length;
            _log.ScrollToCaret();
        }
    }

    private void ShowInstallHelp()
    {
        var copied = false;
        if (Directory.Exists(_extDir))
        {
            try { Clipboard.SetText(_extDir); copied = true; } catch { /* clipboard busy */ }
        }
        var msg = "Install the extension (one time, ~20 seconds):\r\n\r\n" +
                  "1) In your Chrome window, open a new tab and go to  chrome://extensions\r\n" +
                  "2) Turn ON 'Developer mode' (top-right).\r\n" +
                  "3) Click 'Load unpacked'.\r\n" +
                  $"4) In the folder picker, paste this path{(copied ? " (it's on your clipboard)" : "")} and click Select Folder:\r\n" +
                  $"       {_extDir}\r\n\r\n" +
                  "Then reload Trader Dash.";
        MessageBox.Show(this, msg, "Set up extension");
    }
}
