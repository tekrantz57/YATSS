# Race Reports and Data Exports

YATSS creates race artifacts when the final heat completes. The HTML report is
the primary human-readable result. Optional JSON and CSV exports preserve the
same scoring data for spreadsheets, custom reports, websites, and other tools.

Ordinary heat races may use Independent Groups. HTML lists starting groups;
JSON preserves `race.scheduling` and lane-ordered `race.groups`. Results CSV
includes `Scheduling` and `Group` alongside the global Heat number. Qualifying
does not add credit in ordinary races. See INDEPENDENT_HEAT_GROUPS.md.

Current-heat reruns retain discarded attempts in a separate audit: HTML summary,
full JSON `race.reruns`, and an additional `_reruns.csv` when CSV is enabled and
reruns exist. Ordinary results/laps/adjustments exclude voided attempts. See
[Current-heat reruns](HEAT_RERUNS.md) for the reason, data and eligibility rules.

For Combined Distance Racing, final artifacts wait for director confirmation
of every finishing fraction and any exact tie order. See
[Combined Distance Racing](COMBINED_DISTANCE.md) for its scoring and workflow.

## Configuration

Open `Configure` and use the `Race Reports` options:

- `Write JSON race archive` writes the complete, versioned machine-readable
  archive.
- `Write CSV data files` writes normalized tables for spreadsheet and script
  use.

Both options default to enabled and are persisted in the YATSS SQLite settings
database. They can be enabled independently. The HTML report is always written
and displayed when a race completes.

## Output Location and Names

Artifacts are written under:

```text
%USERPROFILE%\Documents\YATSS Race Reports
```

Every artifact from one race shares a timestamped basename and unique event ID:

```text
HeatRace_yyyyMMdd_HHmmss_<event-id>.html
HeatRace_yyyyMMdd_HHmmss_<event-id>.json
HeatRace_yyyyMMdd_HHmmss_<event-id>_results.csv
HeatRace_yyyyMMdd_HHmmss_<event-id>_laps.csv
HeatRace_yyyyMMdd_HHmmss_<event-id>_qualifying.csv
HeatRace_yyyyMMdd_HHmmss_<event-id>_adjustments.csv
```

Only the HTML race artifact is present when both optional exports are disabled.
A small `.yatss-export` completion receipt is also written for every event.
It is internal bundle metadata, not an optional JSON race archive. Disabling
JSON does not affect CSV, and disabling CSV does not affect JSON.

Combined Distance uses the prefix `CombinedDistance_` instead of `HeatRace_`
and adds `_distance.csv` and `_distance_confirmations.csv` when CSV is enabled.
Those tables preserve the official combined scores and distance confirmation
audit; the ordinary integer lap fields describe racing only.

## Interrupted Exports

Before writing, YATSS saves the event ID, report timestamp, absolute output
directory, and JSON/CSV choices in the active-event journal. A retry keeps that
plan even if Configure settings or the current date have changed. Different
events finishing in the same second cannot overwrite each other.

All enabled artifacts are staged alongside their destinations and flushed to
disk before publication. Each final file is replaced atomically: readers see
a complete old or new file, never a partially written destination. The bundle
is not a filesystem-wide transaction; a crash between replacements can leave
only some final files. The `.yatss-export` receipt is published last and lists
the event ID, timestamp, artifact names, and SHA-256 hashes. It is removed before
replacing an existing bundle so it cannot claim that a mixed bundle is complete.

Completion is recorded in the journal only after every artifact and receipt
has been published. The report viewer opens afterward; a viewer failure does
not undo successful exports. If saving the completion flag fails, recovery
repeats the export safely at the same filenames.

On export failure, fix the storage/access problem, restart YATSS, and choose
**Finish Exports** for the completed event. YATSS retries without starting a heat
or requiring controller traffic. Final distance approvals/tie decisions already
saved with an export plan are retained. Incomplete `.yatss-tmp` files left by a
crash are overwritten/cleaned on retry. Do not manually move or delete the
active-event journal to dismiss an export failure.

The guarantee is one stable set of output names with safe retries, not an
indivisible multi-file commit or a guarantee against storage-device failure.
Existing settings backups do not include pending event exports or their journal.

## Scoring Boundaries

The archive records accepted race-scoring information, not every controller
message:

- A lane's first practice or first-heat edge establishes its timing baseline
  and is not exported as a lap in the ordinary format. Combined Distance seeds
  its starting-line timing at race/qualifying start so the first full lap counts;
  a departure pulse below minimum lap time does not count.
- Accepted timed laps are exported individually.
- A counted lap without a duration is retained with a null/empty lap time.
- Laps rejected by minimum-time, raw-edge-lockout, sequence, or other validity
  checks are not race laps and remain documented in the serial log.
- Paused time and between-heat time are excluded from race elapsed timing.
- The first crossing after a lane rotation counts from the heat start but is
  marked ineligible for fastest-lap awards because it can represent a partial
  physical lap.
