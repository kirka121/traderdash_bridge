using System.Runtime.InteropServices;

namespace TraderDashBridge;

/// <summary>
/// TraderDash Bridge - morning launcher. Double-click to boot your trading
/// setup:
///   1. Launch TradeZero ZeroPro if it isn't already running (and press its
///      CONNECT button once it appears - never your credentials).
///   2. Open Warrior Trading "Day Trade Dash" in Chrome (skipped if a Trader
///      Dash tab is already open).
///   3. Run the symbol bridge (tray icon + status window show activity).
/// Quit from the tray (or the status window's Quit button) to stop everything.
/// </summary>
internal static class Program
{
    [DllImport("shell32.dll")]
    private static extern int SetCurrentProcessExplicitAppUserModelID([MarshalAs(UnmanagedType.LPWStr)] string appId);

    [STAThread]
    private static void Main()
    {
        ApplicationConfiguration.Initialize();
        // Own taskbar identity so the window/tray icon are not grouped under a host process.
        try { SetCurrentProcessExplicitAppUserModelID("WarriorTrading.TraderDashBridge"); } catch { }

        try
        {
            Log.Info("TraderDash Bridge - starting your trading setup");
            Preflight.Cleanup();

            // Hands-free extension install: register the Web Store build if no
            // copy is present (prefs scan is a few MB of file reads - keep it
            // off the launch path).
            Task.Run(ExtensionInstaller.EnsureRegistered);

            if (Launcher.LaunchZeroProEnabled) Launcher.LaunchZeroPro();

            // Background watcher that presses ZeroPro's login CONNECT button once
            // it appears. Never touches credentials or MFA.
            if (Launcher.AutoConnect) Task.Run(() => ConnectWatcher.Run());

            var worker = new ZeroProWorker();
            var server = new BridgeServer(worker);
            if (!server.Start())
            {
                MessageBox.Show($"Port {BridgeServer.Port} is still in use - another bridge may be running.",
                    "TraderDash Bridge - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            // An already-open Trader Dash tab pings /alive within a few seconds;
            // failing that (e.g. extension not installed), look for the tab
            // itself in Chrome. Either way, don't open a duplicate.
            if (Launcher.OpenBrowser)
            {
                Task.Run(() =>
                {
                    if (server.WaitForDashContact(TimeSpan.FromSeconds(3)) || ChromeProbe.IsDashTabOpen())
                        Log.Info("Trader Dash already open - not opening another tab.");
                    else
                        Launcher.OpenTraderDash();
                });
            }

            Application.Run(new TrayAppContext(server));
        }
        catch (Exception e)
        {
            MessageBox.Show($"TraderDash Bridge could not start:\n\n{e.GetType().Name}: {e.Message}",
                "TraderDash Bridge - Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            throw;
        }
    }
}
