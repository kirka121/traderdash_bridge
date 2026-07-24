# TraderDash Bridge — Trader Dash → ZeroPro symbol sync

Double-click one app in the morning; it boots your trading setup and keeps
**TradeZero ZeroPro**'s Depth-of-Market window on whatever symbol your chosen
**link color** shows in Warrior Trading **Day Trade Dash** — silently, without
stealing keyboard focus and without synthetic keystrokes (antivirus-safe).

```
Trader Dash (chosen link colour) ─▶ Chrome extension ─▶ 127.0.0.1:39871 (bridge)
                                                       ─▶ in-process UI Automation
                                                       ─▶ ZeroPro montage loads the symbol
```

Everything is one native **.NET 8** process — `TraderDashBridge.exe`, a tray
application with no console window. No Ruby, no PowerShell, no helper scripts.

## Repo layout

| Folder | Contents |
|--------|----------|
| [`windows/`](windows/) | The C# app (sources + build instructions + published `TraderDashBridge.exe`). |
| [`chrome_extension/`](chrome_extension/) | The Chrome extension (MV3): entry-gate automation, coloured HUD/picker, symbol watcher. Published on the [Chrome Web Store](https://chromewebstore.google.com/detail/traderdash-bridge/flifmbogfmhhiihgmahmipeifnaclmkc); `store_package/` is the store upload copy. |

## What the morning launch does

1. Launches **ZeroPro** (if needed) and presses its **CONNECT** button once it
   appears (you enter MFA if asked — the app waits and never types credentials).
2. Opens **Trader Dash** in Chrome — in parallel with ZeroPro, and only if a
   Trader Dash tab isn't already open (detected via the extension's ping *or*
   by scanning Chrome's tabs, so no duplicate tabs either way).
3. Auto-advances the entry screens — **Sign in** (once your password is
   autofilled) → Enter → Enter the Platform → Accept disclaimer — waiting
   through any login/MFA.
4. Runs the bridge in the tray.

## The status window

Opens on launch; the **X** hides it to the tray (double-click the tray icon to
bring it back; quit from the tray menu). It shows, live:

| Row | Values |
|-----|--------|
| **Bridge** | `online` (green) / `offline` (red) |
| **Chrome Extension** | `online` (green, dash tab connected) / `installed` (yellow, in Chrome but no dash tab) / `offline` (red, not installed — a **Set up extension** button appears) |
| **TraderDash** | `online` / `offline` — works even without the extension (Chrome tab scan) |
| **Order Entry App** | `online` / `offline` (ZeroPro process) |
| **Link color** | swatch + name of the link colour being synced |
| **Current symbol** | last symbol loaded into ZeroPro |

Symbol and link colour appear within ~2 seconds of the app starting — the
extension reports them with every ping, so nothing needs to happen on the web
page first.

## Choosing the link color

The HUD (bottom-left of Trader Dash) shows a **colored swatch** = the link color
being synced. **Click the swatch** to reveal all 9 Trader Dash link colors, pick
one, and it collapses back. Only symbol changes on widgets linked to *that*
color sync to ZeroPro. Your choice is remembered. (If no symbol widget is on the
chosen color, the HUD says "no linked quote".)

## Runs only when the app is running

The extension is **completely dormant unless `TraderDashBridge.exe` is running** —
open Warrior Trading without it and nothing is clicked or watched.

## First-time setup — automatic

The extension is published on the
[Chrome Web Store](https://chromewebstore.google.com/detail/traderdash-bridge/flifmbogfmhhiihgmahmipeifnaclmkc).
When `TraderDashBridge.exe` starts and no copy of the extension is present, it
registers the extension for install (Chrome's official installer mechanism —
no admin rights needed). At Chrome's next restart the extension is added
automatically; Chrome asks **once** to enable it, and from then on updates come
from the store silently.

Fallback: the status window's **Set up extension** button opens the store page
in your existing browser window — one click on **Add to Chrome** finishes it.

Developers can instead load `chrome_extension/` unpacked (`chrome://extensions`
→ Developer mode → Load unpacked); the app never double-installs the store
copy while any copy is present.

## Configuration / toggles

- **Env vars:** `ZPB_NO_BROWSER` (don't open Trader Dash), `ZPB_NO_ZEROPRO`
  (don't launch ZeroPro), `ZPB_NO_AUTOCONNECT` (don't press CONNECT).
- **ZeroPro path:** edit `Launcher.ZeroProExe` in
  [`windows/Launcher.cs`](windows/Launcher.cs) if your install differs.
- **Extension** (`chrome_extension/content.js`, `CFG`/`LINK_COLORS`): default
  colour, rescan interval.
- **Port:** `39871` (loopback HTTP, `BridgeServer.cs`) — never exposed to the
  network.

## Why it's focus-safe

Symbols are loaded via UI Automation `ValuePattern` on ZeroPro's symbol box
(`PART_TextBox`), committed with a **targeted `PostMessage` Enter** (never
activates ZeroPro), and your previous window's focus is **restored** right
after. It only reloads on an **actual symbol change**. No global keystrokes, no
Win32 foreground calls — so antivirus stays quiet. The Chrome checks (tab scan,
extension detection) are read-only and never touch the browser.

## Self-healing

Each launch clears any leftover bridge from a previous run or crash (and any
remnants of the legacy scripted version, including its Chrome force-install
policy), so a double-click always starts clean.

## Building

See [`windows/README.md`](windows/README.md) — `dotnet publish -c Release`
produces the single-file `windows/TraderDashBridge.exe`.

## Troubleshooting

- **No HUD in Trader Dash** — check `chrome://extensions` shows **TraderDash
  Bridge** enabled, and make sure `TraderDashBridge.exe` is running.
- **HUD "no linked quote"** — no symbol widget (e.g. Stock Quote) is on the
  chosen link color.
- The status window's live log shows every symbol load and connection event.
