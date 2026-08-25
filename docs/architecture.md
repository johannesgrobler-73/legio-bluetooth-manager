# Architecture

## Shape

```
BtFlick.App              WPF tray app. Popup, hotkey, tray icon, config wiring.
  └── BtFlick.Core       Everything that talks to Bluetooth. No WPF reference.
BtFlick.Diagnostics      btflick-diag. Console, references Core.
```

Core has no UI dependency, which is what lets the diagnostic reuse the whole
device layer and lets the tests run without a radio.

## The two sources of truth

Windows exposes paired Bluetooth devices twice, and the two views disagree
routinely.

**The paired-device cache** (`BluetoothFindFirstDevice` / `BluetoothGetDeviceInfo`)
knows every paired device, its name, class and last-seen stamp. Its `fConnected`
flag goes stale. Reading it is a cache lookup, not a radio inquiry, so it costs
milliseconds and never disturbs an active link.

**The WinRT `DeviceWatcher`** over association endpoints is live and push-based —
it raises `Updated` the moment a link comes up or drops, which is why there is
nothing to poll. But it only ever mentions endpoints the radio can currently see.

`DeviceRegistry` merges them. The cache supplies identity, the watcher supplies
reachability and link state, and the watcher wins on connection state. This is
observable in practice: on startup the cache reported the Denon as connected and
the watcher corrected it to disconnected within the same second.

Never issue a radio inquiry (`fIssueInquiry`) for enumeration. It takes about ten
seconds and can stall audio on an active link.

## Device state

Five states, closed enum, resolved in `PairedDevice.GetState`:

| State | Condition |
|---|---|
| `Connecting` | An operation is in flight. Beats everything else. |
| `Connected` | The radio reports a link. |
| `OutOfRange` | Not present as an association endpoint. No action is offered. |
| `Asleep` | Enumerated, but unheard for longer than `AsleepAfter`, or never seen. |
| `Disconnected` | Enumerated and recently seen. |

Order matters. `OutOfRange` must beat a recent `LastSeen`, or a vanished endpoint
looks merely idle. A never-seen device is `Asleep` rather than `Disconnected`,
because "Disconnected" would overstate what is actually known.

`DeviceStateRules.AsleepAfter` defaults to 15 minutes and is provisional — it
should be set from Phase 0 data once connect works.

## Connecting

This is where the brief's assumption broke. Full evidence in
[phase-2-findings.md](phase-2-findings.md); the short version is that
`BluetoothSetServiceState` cannot establish an A2DP link on current Windows,
though it still disconnects one.

`ILinkStrategy` abstracts the mechanism. `BluetoothConnectionService` runs each
strategy in turn and **confirms every result against the radio** before calling
it a success.

That confirmation step is the important part, and it is what the brief asked for
when it said a click must show real success or failure rather than a silent
no-op. A native call returning `ERROR_SUCCESS` means the stack accepted the
request, not that the link is up — those are very different things, and the gap
between them is exactly where a sleeping device lives. Confirming also makes the
strategy chain safe: a mechanism that is accepted but ineffective falls through
to the next one instead of being mistaken for a win.

Adding a working connect mechanism is one new class implementing `ILinkStrategy`
and one entry in `DefaultStrategies()`.

## Threading

The watcher raises events on thread-pool threads. `DeviceRegistry` is guarded by
a lock and re-raises `DevicesChanged` on whatever thread it was called from;
`PopupViewModel` takes a `post` delegate so the app can marshal to the WPF
dispatcher while tests run everything inline.

Native calls that block for seconds run on `Task.Run`, never on the UI thread.
`BluetoothConnectionService` tracks in-flight addresses so a double-click cannot
start two connects.

`PopupViewModel.Rebuild` reconciles the three collections in place rather than
clearing and refilling them, so the popup does not flicker or lose focus every
time the watcher fires.

## Popup placement

Positioning is computed in physical pixels — the only coordinate space the cursor
and the monitor work area agree on — and then assigned to `Window.Left`/`Top` in
DIPs.

Do not use `SetWindowPos` here. WPF keeps its own copy of `Left`/`Top` and
re-asserts them on the next layout pass, which silently undoes the native call:
the first implementation did exactly that and the popup landed in the wrong
corner of the screen. `SizeToContent` also means `ActualHeight` is only correct
after a layout pass, so the window is parked off-screen, shown, and positioned on
the following dispatcher pass.

## Failure reporting

A tray app has nowhere to print a stack trace, so startup and dispatcher
exceptions go to `%LOCALAPPDATA%\btflick\btflick.log`. A corrupt config falls back
to defaults, leaves the user's file untouched, and says so in the popup. A hotkey
that is already taken is a warning, not a failure — the tray icon still works.