- Manual lap additions and subtractions change official totals but do not
  manufacture timing samples. They are exported as separate audit entries.

The serial log remains the source for raw frames, rejected edges, controller
diagnostics, and communication troubleshooting.

## HTML Report

The HTML report includes race settings, qualifying, finish order, fastest laps
by lane, heat details, and any manual lap corrections. The qualifying table
contains:

- Ranked position and racer
- Qualifying lane
- Configured and actual session duration
- Accepted-lap count
- Best qualifying lap
- Complete accepted qualifying-lap history

YATSS displays this report in an owned report window after completion. The
window can also open the HTML in the default browser or reveal it in File
Explorer.

## JSON Archive

The JSON file is the canonical lossless export of accepted race-scoring data.
Property names use camel case, times are numeric milliseconds unless documented
otherwise, and the file is UTF-8 without a byte-order mark.

### Top Level

| Property | Meaning |
| --- | --- |
| `schemaVersion` | Integer contract version. Current development exports use `5`. Earlier exports used `1` through `4`. |
| `applicationVersion` | YATSS assembly version that produced the archive. |
| `exportedAt` | ISO 8601 timestamp with UTC offset for archive creation. |
| `race` | Complete race-report object described below. |

Consumers should reject unsupported higher schema versions or ignore unknown
properties. YATSS will increment `schemaVersion` when an incompatible contract
change is introduced.

### Race Object

| Property | Meaning |
| --- | --- |
| `createdLocal` | Local date and time used for the artifact basename. |
| `raceName` | Configured race name; may be empty. |
| `heatLengthSeconds` | Configured active duration of each timed heat in whole seconds (1 through 86,400); zero for Lap Finish. Replaces `heatLengthMinutes` in schema 3. |
| `betweenHeatsSeconds` | Configured intermission duration. |
| `trackLengthFeet` | Configured physical track length. |
| `totalHeats` | Number of scheduled heats. |
| `laneNames` | Active physical lane names in zero-based lane order. |
| `laneColorArgb` | Active lane colors as signed .NET ARGB integers. |
| `qualifyingResults` | Ranked qualifying session records. |
| `racers` | Final standings and per-racer aggregate results. |
| `laneResults` | One aggregate result for each occupied lane in each heat. |
| `laps` | Every accepted heat-race lap record. |
| `manualAdjustments` | Ordered manual correction audit entries. |
| `notes` | Human-readable scoring notes. |
| `format` | Named format: `HeatRace`, `CombinedDistance`, or `LapFinish`. |
| `lapTarget` | Lap Finish target; zero for other formats. |
| `lapFinish` | Lap Finish winner's zero-based `winnerLaneIndex` and active `elapsedMilliseconds`; null until finished or for other formats. |
| `lapFinishStandings` | Lap Finish rows: `place`, `laneIndex`, `racerName`, `completedLaps`, nullable `lastCrossingElapsedMilliseconds`, and `winner`. Exact nonwinner ties share a place. Empty for other formats. |
| `distanceStandings` | Official Combined Distance standings, with event-local racer IDs and integer hundredths (empty for ordinary races). |
| `finalDistanceApprovals` | Race finishing confirmations keyed by event-local racer ID. |
| `finalTieOrderRecordedAt` | Timestamp of final Combined Distance ordering confirmation, or null. |

Combined Distance qualifying results also include `distance`,
`directorTieOrder`, and `directorTieRecordedAt`. Approval records retain completed
laps, estimated/approved partial hundredths, timestamp, reason, and computed
total hundredths. See the format guide for the complete distance CSV contract.

JSON `laneIndex` values are zero based. CSV files expose one-based
`LaneNumber` values for human-facing use.

Schema 4 appends `RaceFormat`, `LapTarget`, `RaceElapsedMilliseconds`,
`LastCrossingElapsedMilliseconds`, and `Winner` to results CSV rows. Lap Finish
rows leave `HeatLengthSeconds` empty; JSON sets both duration and intermission
to zero. Target/outcome CSV values are empty for other formats. The elapsed
value freezes at the winning crossing and excludes track calls. Last crossing
means last accepted counted crossing, not the initial baseline. The winner is
first by stream order even for identical timestamps; later frames are ignored.
See [Lap Finish](LAP_FINISH.md) for the complete first-version rules.

### Qualifying Result

| Property | Meaning |
| --- | --- |
| `racerName` | Racer who ran the session. |
| `originalOrder` | Zero-based order before qualifying. |
| `bestLapMilliseconds` | Fastest accepted lap, or null when none was set. |
| `laneIndex` | Zero-based physical qualifying lane. |
| `configuredDurationSeconds` | Requested session duration. |
| `elapsedMilliseconds` | Active qualifying time at completion, excluding track calls. |
| `laps` | Accepted qualifying laps in crossing order. |

