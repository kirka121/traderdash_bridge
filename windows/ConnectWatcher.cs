using System.Diagnostics;
using System.Windows.Automation;

namespace TraderDashBridge;

/// <summary>
/// Presses ZeroPro's account-login CONNECT button once.
///
/// Runs in the background after ZeroPro starts. It waits for the login screen's
/// CONNECT button (Name = 'CONNECT', which is distinct from the toolbar
/// 'Connection...' tool) and Invokes it via UI Automation - no focus change, no
/// keystrokes. Presses once, then exits:
///   * Saved credentials   -> CONNECT appears, we press it, ZeroPro connects.
///   * Already connected   -> no CONNECT button, we time out quietly.
///   * You must type creds -> press it yourself after logging in; we only try once.
/// </summary>
public static class ConnectWatcher
{
    public static void Run(int timeoutSec = 180)
    {
        Log.Info("connect-watch: waiting for ZeroPro CONNECT button...");
        var deadline = DateTime.UtcNow.AddSeconds(timeoutSec);
        while (DateTime.UtcNow < deadline)
        {
            AutomationElement? button = null;
            try { button = FindConnectButton(); } catch { /* UIA hiccup; retry */ }
            if (button is not null)
            {
                try
                {
                    ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                    Log.Info("connect-watch: pressed CONNECT.");
                }
                catch (Exception e)
                {
                    Log.Info($"connect-watch: invoke failed: {e.Message}");
                }
                return;
            }
            Thread.Sleep(1500);
        }
        Log.Info("connect-watch: no CONNECT button appeared (already connected or manual login).");
    }

    private static AutomationElement? FindConnectButton()
    {
        var procs = Process.GetProcessesByName("ZeroPro");
        if (procs.Length == 0) return null;

        var app = AutomationElement.RootElement.FindFirst(TreeScope.Children,
            new PropertyCondition(AutomationElement.ProcessIdProperty, procs[0].Id));
        if (app is null) return null;

        var buttons = app.FindAll(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button));
        foreach (AutomationElement b in buttons)
        {
            if (string.Equals(b.Current.Name, "CONNECT", StringComparison.Ordinal) && b.Current.IsEnabled)
                return b;
        }
        return null;
    }
}
