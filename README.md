# btflick

A Bluetooth quick-connect tray widget for Windows. One click, or one hotkey,
instead of Settings → Bluetooth → find device → Connect.

Built for a Denon Home 350 that drops its link whenever it idles out. Windows
treats that as a clean disconnect and never retries, so recovery is manual
every time.

This version does **not** drive the Settings UI. It talks to the Bluetooth
stack directly, so it cannot break on focus loss, timing, DPI, or a Settings
redesign.

## Status

| Phase | What it is | State |
|-------|------------|-------|
| 0 | Standby diagnostic — does the device stay reachable while asleep? | Built (`btflick-diag`) |
| 1 | Enumerate paired devices + live state via `DeviceWatcher` | Built, verified on hardware |
| 2 | Connect / disconnect | **Disconnect works. Connect is blocked** — see below |
| 3 | Tray icon, global hotkey, favourites persistence | Built, verified on hardware |
| 4 | Watchdog with bounded retry | **Not built** — gated on Phase 0 findings |

### Phase 2 is blocked, and it matters

The brief specifies `BluetoothSetServiceState` for connect and disconnect.
Measured against a real Denon Home 350 on Windows 11 26200, **it cannot
establish an A2DP link.** The A2DP and AVRCP service GUIDs are rejected with
`ERROR_INVALID_PARAMETER`; every other audio GUID reports itself as not
installed. Disconnect works fine.

Two substitutes were tested and also ruled out: a WinRT RFCOMM query raises an
ACL link but drops it after about six seconds, and the audio-endpoint route is
unavailable because Windows publishes no endpoint until the device is already
connected.

Connect therefore reports an honest failure rather than pretending to work. The
mechanism is abstracted behind `ILinkStrategy`, so adding a working one is a
single class and a single list entry — nothing else changes.

Full evidence, and the options for what to do next, in
[docs/phase-2-findings.md](docs/phase-2-findings.md). **This needs a decision
before Phase 4 is worth starting.**

Phase 4 is separately held back: the brief makes the watchdog design conditional
on what Phase 0 measures. And Phase 0's own verdict cannot be trusted until
connect works, since it probes by connecting — the tool detects this and says so
rather than blaming the speaker. See
[docs/phase-0-diagnostic.md](docs/phase-0-diagnostic.md).

## Requirements

- Windows 10 1809 or later
- .NET 8 SDK (to build). The published exe is self-contained and needs no runtime.
- No administrator rights, at build time or run time

## Build

```powershell
dotnet build BtFlick.sln
dotnet test BtFlick.sln
```

## Install

```powershell
.\scripts\install.ps1 -Launch
```

Publishes if needed, copies the exe to `%LOCALAPPDATA%\Programs\btflick`, and
creates a Desktop shortcut and a Startup shortcut. No admin rights, no MSI, no
registry — one file and two `.lnk`s, all inside your own profile.

The copy matters: a shortcut pointing into `bin\Release` breaks the first time
anyone runs `dotnet clean`, and it breaks *silently* — the icon stays on the
desktop and just stops working.

| Flag | Effect |
|---|---|
| `-NoStartup` | Don't launch at logon. |
| `-NoDesktop` | No Desktop shortcut. |
| `-InstallDir <path>` | Install somewhere else. |
| `-Launch` | Start btflick when done. |

The Startup shortcut uses the same name and folder as the tray menu's **Start
with Windows** toggle, so the two agree about whether autostart is on. Untick it
there, or delete the `.lnk`, to undo. Reinstalling never overwrites an existing
`btflick.config.json`.

## Publish a single exe

```powershell
dotnet publish src\BtFlick.App\BtFlick.App.csproj -c Release
```

One self-contained `btflick.exe`, about 75 MB, needing no runtime.

## Using it

- **Ctrl+Alt+B** (rebindable) or a left-click on the tray icon opens the popup
  at the cursor.
- The popup has three sections, top to bottom:
  1. **Connected** — hover a row to disconnect.
  2. **Favourites** — disconnected pinned devices, one click to connect. The
     row shows a spinner while connecting and reports the real outcome, including
     failures. On current Windows a connect will honestly report failure — see
     the Phase 2 note above.
  3. **Other paired devices** — collapsed. Click the star on a row to promote it
     to a favourite.
- Escape, or a click anywhere else, dismisses the popup.

Device rows show one of: `Connected`, `Connecting…`, `Disconnected`,
`Asleep · last seen 14:32`, or `Out of range`. Out-of-range devices offer no
action, because no action could work.

## Configuration

A JSON file next to the exe, `btflick.config.json`. There is no settings UI by
design. It is re-read every time the popup opens, so edits take effect without a
restart.

```json
{
  "hotkey": "Ctrl+Alt+B",
  "favourites": [
    { "address": "8C:A9:6F:1B:F1:5F", "name": "Denon Home 350", "watchdog": true }
  ],
  "asleepAfterMinutes": 15,
  "watchdog": { "maxAttempts": 3, "backoffSeconds": [10, 30, 50] }
}
```

- `hotkey` — any combination of `Ctrl`, `Alt`, `Shift`, `Win` plus one key. At
  least one modifier is required. If the gesture is already taken by another
  app, the tray icon still works and the popup says so.
- `asleepAfterMinutes` — how long a device may go unheard before it is shown as
  asleep rather than merely disconnected.
- `watchdog` — persisted but **not yet read by anything**. It exists so enabling
  Phase 4 needs no config migration.

A malformed config never stops the app starting; it falls back to defaults,
leaves your file untouched, and says so in the popup.

If something goes wrong before the tray icon appears, check
`%LOCALAPPDATA%\btflick\btflick.log`.

## Phase 0 diagnostic

```powershell
dotnet run --project src\BtFlick.Diagnostics -- --device "Denon" --interval 30m --duration 12h
```

Leave it overnight without touching the device. It logs every state change to
CSV and prints a verdict on whether the Phase 4 watchdog is worth building.
Full details in [docs/phase-0-diagnostic.md](docs/phase-0-diagnostic.md).

## Out of scope (v1)

Pairing new devices, battery level, audio routing, and any settings UI beyond
the JSON file.

## Layout

```
src/BtFlick.Core         Interop, device model, services. No UI.
src/BtFlick.Core/Diagnostics  Native call-chain probes used to produce the Phase 2 findings.
src/BtFlick.App          WPF tray app and popup.
src/BtFlick.Diagnostics  btflick-diag, the Phase 0 standby diagnostic.
tests/BtFlick.Core.Tests Unit tests. No radio required.
scripts/install.ps1      Installs the exe and creates the shortcuts.
scripts/make-icons.py    Regenerates the tray icons.
docs/                    Architecture and diagnostic notes.
```

## Licence

Private — all rights reserved.
