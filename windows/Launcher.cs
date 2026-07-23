using System.Diagnostics;

namespace TraderDashBridge;

/// <summary>
/// Morning-launch steps: start ZeroPro and open Trader Dash in Chrome.
/// The app never types credentials - you log in as usual.
/// </summary>
public static class Launcher
{
    // ---- things to launch (edit if your install paths differ) --------------
    public const string ZeroProExe = @"C:\Program Files (x86)\TradeZero\ZeroPro v651\ZeroPro.exe";
    public const string DashUrl = "https://chatroom.warriortrading.com/dashboard";

    public static bool OpenBrowser => Environment.GetEnvironmentVariable("ZPB_NO_BROWSER") is null;
    public static bool LaunchZeroProEnabled => Environment.GetEnvironmentVariable("ZPB_NO_ZEROPRO") is null;
    public static bool AutoConnect => Environment.GetEnvironmentVariable("ZPB_NO_AUTOCONNECT") is null;

    public static void LaunchZeroPro()
    {
        if (Process.GetProcessesByName("ZeroPro").Length > 0)
        {
            Log.Info("ZeroPro already running.");
        }
        else if (File.Exists(ZeroProExe))
        {
            Log.Info("Launching ZeroPro...");
            try
            {
                Process.Start(new ProcessStartInfo(ZeroProExe) { UseShellExecute = true });
            }
            catch (Exception e)
            {
                Log.Info($"!! ZeroPro failed to launch: {e.Message}");
            }
        }
        else
        {
            Log.Info($"!! ZeroPro not found at {ZeroProExe} - launch it yourself (edit Launcher.ZeroProExe).");
        }
    }

    public static void OpenTraderDash()
    {
        Log.Info("Opening Trader Dash in Chrome...");
        try
        {
            // ShellExecute resolves 'chrome' via the App Paths registry key.
            Process.Start(new ProcessStartInfo("chrome") { Arguments = $"\"{DashUrl}\"", UseShellExecute = true });
        }
        catch
        {
            // No Chrome App Path? Fall back to the default browser.
            try { Process.Start(new ProcessStartInfo(DashUrl) { UseShellExecute = true }); }
            catch (Exception e) { Log.Info($"!! Could not open Trader Dash: {e.Message}"); }
        }
    }
}
