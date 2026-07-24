# TraderDash Bridge — the Windows app

Single-process .NET 8 WinForms tray app. See the [repo README](../README.md)
for what it does; this file covers the code and the build.

| File | Role |
|------|------|
| `Program.cs` | Entry point: preflight → launch ZeroPro → bridge → tray. |
| `Launcher.cs` | Starts ZeroPro / opens Trader Dash in Chrome (edit `ZeroProExe` here if your install path differs). |
| `Preflight.cs` | Self-heal: kills leftover bridge instances / port owners / legacy script hosts, removes the legacy Chrome force-install policy. |
| `BridgeServer.cs` | Loopback HTTP server for the extension (`/sym`, `/alive`, `/health`, `/dash-open`, `/status`, `/log`, `/shutdown`) on `127.0.0.1:39871`. |
| `ExtensionInstaller.cs` | Hands-free Web Store extension install via Chrome's external-extension registry key (skipped while any copy is installed). |
| `ZeroProWorker.cs` | Loads a symbol into ZeroPro via UI Automation `ValuePattern` + targeted `PostMessage` Enter, then restores your focus. |
| `ConnectWatcher.cs` | Presses ZeroPro's login CONNECT button once; never touches credentials. |
| `ChromeProbe.cs` | Read-only Chrome checks: is a Trader Dash tab open (title + tab-strip scan), is the extension installed (profile preferences). |
| `TrayAppContext.cs` | Tray icon + app lifetime (quit from the tray menu). |
| `StatusForm.cs` | Status window: six live status rows + log. DPI-safe container layout. |
| `Log.cs` | In-memory ring-buffer log (shown in the window and served at `/log`). |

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
the .NET 8 Desktop Runtime; pass `--self-contained true` for a runtime-free
but much larger exe.)

The status window's **Set up extension** button opens the extension's Chrome
Web Store page (fallback - the app normally installs the extension by itself
via `ExtensionInstaller.cs`).

`wt.ico` is embedded as the app icon and also copied to the output for the
tray icon.
