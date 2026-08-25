# Phase 0 — the standby diagnostic

## The question

The brief puts it plainly: if the device fully powers down its radio when it
sleeps, no software fix can reach it, and btflick can only reduce recovery from
about six clicks to one. If the radio stays connectable while "asleep", a
watchdog can close the loop entirely.

Phase 0 exists to answer that before Phase 4 gets built on an assumption.

> **Read [phase-2-findings.md](phase-2-findings.md) first.** The diagnostic
> probes by attempting a real connect, and connect does not currently work on
> this Windows build. Until that is fixed the tool will report
> `CONNECT MECHANISM UNAVAILABLE`, which is honest but not an answer to the
> standby question.

## Running it

```powershell
dotnet run --project src\BtFlick.Diagnostics -- --device "Denon" --interval 30m --duration 12h
```

Start it, leave the device alone, and go to bed. Interrupting with Ctrl+C still
prints the verdict and closes the CSV cleanly.

| Option | Meaning |
|---|---|
| `-d, --device <name\|address>` | Name substring or BD_ADDR. Defaults to every paired audio device. |
| `-i, --interval <dur>` | Gap between active probes. Default 30m, minimum 1m. |
| `--duration <dur>` | Total run length. Default 12h. |
| `-o, --out <path>` | CSV path. Default `standby-log.csv`. |
| `--no-probe` | Observe only. Never touches the device. |
| `--no-restore` | Leave the device connected after a successful probe. |
| `--selftest` | Report what each native call returns, then exit. |

Durations take `90s`, `30m`, `12h`, `1d`. A bare number means minutes.

## How it measures

Two things run at once.

**Passive observation.** A WinRT `DeviceWatcher` logs every appearance,
disappearance and connection-state change, with timestamps. This alone answers
"does the endpoint stay enumerated while the device is asleep?" and costs
nothing.

**Active probes.** Every `--interval`, if the device is not already connected,
the tool attempts a real connect and records the outcome, how long it took, and
crucially **how long the device had been idle beforehand**.

A probe perturbs what it measures — a successful connect resets the device's own
idle timer. That is why probes are spaced out, why the idle-before figure is
recorded per row rather than assumed, and why the connection is dropped again
afterwards unless `--no-restore` is passed.

The idle clock is seeded from the radio's own `stLastUsed`, so a device that was
already idle for two hours when the run starts is not treated as freshly active.

## Reading the verdict

Only probes that ran after at least **45 minutes** of idle count toward the
verdict; reconnecting after two minutes proves nothing about a sleeping radio.
At least two such probes are needed before any claim is made.

| Verdict | Meaning |
|---|---|
| `VIABLE` | ≥80% of long-idle probes succeeded. Build Phase 4 as designed, and set `DeviceStateRules.AsleepAfter` near the shortest idle that still recovered. |
| `PARTIAL` | 20–80%. Worth having, but it must not promise reliability. |
| `NOT VIABLE` | <20%. The radio stops answering. Do not build Phase 4 as designed. |
| `INCONCLUSIVE` | Fewer than two long-idle probes. Run longer. |
| `CONNECT MECHANISM UNAVAILABLE` | Every probe was refused by the local stack, so none reached the device. Says nothing about standby. |

That last one is deliberate. A probe the stack refuses never reaches the device,
and reporting it as `NOT VIABLE` would blame the speaker for a defect on this
machine — and would have killed the Phase 4 design on false evidence.

## The CSV

One row per event, flushed immediately so an overnight run that ends in a reboot
still leaves usable data.

```
timestamp,event,address,name,enumerated,connected,signal_dbm,
idle_before_s,outcome,probe_elapsed_ms,native_error
```

`event` is one of `baseline`, `observe`, `appeared`, `updated`, `disappeared`,
`probe`, `already-connected`. Timestamps are UTC in the file and local on screen.

## Diagnosing a failing connect

```powershell
dotnet run --project src\BtFlick.Diagnostics -- --device "Denon" --selftest --connect
```

Walks the native call chain one step at a time and reports what each returns —
struct sizes, radio handles, `BluetoothGetDeviceInfo`, then every candidate
service GUID. `--lifecycle` runs the full connect / hold / release / disconnect
experiment; `--audio` checks whether the audio endpoint route is available.
These are what produced [phase-2-findings.md](phase-2-findings.md).
