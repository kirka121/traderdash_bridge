using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows.Automation;

namespace TraderDashBridge;

/// <summary>
/// Read-only checks against the user's Chrome - never activates or touches it.
///
///   * IsDashTabOpen: is a Warrior Trading "Day Trade Dash" tab open? Works
///     even without the extension: checks Chrome window titles first (covers
///     the active tab, cheap), then the tab strip's TabItem names via UI
///     Automation (covers background tabs).
///   * IsExtensionInstalled: is our extension installed in any Chrome profile?
///     Looks for the extension's settings entry in the profile preference
///     files, so it works with no Warrior tab open at all.
/// </summary>
public static class ChromeProbe
{
    private static readonly Regex DashTitle =
        new(@"day trade dash|warrior ?trading|chatroom\.warriortrading", RegexOptions.IgnoreCase);

    public static bool IsDashTabOpen()
    {
        try
        {
            var windows = AutomationElement.RootElement.FindAll(TreeScope.Children,
                new PropertyCondition(AutomationElement.ClassNameProperty, "Chrome_WidgetWin_1"));

            foreach (AutomationElement w in windows)
                if (IsChrome(w) && DashTitle.IsMatch(w.Current.Name ?? "")) return true;

            foreach (AutomationElement w in windows)
            {
                if (!IsChrome(w)) continue;
                var tabs = w.FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.TabItem));
                foreach (AutomationElement t in tabs)
                    if (DashTitle.IsMatch(t.Current.Name ?? "")) return true;
            }
        }
        catch { /* UIA hiccup - report not-found this round */ }
        return false;
    }

    /// <summary>Chrome_WidgetWin_1 is shared by all Chromium apps; require chrome.exe.</summary>
    private static bool IsChrome(AutomationElement w)
    {
        try
        {
            using var p = Process.GetProcessById(w.Current.ProcessId);
            return p.ProcessName.Equals("chrome", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>Any copy of our extension - the Web Store build or the unpacked dev copy.</summary>
    public static bool IsExtensionInstalled() =>
        IsExtensionInstalled(BridgeServer.StoreExtId) || IsExtensionInstalled(BridgeServer.DevExtId);

    public static bool IsExtensionInstalled(string extId)
    {
        try
        {
            var userData = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                @"Google\Chrome\User Data");
            if (!Directory.Exists(userData)) return false;

            foreach (var profile in Directory.EnumerateDirectories(userData))
            {
                var name = Path.GetFileName(profile);
                if (name != "Default" && !name.StartsWith("Profile ", StringComparison.Ordinal)) continue;
                foreach (var pref in new[] { "Secure Preferences", "Preferences" })
                {
                    try
                    {
                        var path = Path.Combine(profile, pref);
                        if (File.Exists(path) && EntryLooksInstalled(File.ReadAllText(path), extId))
                            return true;
                    }
                    catch { /* locked mid-write - try next */ }
                }
            }
        }
        catch { /* no Chrome or no access */ }
        return false;
    }

    /// <summary>
    /// True when the prefs JSON has a REAL settings entry for our extension.
    /// After an uninstall Chrome can keep a stale EMPTY `"id":{}` entry, so
    /// finding the id isn't enough. An installed extension's entry is a large
    /// object (permissions, install time, ...) - measured 1.2 KB in practice,
    /// exactly {} when uninstalled - so any non-trivial object means installed.
    /// </summary>
    private static bool EntryLooksInstalled(string json, string extId)
    {
        var key = $"\"{extId}\":{{";
        var i = json.IndexOf(key, StringComparison.Ordinal);
        if (i < 0) return false;

        var start = i + key.Length - 1;            // at the entry's '{'
        int depth = 0;
        bool inStr = false, esc = false;
        for (var p = start; p < json.Length; p++)
        {
            var ch = json[p];
            if (esc) { esc = false; continue; }
            if (ch == '\\') { esc = true; continue; }
            if (ch == '"') { inStr = !inStr; continue; }
            if (inStr) continue;
            if (ch == '{') depth++;
            else if (ch == '}' && --depth == 0)
                return p - start > 20;             // {} and near-empty stubs -> not installed
        }
        return false;
    }
}
