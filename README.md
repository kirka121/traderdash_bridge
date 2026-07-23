# TraderDash Bridge — Trader Dash → ZeroPro symbol sync

Double-click one app in the morning; it boots your trading setup and keeps
**TradeZero ZeroPro**'s Depth-of-Market window on whatever symbol your chosen
**link color** shows in Warrior Trading **Day Trade Dash** — silently, without
stealing keyboard focus and without synthetic keystrokes (antivirus-safe).

```
Trader Dash (chosen link colour) ─▶ Chrome extension ─▶ 127.0.0.1:39871 (bridge)
                                                       ─▶ PowerShell UI-Automation worker
                                                       ─▶ ZeroPro montage loads the symbol
```

`TraderDashBridge.exe` runs as a **tray application** — no console window. A tray
icon appears near the clock:
- **Double-click it** (or right-click → *Show status window*) for a window with
  the bridge / ZeroPro / Trader Dash state, the current symbol, and a live log.
- **Right-click → Quit** stops everything.

## What the morning launch does

1. Launches **ZeroPro** (if needed) and presses its **CONNECT** button (you enter
   MFA if asked — the app waits and never types credentials).
2. Opens **Trader Dash** in Chrome — **in parallel** with ZeroPro, and only if a
   Trader Dash tab isn't already open (no duplicate tabs).
3. Auto-advances the entry screens — **Sign in** (`/no-access/`, once your password
   is autofilled) → Enter → Enter the Platform → Accept disclaimer — waiting through
   any login/MFA.
4. Starts the bridge (in the tray).

## Choosing the link color

The HUD (bottom-left of Trader Dash) shows a **colored swatch** = the link color
being synced. **Click the swatch** to reveal all 9 Trader Dash link colors, pick
one, and it collapses back. Only symbol changes on widgets linked to *that* color
sync to ZeroPro. Your choice is remembered. (If no symbol widget is on the chosen
color, the HUD says "no linked quote".)

## Runs only when the app is running

The extension is **completely dormant unless `TraderDashBridge.exe` is running** —
open Warrior Trading without it and nothing is clicked or watched.

## Files (all bundled inside the .exe)

| File | Role |
|------|------|
| `TraderDashBridge.exe` | The double-click launcher (tray app; Ruby bundled). |
| `start_trading.rb` | Launcher source. |
| `bridge.rb` | HTTP server for the extension ⇄ TCP link to the worker; serves status/log. |
| `zp_symbol_worker.ps1` | UI-Automation worker that loads symbols into ZeroPro (and restores your focus). |
| `zp_connect.ps1` | Presses ZeroPro's login CONNECT button once. |
| `gui.ps1` | Tray icon + status window. |
| `extension/` | Chrome extension (MV3): entry-gate automation + coloured HUD/picker + symbol watcher. |

## First-time setup (once)

1. Open `chrome://extensions` and turn on **Developer mode** (top-right).
2. Click **Load unpacked** and select the `extension` folder next to `TraderDashBridge.exe`
   (the tray app's **Set up extension** button opens this page and copies the path for you).
3. Reload Trader Dash — the HUD appears bottom-left.

## Configuration / toggles

- **Launcher env vars:** `ZPB_NO_BROWSER`, `ZPB_NO_ZEROPRO`, `ZPB_NO_AUTOCONNECT`.
- **Extension** (`extension/content.js`, `CFG`/`LINK_COLORS`): default colour, rescan interval.
- **Ports** (`bridge.rb`): `PORT` 39871 (HTTP), `WORKER_PORT` 39872 (internal).

## Why it's focus-safe

The worker sets ZeroPro's symbol box (`PART_TextBox`) via UI-Automation
`ValuePattern`, commits with a **targeted `PostMessage` Enter** (never activates
ZeroPro), and **restores your previous window's focus** right after. It only
reloads on an **actual symbol change**. No global keystrokes, no Win32 foreground
calls — so antivirus stays quiet.

## Self-healing

Each launch clears any leftover bridge/worker from a previous run or crash, so a
double-click always starts clean.

## Troubleshooting

- **No HUD in Trader Dash** — check `chrome://extensions` shows **TraderDash Bridge**
  enabled, and make sure `TraderDashBridge.exe` is running.
- **HUD "no linked quote"** — no symbol widget (e.g. Stock Quote) is on the chosen link color.
- Open the tray's **status window** to see the live log and state.
