using Microsoft.Win32;

namespace TraderDashBridge;

/// <summary>
/// Hands-free install of the Web Store extension via Chrome's "external
/// extension" registry key - the documented mechanism for installers. Chrome
/// picks the key up on its next launch, installs the extension from the Web
/// Store, and asks the user ONCE to enable it; afterwards updates flow from
/// the store automatically. Needs no admin rights and works on unmanaged
/// machines (force-install policies don't - Windows Chrome only honors those
/// on AD-joined / cloud-managed devices).
///
/// Skipped while any copy (store build or unpacked dev copy) is already
/// installed, so a dev machine never ends up with two HUDs.
/// </summary>
public static class ExtensionInstaller
{
    public const string StoreUrl =
        "https://chromewebstore.google.com/detail/traderdash-bridge/" + BridgeServer.StoreExtId;
    private const string UpdateUrl = "https://clients2.google.com/service/update2/crx";

    public static void EnsureRegistered()
    {
        try
        {
            if (ChromeProbe.IsExtensionInstalled()) return;
            using var key = Registry.CurrentUser.CreateSubKey(
                $@"Software\Google\Chrome\Extensions\{BridgeServer.StoreExtId}");
            if (key.GetValue("update_url") as string == UpdateUrl) return;   // registered; Chrome restart pending
            key.SetValue("update_url", UpdateUrl);
            Log.Info("Extension registered for install - Chrome adds it at its next restart (one-time 'Enable extension' prompt).");
        }
        catch { /* registry unavailable - the Set up extension button still works */ }
    }
}
