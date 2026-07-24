using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TraderDashBridge;

/// <summary>
/// Self-heal from a non-clean state left by a previous run or crash: close any
/// other bridge instance, free our loopback ports, and clear leftovers from the
/// legacy Ruby/PowerShell version. Runs BEFORE anything is spawned, so it never
/// touches this instance. Only ever stops bridge/ruby/powershell processes.
/// </summary>
public static class Preflight
{
    private const int BridgePort = BridgeServer.Port;
    private const int LegacyWorkerPort = 39872;   // the old PowerShell worker's TCP port

    private static readonly Regex PortOwnerAllowed = new("ruby|powershell|TraderDashBridge", RegexOptions.IgnoreCase);
    private static readonly Regex LegacyCmdline = new(@"start_trading|zp_symbol_worker|zp_connect|gui\.ps1", RegexOptions.IgnoreCase);

    public static void Cleanup()
    {
        Log.Info("Clearing any leftover bridge/worker from a previous run...");
        KillOtherInstances();
        KillPortOwners(BridgePort, LegacyWorkerPort);
        KillLegacyScriptHosts();
        RemoveLegacyForcelistPolicy();
        Thread.Sleep(300);
    }

    /// <summary>
    /// The legacy version force-installed the extension via a Chrome policy
    /// pointing at a self-hosted crx we can no longer rebuild. The extension is
    /// loaded unpacked now; with the policy still present, Chrome silently
    /// reinstalls the stale crx whenever the user removes the extension.
    /// (Chrome only auto-removes policy-installed copies, so this never touches
    /// a user-loaded extension.)
    /// </summary>
    private static void RemoveLegacyForcelistPolicy()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(
                @"Software\Policies\Google\Chrome\ExtensionInstallForcelist", writable: true);
            if (key is null) return;
            foreach (var name in key.GetValueNames())
            {
                if (key.GetValue(name)?.ToString()?.Contains(BridgeServer.DevExtId) != true) continue;
                key.DeleteValue(name, throwOnMissingValue: false);
                Log.Info("Removed legacy Chrome force-install policy (extension is loaded unpacked now).");
            }
        }
        catch { /* no registry access */ }
    }

    /// <summary>Any OTHER running copy of this app (previous run that didn't exit).</summary>
    private static void KillOtherInstances()
    {
        var self = Environment.ProcessId;
        var name = Process.GetCurrentProcess().ProcessName;
        foreach (var p in Process.GetProcessesByName(name))
        {
            if (p.Id == self) continue;
            TryKill(p);
        }
    }

    /// <summary>Whoever is still listening on our loopback ports - but only if it looks like ours.</summary>
    private static void KillPortOwners(params int[] ports)
    {
        foreach (var (port, pid) in ListeningPids())
        {
            if (!ports.Contains(port)) continue;
            try
            {
                var p = Process.GetProcessById(pid);
                if (PortOwnerAllowed.IsMatch(p.ProcessName)) TryKill(p);
            }
            catch { /* already gone */ }
        }
    }

    /// <summary>Legacy Ruby launcher and PowerShell worker/connect/gui scripts from the pre-C# version.</summary>
    private static void KillLegacyScriptHosts()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(
                "SELECT ProcessId, Name, CommandLine FROM Win32_Process " +
                "WHERE Name LIKE 'ruby%' OR Name = 'powershell.exe'");
            foreach (var obj in searcher.Get())
            {
                var cmdline = obj["CommandLine"]?.ToString() ?? "";
                if (!LegacyCmdline.IsMatch(cmdline)) continue;
                try { TryKill(Process.GetProcessById(Convert.ToInt32(obj["ProcessId"]))); }
                catch { /* already gone */ }
            }
        }
        catch { /* WMI unavailable - port cleanup above already covers the important part */ }
    }

    private static void TryKill(Process p)
    {
        try
        {
            p.Kill(entireProcessTree: true);
            p.WaitForExit(3000);
        }
        catch { /* access denied or already exited */ }
        finally { p.Dispose(); }
    }

    // ---- iphlpapi: enumerate LISTEN sockets with owning PIDs (netstat -ano, natively) ----

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(nint pTcpTable, ref int pdwSize, bool bOrder,
        int ulAf, int tableClass, uint reserved);

    private const int AF_INET = 2;
    private const int TCP_TABLE_OWNER_PID_LISTENER = 3;

    [StructLayout(LayoutKind.Sequential)]
    private struct MibTcpRowOwnerPid
    {
        public uint State;
        public uint LocalAddr;
        public uint LocalPort;   // network byte order in the low 16 bits
        public uint RemoteAddr;
        public uint RemotePort;
        public uint OwningPid;
    }

    private static IEnumerable<(int Port, int Pid)> ListeningPids()
    {
        var size = 0;
        GetExtendedTcpTable(0, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0);
        var buf = Marshal.AllocHGlobal(size);
        try
        {
            if (GetExtendedTcpTable(buf, ref size, false, AF_INET, TCP_TABLE_OWNER_PID_LISTENER, 0) != 0)
                yield break;
            var count = Marshal.ReadInt32(buf);
            var rowPtr = buf + sizeof(int);
            var rowSize = Marshal.SizeOf<MibTcpRowOwnerPid>();
            for (var i = 0; i < count; i++)
            {
                var row = Marshal.PtrToStructure<MibTcpRowOwnerPid>(rowPtr + i * rowSize);
                var port = (int)(((row.LocalPort & 0xFF) << 8) | ((row.LocalPort >> 8) & 0xFF));
                yield return (port, (int)row.OwningPid);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buf);
        }
    }
}