Each qualifying lap contains `lapNumber`, `lapMilliseconds`, and
`sessionElapsedMilliseconds`. The elapsed value is measured as active time from
the start of that racer's qualifying session to the recorded crossing,
excluding track calls.

Starting with schema 5, a counted qualifying crossing after missing controller
frames has `lapMilliseconds: null`. Preserve its lap number and elapsed time
when computing distance. Exclude it from fastest laps and pace estimates.
Earlier numeric qualifying times remain valid. HTML labels the crossing
`Untimed`.

### Final Racer Result

Each item in `racers` contains `racerName`, `totalLaps`, `heatLaps`, and
`bestLapByLaneMilliseconds`. The array is sorted in final finishing order.
The heat-lap array uses zero-based array position for Heat 1, Heat 2, and so on.
The best-lap array uses zero-based physical lane position.

### Lane Result

Each item in `laneResults` contains `heatNumber`, `laneIndex`, `laneName`,
`racerName`, `heatLaps`, `totalLaps`, and `bestLapMilliseconds`. `totalLaps` is
that racer's cumulative total at the end of the recorded heat.

### Heat Lap

Each item in `laps` contains:

| Property | Meaning |
| --- | --- |
| `heatNumber` | One-based heat number. |
| `laneIndex` / `laneName` | Physical lane identity. |
| `racerName` | Racer assigned to the lane for that heat. |
| `lapNumberInHeat` | One-based accepted crossing number in that heat. |
| `racerTotalLapNumber` | Racer's cumulative lap number at that crossing, before later manual corrections. |
| `lapMilliseconds` | Measured duration, or null for an untimed counted crossing. |
| `raceElapsedMilliseconds` | Active race time at the crossing, excluding pauses and intermissions. |
| `fastestLapEligible` | Whether this timing sample may win a fastest-lap award. |

### Manual Adjustment

Each item in `manualAdjustments` contains the heat, lane, racer, signed `delta`,
`resultingTotalLaps`, active `raceElapsedMilliseconds`, and an ISO 8601
`recordedAt` timestamp. Multiple changes are retained separately, including a
later correction that reverses an earlier one.

## CSV Exports

CSV files use UTF-8 without a byte-order mark, invariant-culture numbers,
lowercase `true`/`false`, comma delimiters, and doubled quotes inside quoted
fields. Empty optional values are blank. A CSV with no applicable records still
contains its header row.

### Results CSV

One row is written for each occupied lane in each heat.

| Column | Meaning |
| --- | --- |
| `RaceName` | Configured race name. |
| `CreatedLocal` | ISO 8601 local race-report time. |
| `FinalPlace` | Racer's one-based final position. |
| `Heat` | One-based heat number. |
| `LaneNumber` / `LaneName` | One-based physical lane identity and configured name. |
| `Racer` | Racer assigned to that lane. |
| `HeatLaps` | Official laps credited during the heat, including manual corrections. |
| `TotalLaps` | Official cumulative total after the heat. |
| `BestLapMilliseconds` | Fastest eligible measured lap in that heat/lane, or blank. |
| `HeatLengthSeconds` | Configured heat duration in whole seconds; appended to the results CSV columns. |

### Laps CSV

One row is written for every accepted heat-race lap. Columns are `RaceName`,
`Heat`, `LaneNumber`, `LaneName`, `Racer`, `LapNumberInHeat`,
`RacerTotalLapNumber`, `LapMilliseconds`, `RaceElapsedMilliseconds`, and
`FastestLapEligible`.

Manual additions do not appear as fabricated rows in this file. Use the
adjustments CSV with the results CSV to audit how measured laps became official
totals.

### Qualifying CSV

One row is written for every accepted qualifying lap. An untimed crossing keeps
its lap number and elapsed time with blank `LapMilliseconds` and `IsBestLap=false`.
A qualifier with no counted crossing receives one row with blank lap fields. Columns are `RaceName`,
`Position`, `OriginalOrder`, `LaneNumber`, `LaneName`, `Racer`,
`ConfiguredDurationSeconds`, `ElapsedMilliseconds`, `LapNumber`,
`LapMilliseconds`, `SessionElapsedMilliseconds`, and `IsBestLap`.

`Position`, `OriginalOrder`, and `LaneNumber` are one based in CSV. When equal
lap times tie for the best time, every matching row has `IsBestLap=true`.

### Adjustments CSV

One row is written for each manual lap correction. Columns are `RaceName`,
`Heat`, `LaneNumber`, `LaneName`, `Racer`, `Delta`, `ResultingTotalLaps`,
`RaceElapsedMilliseconds`, and `RecordedAt`.

`Delta` is signed: positive values add laps and negative values subtract laps.
`RecordedAt` is an ISO 8601 timestamp with UTC offset.

## Schema Lifecycle

YATSS has no deployed installations at the time schema version 1 is introduced,
so this initial contract does not include migration or legacy-report behavior.
The `schemaVersion` field gives future consumers an explicit way to detect
contract changes once exported archives exist in normal use.
