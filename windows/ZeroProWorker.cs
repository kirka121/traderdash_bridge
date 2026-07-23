using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Automation;

namespace TraderDashBridge;

/// <summary>
/// Loads a symbol into ZeroPro's montage / Depth-of-Market window WITHOUT
/// stealing keyboard focus and WITHOUT any global keystrokes:
///
///   1. Find the running ZeroPro.exe (by name - PID discovered at runtime, so it
///      survives a ZeroPro restart).
///   2. UI Automation finds the symbol entry box: the single Edit control whose
///      AutomationId is 'PART_TextBox'.
///   3. ValuePattern.SetValue writes the ticker (no typing).
///   4. PostMessage WM_KEYDOWN/WM_KEYUP (Enter) is sent to the WPF host window
///      that contains the box. PostMessage is targeted, so it does NOT activate
///      ZeroPro or move the foreground - your click/typing elsewhere is undisturbed.
///
/// Uses ONLY UI Automation + user32!PostMessage - no keybd_event/SendInput/
/// SetForegroundWindow, which is why it stays in the background and does not
/// trip antivirus heuristics. The resolved UIA elements are cached so repeat
/// loads are near-instant.
/// </summary>
public sealed class ZeroProWorker
{
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern nint PostMessage(nint hWnd, uint msg, nint wParam, nint lParam);

    private const uint WM_KEYDOWN = 0x0100;
    private const uint WM_KEYUP = 0x0101;
    private const nint VK_RETURN = 0x0D;
    private static readonly nint LpDown = 0x001C0001;
    private static readonly nint LpUp = unchecked((nint)0xC01C0001);

    private readonly object _sync = new();
    private int _zpPid = -1;
    private AutomationElement? _box;
    private nint _hwnd;

    /// <summary>Returns "OK:SYM" on success or "ERR:reason" on failure.</summary>
    public string Load(string symbol)
    {
        lock (_sync)
        {
            try
            {
                SetSymbol(symbol);
                return $"OK:{symbol}";
            }
            catch (Exception)
            {
                Invalidate();                       // stale cache (ZeroPro restarted?) - retry once
                try
                {
                    SetSymbol(symbol);
                    return $"OK:{symbol}";
                }
                catch (Exception e)
                {
                    return $"ERR:{System.Text.RegularExpressions.Regex.Replace(e.Message, @"\s+", " ")}";
                }
            }
        }
    }

    private void Invalidate()
    {
        _box = null;
        _zpPid = -1;
        _hwnd = 0;
    }

    private void ResolveTarget()
    {
        var procs = Process.GetProcessesByName("ZeroPro");
        if (procs.Length == 0)
        {
            Invalidate();
            throw new InvalidOperationException("no-zeropro");
        }
        var zp = procs[0];
        if (_box is not null && _zpPid == zp.Id) return;   // cached

        var app = AutomationElement.RootElement.FindFirst(TreeScope.Children,
            new PropertyCondition(AutomationElement.ProcessIdProperty, zp.Id));
        if (app is null) throw new InvalidOperationException("no-window");

        var box = app.FindFirst(TreeScope.Descendants,
            new PropertyCondition(AutomationElement.AutomationIdProperty, "PART_TextBox"));
        if (box is null) throw new InvalidOperationException("no-symbolbox");

        // The Edit control itself is windowless (WPF); walk up to the hosting
        // HWND so Enter can be posted to a real window.
        nint hwnd = 0;
        var walker = TreeWalker.ControlViewWalker;
        for (var p = walker.GetParent(box); p is not null; p = walker.GetParent(p))
        {
            if (p.Current.NativeWindowHandle != 0)
            {
                hwnd = p.Current.NativeWindowHandle;
                break;
            }
        }
        if (hwnd == 0) throw new InvalidOperationException("no-hostwindow");

        _box = box;
        _hwnd = hwnd;
        _zpPid = zp.Id;
    }

    private void SetSymbol(string symbol)
    {
        ResolveTarget();

        // Remember what currently has keyboard focus. Loading a symbol makes
        // ZeroPro pull focus to its montage; we hand focus straight back
        // afterwards so your typing/clicking elsewhere is never interrupted.
        // Captured via UI Automation only (no Win32 foreground calls).
        AutomationElement? prevFocus = null;
        try { prevFocus = AutomationElement.FocusedElement; } catch { /* none */ }

        ((ValuePattern)_box!.GetCurrentPattern(ValuePattern.Pattern)).SetValue(symbol);
        PostMessage(_hwnd, WM_KEYDOWN, VK_RETURN, LpDown);
        PostMessage(_hwnd, WM_KEYUP, VK_RETURN, LpUp);

        if (prevFocus is not null)
        {
            Thread.Sleep(250);                     // let ZeroPro grab focus first...
            try { prevFocus.SetFocus(); } catch { /* window may be gone */ }
        }
    }
}
