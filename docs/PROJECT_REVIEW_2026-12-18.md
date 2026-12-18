# YATSS project review, December 18, 2026

## Release position

The public evaluation release is `v0.25.0-beta.3`. At review time the clean
`codex/bench-pulse-diagnostics` branch matched GitHub at `ef85cbd`, six commits
ahead of master (`27a67f8`) and nine beyond Beta 3. No issues or pull requests
were open. [CI run 46539733863](https://github.com/tekrantz57/YATSS/actions/runs/46539733863)
passed before the changes described below.

The Windows race board supports practice with selectable sensors, timed heats,
qualifying, lane rotation, Independent Groups, Combined Distance and Lap Finish.
There are simulated inputs, track calls, corrections, reruns, standings, archives,
backups and HTML/JSON/CSV reports. Development features such as Lap Finish,
Pico support and selective practice arming postdate the public release.

The shared controller provides checksummed communication, session identity,
per-lane timestamps, diagnostics and a five-second command watchdog. The host
keeps recovery records separately from best-effort diagnostic logs. Software
coverage is substantial. No production installation has been reported.

## Changes following the review

1. **Sequence gaps.** A missing frame can make several laps appear to be one
   timed lap. [LapRace](../YATSSWin/YATSS/LapRace.cs) now counts the next
   otherwise valid observed crossing once, records no duration and starts a
   fresh interval there. It preserves the previous best and keeps a gap pending
   across lockout or minimum-lap rejections. It never awards unseen laps.
   The crossing can still finish Lap Finish. Qualifying retains its distance
   and elapsed timestamp without using it for fastest lap or estimated pace.
   [Export schema 5](RACE_DATA_EXPORT.md) allows a null qualifying duration.
   CSV leaves the duration blank and marks it ineligible. HTML says Untimed.
   Consumers expecting a number for every qualifying lap must accept null.
2. **Clear Counts.** [Serial](../YATSSWin/YATSS/Serial.cs) uses the existing
   protocol-5 status acknowledgement as the boundary. It discards older reports
   and keeps the latest cumulative report per lane until the end marker.
   A successful clear reaches the UI before these reports. A failed clear
   discards them. This avoids losing the only report from a quiet lane.
   It does not explain why the Nano invoked an interrupt.
3. **C3 pulse fixture.** [The adapter](../YATSSPulseTest/C3RmtOutput.h) checks
   GPIO hold acquisition and release during preparation and shutdown. An error
   reports the pin, operation and return code and blocks further output until
   restart. A mode change clears readiness before shutdown. The pin may retain
   its previous level. Follow the [fixture guide](../YATSSPulseTest/README.md).

The production Nano mapping, debounce, ISR, filter default, database schema
and controller protocol are unchanged. No board was flashed.

## Validation record

The Windows Release source regression run passed, including the TCP simulator,
UI, recovery, racing, export and database checks. The runner intentionally
exercises a failing child and a hung child to test its reporting.
New cases exercise rejected edges across a gap, clean timing resumption,
rollover, reset, qualifying distance, Lap Finish and nullable export fields.
The TCP test places stale reports before the clear acknowledgement and
multiple cumulative reports on two lanes before the end marker, with no
later update on those lanes. A rejected clear must never become successful.

MSVC host tests passed with simulated failures on each of the four hold
operations and a successful restart of the output after normal shutdown.
The C3 sketch compiled for `esp32:esp32:esp32c3:CDCOnBoot=cdc` with the
installed 3.3.12 core. These are local tests. Packaged Wine regression,
real sensor traffic, relay commissioning and physical fault tests remain open.

## Nano investigation

Protocol lane 0 is the first displayed lane, red, on D2/GPIO5. During
diagnostics the controller counts CHANGE interrupt invocations and separately
accepts active levels subject to debounce. Normal capture uses FALLING.
Increasing debounce cannot remove raw ISR counts.

At the track, red reported false events with an adjacent car running, even
with both dead-strip wires disconnected from the bridge. Open inputs leave
the cause uncertain. One real crossing showed eight low pulses in about 31 ms.
The 50-second 100 kHz observation and five-second 1 MHz observation saw no D2
transitions. The latter was associated with three raw and zero accepted events.
Without a common timing reference, these observations cannot prove that the
same interval was measured or exclude pulses between samples. Retain the
original PulseView capture (`6.sr`) and serial log for comparison.

Direct C3 testing after the initial routing fix produced the expected 11, 11
and 50 edges. A later direct-input run produced 500 edges and 499 laps after
the baseline with no other-lane events. The conditioning circuit and adjacent
motor environment still need controlled comparisons.

### Next comparisons

Keep debounce at 60 ms. Use comparable durations, motor activity, wiring and
lane masks. Include a quiet control and known pulses at each configuration.

| Run | Configuration | Question |
| --- | --- | --- |
| A | D2/GPIO5, filter off | Can the fault be reproduced? |
| B | D2/GPIO5, fixed filter on | Do false counts drop while real crossings remain detectable? |
| C | A6/GPIO13, filter off, separate test mapping | Does the symptom follow the pin? |
| D | Direct C3 input following the fixture guide | Are known edges counted correctly? |
| E | Bridge and H11L1 conditioning restored | Does the conditioning path change the result? |

A6 is unused in the current Nano profile. Verify the actual harness first.
Avoid D3 given its earlier unreliable behavior. The filter experiment checks
for GPIO5 and must be disabled for the pin swap. See the
[Nano build and readback instructions](../YATSSMC/README.md#experimental-lane-0-glitch-filter).
Check for ENABLED after interrupt attachment in both normal and diagnostic
modes with lane 0 armed. Keep the production default off pending repeatable
benefit. Preserve a baseline binary and record the exact build and board core.

For every run save the command log, session start/stop, clear acknowledgement
and end marker, time range, analyzer rate, generated pulses, raw counts,
accepted counts and observed laps. Use a deliberate distinctive pulse pattern
visible to both instruments to align timelines. Test one event immediately
after clear followed by silence. Verify that its counts remain visible.

## Georgena ARM64 Wine

Earlier simulated runs on the UNO Q sometimes failed around 50–60 laps per
lane with Wine stack overflows followed by CoreCLR SuspendThread error 5.
One failure occurred without keyboard or window interaction. Different stacks
included layout, simulated input and logging. No single stack establishes the
cause. Older builds had exceeded 10,000 laps per lane.

Preserve `YATSS-win-arm64-024a24d.zip`, its self-contained .NET 10.0.15 runtime,
Wine 10.0 and the same simulated workload. The November 30 observation was
about 24 hours without a reported fault, with 14,000–19,000 laps per lane.
Only A has that result. Run each command in a shell with no inherited GC
overrides. Omitted settings use runtime defaults.

| Run | Launch command |
| --- | --- |
| A | `DOTNET_gcServer=0 DOTNET_gcConcurrent=0 taskset -c 0 wine YATSSWin.exe` |
| B | `DOTNET_gcServer=0 DOTNET_gcConcurrent=0 wine YATSSWin.exe` |
| C | `DOTNET_gcConcurrent=0 wine YATSSWin.exe` |
| D | `DOTNET_gcServer=0 wine YATSSWin.exe` |
| E | `wine YATSSWin.exe` |

Compare C and D individually with B. If B fails, repeat C and D with
`taskset -c 0` and compare each with A. Record duration, exact command,
lap counts, errors and logs in [Software validation](SOFTWARE_VALIDATION.md).
One successful run changing three settings cannot identify a cause.

## Commissioning and release decisions

| Target | Evidence and next work |
| --- | --- |
| Nano ESP32 | Direct input exercised. Resolve phantom counts and test interrupted DFU recovery. |
| ESP32-C5 N16R8 and C6 N4/N8 | Compile targets. Verify all lanes, board identity, capacity checks and interrupted updates. |
| UNO Q | First sensor and local update verified previously. Exercise remaining lanes, cold boot, supervisor and TCP recovery. |
| Pico 2 W | First sensor verified. Remaining lanes and relay operation need tests. |
| C3 Super Mini | Bench fixture only. Verify waveform widths independently. |

CI includes seven firmware targets, shared-source drift checks, Windows .NET,
MSVC and Linux native checks, fixture tests and mocked UNO Q helper tests.
Add an enabled-filter Nano build alongside the default. Record installed
Arduino library and core versions after the background tool updates and
compare builds with CI. The Android Studio update alone calls for no code change.

Prioritize the [commissioning checklist](COMMISSIONING_CHECKLIST.md) and
[relay checks](RELAY_WIRING.md) before track power. Exercise controller loss,
watchdog, physical resets and recovery with pending approvals and remaining
time on both Windows and Wine. Verify restored archives and independently
check standings after corrections, group rotations, reruns and track calls.
Confirm local Combined Distance rules and tie breaks with the venue owner.

The proposed next release is `0.30.0-beta.4`, subject to review. Resolve the
remaining reliability questions, run current packaged tests on Windows and
Wine, review known issues and fresh CI results, then merge and publish tested
packages. Keep beta status until physical acceptance. Defer new boards, sector
timing, remote flashing and expanded racing formats. Track actionable work in
[TODO](../TODO.md), test results in the validation guide and physical sign-off
in the commissioning checklist.
