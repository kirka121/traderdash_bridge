# TraderDash Bridge — native C# rebuild

Single-process .NET 8 rewrite of the Ruby + PowerShell version in the repo
root. One `TraderDashBridge.exe` now contains everything that used to be four
moving parts:

| Old piece | Now |
|-----------|-----|
| `start_trading.rb` (launcher) | `Program.cs` / `Launcher.cs` / `Preflight.cs` |
| `bridge.rb` (HTTP server + worker pipe) | `BridgeServer.cs` (in-process, no worker TCP link needed) |
| `zp_symbol_worker.ps1` (UIA worker) | `ZeroProWorker.cs` (in-process UI Automation) |
| `zp_connect.ps1` (CONNECT presser) | `ConnectWatcher.cs` |
| `gui.ps1` (tray + status window) | `TrayAppContext.cs` / `StatusForm.cs` |

The Chrome extension is unchanged and wire-compatible: the bridge still
listens on `http://127.0.0.1:39871` with the same endpoints (`/sym`, `/alive`,
`/health`, `/dash-open`, `/status`, `/log`, `/shutdown`, `/update.xml`,
`/extension.crx`).

## Build

Requires the .NET 8 SDK.

```
cd windows
dotnet build -c Release
```

## Publish the exe

```
dotnet publish -c Release
```

This drops a single-file `TraderDashBridge.exe` right here at the root of
this folder — double-click it to start trading. (Framework-dependent — needs
the .NET 8 Desktop Runtime, which is already installed; pass
`--self-contained true` for a runtime-free but much larger exe.)

The status window's **Set up extension** button uses an `extension\` folder
next to the exe if present, else falls back to the repo's
`..\chrome_extension`. `extension.crx` next to the exe is optional, only for
the self-hosted force-install feed.

`wt.ico` is embedded as the app icon and also copied to the output for the
tray icon.

## Behavior (unchanged from the Ruby version)

- Loads symbols into ZeroPro via UI Automation `ValuePattern` + a targeted
  `PostMessage` Enter — no focus steal, no synthetic global keystrokes, and it
  restores your previous focus afterwards.
- Presses ZeroPro's login **CONNECT** button once; never touches credentials.
- Skips opening Trader Dash if a tab (extension) is already pinging the bridge.
- Preflight cleanup kills leftover bridges/workers from a previous run or
  crash — including any still-running legacy Ruby/PowerShell version.
- Env-var toggles: `ZPB_NO_BROWSER`, `ZPB_NO_ZEROPRO`, `ZPB_NO_AUTOCONNECT`.
- Edit `Launcher.cs` if your ZeroPro install path differs
  (`C:\Program Files (x86)\TradeZero\ZeroPro v651\ZeroPro.exe`).