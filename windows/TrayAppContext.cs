namespace TraderDashBridge;

/// <summary>
/// Tray icon + status window lifetime. The window opens on launch; hiding it
/// leaves the tray icon near the clock (double-click or right-click -> Show
/// status window to bring it back; Quit stops everything).
/// </summary>
public sealed class TrayAppContext : ApplicationContext
{
    private readonly BridgeServer _server;
    private readonly NotifyIcon _tray;
    private readonly StatusForm _form;
    private bool _quitting;

    public TrayAppContext(BridgeServer server)
    {
        _server = server;

        var icon = LoadIcon();
        _form = new StatusForm(server, icon);
        _form.TrayTipChanged += tip => _tray!.Text = tip;

        var menu = new ContextMenuStrip();
        menu.Items.Add("Show status window", null, (_, _) => ShowWindow());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) => Quit());

        _tray = new NotifyIcon
        {
            Icon = icon,
            Text = "TraderDash Bridge",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _tray.MouseDoubleClick += (_, _) => ShowWindow();

        // Extension (or anything) hitting GET /shutdown ends the app too.
        _server.ShutdownRequested += () =>
        {
            if (_form.IsHandleCreated) _form.BeginInvoke(Quit);
            else Quit();
        };

        _form.Show();
        _form.Activate();
    }

    private static Icon LoadIcon()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "wt.ico");
            if (File.Exists(path)) return new Icon(path);
        }
        catch { /* fall through */ }
        return SystemIcons.Information;
    }

    private void ShowWindow()
    {
        _form.Show();
        _form.WindowState = FormWindowState.Normal;
        _form.BringToFront();
        _form.Activate();
    }

    private void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        Log.Info("Quit requested - shutting down.");
        _tray.Visible = false;
        _tray.Dispose();
        _server.Stop();
        ExitThread();
    }
}