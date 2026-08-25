# Phase 2 findings — connecting is not what the brief assumed

**Measured 25 August 2026, Windows 11 Pro 10.0.26200, one Intel radio, against a
real Denon Home 350 (`8C:A9:6F:1B:F1:5F`, class `0x2C0414`).**

## Summary

The brief specifies `BluetoothSetServiceState` for connect and disconnect.
**It cannot establish an A2DP link on this Windows build.** Disconnect works.
Connect does not, and no substitute found so far does either.

Everything else in Phases 1–3 is unaffected: enumeration, live state, the popup,
favourites and the hotkey all work against real hardware. What does not work is
the single call the Connect button depends on.

Reproduce any of this with:

```powershell
dotnet run --project src\BtFlick.Diagnostics -- --device "Denon" --selftest --connect
dotnet run --project src\BtFlick.Diagnostics -- --device "Denon" --selftest --lifecycle
dotnet run --project src\BtFlick.Diagnostics -- --device "Denon" --selftest --audio
```

## What was ruled out

### 1. `BluetoothSetServiceState` — rejected for A2DP

The call plumbing is correct: struct sizes match (`BLUETOOTH_DEVICE_INFO` is 560
bytes on x64), `BluetoothGetDeviceInfo` succeeds against both a NULL handle and
a real radio handle, and the device reports `authenticated=True remembered=True`.

One genuine bug was found and fixed along the way: `BluetoothSetServiceState`
rejects a NULL radio handle with `ERROR_INVALID_PARAMETER`, unlike most of that
API. It needs a handle from `BluetoothFindFirstRadio`. Fixing that did not change
the outcome.

Every audio service GUID, enable direction:

| Service | GUID | Result |
|---|---|---|
| Headset | `00001108` | 1060 — service not installed |
| AudioSource | `0000110A` | 1060 — service not installed |
| **AudioSink** | `0000110B` | **87 — ERROR_INVALID_PARAMETER** |
| **AVRemoteControl** | `0000110C` | **87 — ERROR_INVALID_PARAMETER** |
| AdvancedAudio | `0000110D` | 1060 — service not installed |
| **AVRemoteCtrlTarget** | `0000110E` | **87 — ERROR_INVALID_PARAMETER** |
| Handsfree | `0000111E` | 1060 — service not installed |
| HandsfreeAudioGw | `0000111F` | 1060 — service not installed |
| GenericAudio | `00001203` | 1060 — service not installed |

The 1060s are informative: they prove the call reaches the stack and that GUIDs
are being interpreted correctly. Only the three services the device actually
supports are rejected, and they are rejected with "invalid parameter" — the
signature of a code path Windows no longer supports rather than a mistake in how
it is being called.

`BluetoothSetServiceState` with `DISABLE` returns `ERROR_SUCCESS` for AudioSink
and AVRCP. Disconnect is fine.

### 2. WinRT RFCOMM query — raises a link, cannot hold it

`BluetoothDevice.FromBluetoothAddressAsync` then
`GetRfcommServicesAsync(Uncached)` does raise an ACL link. It is the only thing
observed to connect the device at all:

```
GetRfcommServicesAsync -> 0 service(s), status=Connected
  + 3s held   radio=True   winrt=Connected
  + 6s held   radio=False  winrt=Disconnected
  + 9s held   radio=False  winrt=Disconnected
```

It returns **0 services** — the Denon is A2DP only, which runs over L2CAP/AVDTP,
not RFCOMM. The link exists just long enough for the SDP query and then drops,
and holding the `BluetoothDevice` reference does not keep it up. This wakes a
device; it does not connect audio.

### 3. Audio endpoint activation — the endpoint does not exist yet

The theory was that opening the device's render endpoint would make Windows
bring up A2DP the way pressing play does. It cannot: while the device is
disconnected Windows publishes no endpoint for it.

```
-- 2 audio render endpoint(s) --
  'DELL P4317Q (4- HD Audio Driver for Display Audio)' enabled=True
  'Speakers (Realtek(R) Audio)' enabled=True
```

The endpoint is a consequence of the link, not a lever on it.

## What the code does about it

`ILinkStrategy` ([LinkStrategies.cs](../src/BtFlick.Core/Services/LinkStrategies.cs))
abstracts the mechanism. `BluetoothConnectionService` runs each strategy in turn
and **confirms every result against the radio** before calling it a success, so a
mechanism that is accepted but ineffective falls through to the next one instead
of being mistaken for a win. That confirmation step is what the brief demanded
("shows real success/failure, not a silent no-op") and it is what makes the chain
safe.

Today the chain is `ServiceStateLinkStrategy` then `RfcommAclLinkStrategy`.
Connect on this hardware therefore reports an honest failure rather than
pretending. Disconnect works.

**Adding a working mechanism is one new class and one list entry.** Nothing else
has to change.

## Open question for you

Connect needs a mechanism that is not yet identified. Options, roughly in
descending order of how much I would trust them:

1. **Find what Windows' own Connect button calls.** It plainly works, so a
   mechanism exists. It is likely an internal COM surface behind the Settings
   "Devices" page rather than anything in `BluetoothAPIs.h`. This is research,
   not a known answer — I do not want to guess at undocumented GUIDs and present
   it as fact.
2. **Hold the ACL link open by other means** and see whether Windows then starts
   A2DP itself. The RFCOMM probe suggests the link can be raised; the problem is
   keeping it. Worth one experiment.
3. **Accept a reduced v1.** Disconnect, live state, favourites and the hotkey all
   work. The popup would show state and offer disconnect, but connect would stay
   manual. This is a real drop in value — connecting is the whole point — so I
   would not choose it without your say-so.

This also feeds back into Phase 0. The standby diagnostic probes by attempting a
connect, so until connect works its verdict cannot be trusted: it will report
`NOT VIABLE` for reasons that have nothing to do with the device being asleep.
Fix connect before running it overnight.
