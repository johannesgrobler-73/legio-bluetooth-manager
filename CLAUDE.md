# Project: btflick (repo: legio-bluetooth-manager)

## Purpose
A Windows tray widget that reconnects Bluetooth audio devices in one click.
Built because a Denon Home 350 drops its link when it idles and Windows never
retries. Replaces an earlier attempt that drove the Settings UI via
`wscript.exe`, which was unstable by construction.

The source brief lives at `../widget_bluetooth/BRIEF.md`.

## Tech Stack
- Language: C# 12 on .NET 8
- UI: WPF, `H.NotifyIcon.Wpf` 2.3.2 for the tray icon
  (2.4.x targets .NET 10 only — do not upgrade without moving the TFM)
- Interop: P/Invoke against `bthprops.cpl` (BluetoothAPIs.h) plus a WinRT
  `DeviceWatcher` over association endpoints
- Target framework: `net8.0-windows10.0.19041.0` everywhere. The
  `10.0.19041.0` part is what unlocks the WinRT projection; do not drop it.
- Tests: xUnit. No test touches a radio.

## Project Structure
- `src/BtFlick.Core/`         Interop, model, services. No UI, no WPF reference.
- `src/BtFlick.App/`          WPF tray app and popup.
- `src/BtFlick.Diagnostics/`  `btflick-diag`, the Phase 0 standby diagnostic.
- `tests/BtFlick.Core.Tests/` Unit tests for Core and Diagnostics.
- `scripts/make-icons.py`     Regenerates the tray `.ico` files.
- `docs/`                     Architecture and diagnostic notes.

## Development Commands
- Build: `dotnet build BtFlick.sln`
- Test:  `dotnet test BtFlick.sln`
- Run:   `dotnet run --project src\BtFlick.App` (add `--show` to open the popup immediately)
- Publish: `dotnet publish src\BtFlick.App\BtFlick.App.csproj -c Release`
- Diagnostic: `dotnet run --project src\BtFlick.Diagnostics -- --help`
- Native call-chain probe: `... -- --device "Denon" --selftest --connect`
  (also `--lifecycle`, `--audio`, `--disconnect`)
- Icons: `python scripts\make-icons.py`

## Phase status
Phases 0, 1 and 3 are built and verified against real hardware.

**Phase 2 connect is blocked.** `BluetoothSetServiceState` — the mechanism the
brief specifies — cannot establish an A2DP link on Windows 11 26200. A2DP and
AVRCP are rejected with ERROR_INVALID_PARAMETER (87); every other audio GUID
reports 1060 (not installed). Disconnect works. WinRT RFCOMM and the audio
endpoint route were both tested and ruled out. Read
`docs/phase-2-findings.md` before touching this — the evidence is all there and
re-deriving it costs an hour. Do not paper over it by reporting success.

**Phase 4 (watchdog) is deliberately not built.** The brief gates its design on
what Phase 0 measures. `AppConfig.Watchdog` and `FavouriteEntry.Watchdog`
already persist, so it needs no config migration. Phase 0's verdict is also
untrustworthy until connect works, since it probes by connecting —
`StandbyVerdict` detects an all-rejected run and reports
`CONNECT MECHANISM UNAVAILABLE` rather than blaming the device.

## Conventions and gotchas
- A link mechanism returning `ERROR_SUCCESS` means the stack accepted the
  request, **not** that the link is up. Every operation must be confirmed by
  polling the radio, or the UI reports a silent no-op. The brief calls this out
  explicitly; `BluetoothConnectionService` is where it is handled, and it is also
  what lets an accepted-but-ineffective strategy fall through to the next one.
- `BluetoothSetServiceState` rejects a NULL radio handle with 87, unlike most of
  that API. It needs a handle from `BluetoothFindFirstRadio` — see `LocalRadios`.
- Connect mechanisms live behind `ILinkStrategy`. Adding a working one is a new
  class plus an entry in `BluetoothConnectionService.DefaultStrategies()`.
- The paired-device cache and the WinRT watcher disagree, routinely. The cache
  knows every paired device but its `fConnected` goes stale; the watcher is live
  but only mentions endpoints currently in range. `DeviceRegistry` merges them,
  and the watcher's view wins on connection state.
- `BD_ADDR` is packed little-endian into a `ulong`; `BluetoothAddress` is the
  only place that should know that.
- Popup placement must go through `Window.Left`/`Top` in DIPs, never a raw
  `SetWindowPos`. WPF re-asserts its own `Left`/`Top` on the next layout pass and
  silently undoes the native call.
- Never issue a Bluetooth inquiry (`fIssueInquiry`) for enumeration. It takes
  ~10s and can stall audio on an active link.
- `TreatWarningsAsErrors` is on in every project. Keep it that way.
- Commit style: Conventional Commits. Branch: `feature/short-description`.
- Never commit `.env`, `btflick.config.json`, or `btflick.log`.

## Environment Variables
None. Configuration is `btflick.config.json` next to the exe; see README.

## Notes
- No administrator rights are needed, at build or run time. Do not add anything
  that requires them.
- Out of scope for v1: pairing new devices, battery level, audio routing, and
  any settings UI beyond the JSON file.
- Startup failures are logged to `%LOCALAPPDATA%\btflick\btflick.log` — a tray
  app has nowhere else to report them.
