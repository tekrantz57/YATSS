# YATSS Pico 1, Pico 2 W and Radxa X4 controllers

**Existing X4 users:** the original Pico target now defaults to standalone
Pico 1 wiring. Always enable the X4 flag when rebuilding for the Radxa.
Both RP2040 boards accept the same UF2 family. Check the profile before wiring.

| Hardware | Arduino-Pico 6.3.1 board | YATSS_RADXA_X4 | Firmware profile |
| --- | --- | --- | --- |
| Standalone Pico 1 | Raspberry Pi Pico | 0 (default) | RASPBERRY_PI_PICO |
| Standalone Pico 2 W | Raspberry Pi Pico 2W | 0 (default) | RASPBERRY_PI_PICO_2_W |
| Radxa X4 | Raspberry Pi Pico | 1 | RADXA_X4_RP2040 |

## Standalone Pico 1 (RP2040)

Open `YATSSPico.ino`, select **Raspberry Pi Pico** in Earle Philhower's core
and use the default 2 MB flash and USB settings. Export the compiled binary
or build from the repository root with the following command.

```powershell
./tools/Build-PicoFirmware.ps1 -Target Pico1
```

With external wiring disconnected, hold BOOTSEL while plugging in the USB
data cable. Release BOOTSEL and copy `artifacts/Pico1/YATSS-Pico-1-RP2040.uf2`
to the Pico's RPI-RP2 drive. Flashing replaces existing firmware. After reboot
select the USB COM port in YATSS at 115200. Under Help > About YATSS verify
`RASPBERRY_PI_PICO` and the [standalone pin map](#pin-map). The reported
identity describes the firmware, not a physical board detection test.

With track power and relay hardware disconnected, try lane 1 in diagnostics.
Briefly connect GP0 (physical pin 1) through 1 kOhm to ground (pin 3)
and release. Check for activity only on the first lane.

Both PowerShell tools accept `-Target Pico1`, `Pico2W` (default) or `RadxaX4`.
The builder also accepts `-Target All`. For the optional off-only check, close
YATSS and run `./tools/Test-PicoConnection.ps1 -Port COM7 -Target Pico1`
with the actual port. It checks the selected profile and configured capacity.

## Radxa X4 onboard RP2040 (experimental)

Prefer `./tools/Build-PicoFirmware.ps1 -Target RadxaX4`. In Arduino IDE use a
separate sketch copy, select **Raspberry Pi Pico** and change
`#define YATSS_RADXA_X4 0` to `#define YATSS_RADXA_X4 1` in that copy.
Leave the default USB serial settings and use Sketch > Export Compiled Binary.
Selecting **Raspberry Pi Pico 2W** instead builds the original RP2350 wiring.
The two images are not interchangeable. The X4 profile reports
`RADXA_X4_RP2040` and the build's configured flash size, not a measured capacity.

```powershell
arduino-cli compile --fqbn rp2040:rp2040:rpipico --build-property compiler.cpp.extra_flags=-DYATSS_RADXA_X4=1 --output-dir artifacts/RadxaX4 YATSSPico
```

Use the [X4 40-pin header numbering](https://docs.radxa.com/en/x/x4/software/gpio),
not the separate connector numbering or a Pico board diagram.

| Display lane | Sensor GPIO | Header pin | Run output GPIO | Header pin |
| --- | --- | --- | --- | --- |
| 1 | GP4 | 7 | GP12 | 31 |
| 2 | GP5 | 11 | GP13 | 33 |
| 3 | GP6 | 13 | GP14 | 37 |
| 4 | GP7 | 29 | GP15 | 35 |
| 5 | GP8 | 21 | GP16 | 27 |
| 6 | GP9 | 24 | GP17 | 28 |
| 7 | GP10 | 23 | GP18 | 26 |
| 8 | GP11 | 19 | GP19 | 32 |

1. Flashing replaces the onboard RP2040 firmware. Save its original image
   or obtain a restore image first. Disconnect HATs, relays and track power.
2. On the running X4 press and release BOOTSEL. Copy only the RP2040 UF2
   to the new USB drive. It disappears as the controller restarts.
   See [Radxa flashing instructions](https://docs.radxa.com/en/x/x4/software/flash).
3. On the X4 select the new USB serial port in YATSS at 115200. Verify
   the profile and heartbeats. Keep track power disconnected.
4. In diagnostics briefly connect physical pin 7 to ground pin 9 through
   a 1 kΩ resistor and release. Look for lane 1 activity only. Inputs are
   active LOW with internal pull-ups. Use 3.3 V logic only. Outputs are
   active HIGH driver signals. Never drive relay coils directly.

The shared protocol, interrupts, diagnostics and watchdog are identical.
The following board-specific instructions refer to Pico 2 W only.

## Raspberry Pi Pico 2 W

Experimental Raspberry Pi Pico 2 W (RP2350, 4 MB flash) adapter, using exactly
the same `Controller/YatssController.h` and firmware version as ESP32 and UNO Q.
Only GPIO, ISR attachment, critical sections, USB serial, session entropy,
flash identification and reset are board-specific. It never counts laps.

Protocol, checksums, boot sessions, debounce, queues, diagnostics and the
five-second communication watchdog remain in the shared core. The adapter uses
a 32-slot queue, like ESP32, and timestamps in the sensor ISR. It uses only core
0; no Wi-Fi/Bluetooth application or second-core task is started. Normal capture
uses FALLING; diagnostics use CHANGE. SDK `get_rand_64()` supplies session IDs
in foreground code; these are stale-frame identifiers, not authentication keys.
RESET cuts outputs through the shared core and then reboots the RP2350.

## Arduino IDE and CLI

Use Earle Philhower's **Raspberry Pi Pico/RP2040/RP2350** Arduino core, pinned
to **6.3.1** for this adapter. This is not Arduino's Mbed RP2040 package.
Add this Additional Boards Manager URL in IDE preferences:

```text
https://github.com/earlephilhower/arduino-pico/releases/download/global/package_rp2040_index.json
```

Install that core and select **Raspberry Pi Pico 2W**. Open
`YATSSPico.ino`, retain default ARM architecture and USB stack/settings, and
compile/export the binary. Select the COM port after the first UF2 upload.
The sketch contains a generated shared-core copy, so IDE builds need no manual
library installation. Do not edit `src/YatssController`; synchronize from the
canonical source with `tools/Sync-ControllerCore.ps1`.

CLI installation and compile-only build:

```powershell
arduino-cli core update-index --additional-urls https://github.com/earlephilhower/arduino-pico/releases/download/global/package_rp2040_index.json
arduino-cli core install rp2040:rp2040@6.3.1 --additional-urls https://github.com/earlephilhower/arduino-pico/releases/download/global/package_rp2040_index.json
./tools/Build-PicoFirmware.ps1
```

The build script checks synchronization and the installed core version, writes
`artifacts/pico2w/YATSSPico.ino.uf2`, and prints its SHA-256. It does not flash.
The equivalent compile is:

```powershell
arduino-cli compile --fqbn rp2040:rp2040:rpipico2w --output-dir artifacts/pico2w YATSSPico
```

## First Upload and Connection

Leave sensors, relay drivers and track power disconnected for initial testing.
Hold BOOTSEL while connecting a micro-USB data cable. Check the drive's
`INFO_UF2.TXT` identifies RP2350, then copy this board's UF2 onto that drive.
It reboots and the drive disappears; a USB COM port should appear instead.
Do not copy it to an unrelated drive or upload an ESP32 image.

Select the new COM port in YATSS at 115200 baud, with simulated input disabled.
The existing app accepts protocol-5 identities without a board-specific scoring
path. Expect profile `RASPBERRY_PI_PICO_2_W`, 4,194,304 flash bytes, a nonzero
session and heartbeats. The startup HELLO can be missed before the port opens;
YATSS requests identity during its normal handshake. No wait-for-serial loop
blocks controller startup. Closing a terminal releases the port for YATSS.

With YATSS/Serial Monitor closed, an optional twelve-second connection check is:

```powershell
./tools/Test-PicoConnection.ps1 -Port COM7
```

Replace COM7 with the actual Pico port. It checks profile/flash/session,
checksums, heartbeats and OFF acknowledgement. It sends only PING, KEEPALIVE
and power-OFF commands, never energizing commands. This is not a GPIO test.

In-app Pico firmware updates and bundled Pico firmware packages are **not**
implemented. Use BOOTSEL/UF2 or Arduino IDE/CLI for now. Non-W Pico 2 and
third-party RP2350 boards are outside the current targets.

## Pin Map

This table applies to standalone Pico 1 and Pico 2 W only.

GP numbers below are GPIO identifiers, not physical header pin numbers. Hold
the board component-side up, USB connector at the top; verify against the
[official Pico 2 W pinout](https://pip.raspberrypi.com/categories/1088-raspberry-pi-pico-2-w).

| Lane | Sensor GPIO | Physical pin | Relay-control GPIO | Physical pin |
| --- | --- | --- | --- | --- |
| 1 | GP0 | 1 | GP8 | 11 |
| 2 | GP1 | 2 | GP9 | 12 |
| 3 | GP2 | 4 | GP10 | 14 |
| 4 | GP3 | 5 | GP11 | 15 |
| 5 | GP4 | 6 | GP12 | 16 |
| 6 | GP5 | 7 | GP13 | 17 |
| 7 | GP6 | 9 | GP14 | 19 |
| 8 | GP7 | 10 | GP15 | 20 |

3V3(OUT) is physical pin 36; ground includes pins 3, 8, 13, 18 and 38.
Inputs are active-low with internal pull-ups. Use the documented dead-strip
conditioning and verify external biasing/valid logic levels, including RP2350
input errata, before physical testing. GPIO is 3.3 V, not 5 V tolerant.

Outputs are LOW/off at setup and HIGH only when the corresponding shared-core
power bit is enabled, for normally open relay contacts and external low-side
drivers. Fit the external driver pulldowns described in
[relay wiring](../docs/RELAY_WIRING.md); software cannot set pin levels while
the chip is unpowered or before setup. Never connect relay coils, track power
or unconditioned dead strips directly to GPIO.

## Validation Limits

October 25 development firmware adds controller-side capture masks. The
earlier first-board/lane-1 checks below predate that change. New interrupt
selection and restoration require physical verification; see
[Practice sensor arming](../docs/PRACTICE_SENSOR_ARMING.md).

October 24, 2026 first-board check: compiled with Arduino-Pico 6.3.1, flashed
through the RP2350 BOOTSEL drive, and enumerated on this Windows machine as
COM27. The connection test passed with 14 checksummed frames, 12 heartbeats,
the expected profile/flash capacity, a nonzero session and power-OFF
acknowledgement. No power-ON commands were sent. The shared controller's 6,722
native checks also passed. Firmware uses 316,592 flash bytes and 71,480 RAM
bytes in this build. Port numbers and build sizes can change.

Later October 24, the user verified a physical lane 1 sensor on GP0 (header
pin 1): serial traffic was received and laps counted correctly in YATSS.
This is an end-to-end lane 1 functional pass, not a calibrated timing or
all-lane stress test. Lanes 2-8 and relay/power-output operation remain untested.

Compilation and the common-core tests do not establish Pico electrical safety
or sensor reliability. Verify all eight lanes, short pulses, bounce/debounce,
simultaneous edges, queue overflow, diagnostics transitions, reconnects and
boot-session changes using the physical board. Verify off-state through boot,
BOOTSEL, resets, unplugging, watchdog expiry and control-power loss/restoration.
USB writes and the foreground loop are not an independent hardware interlock.
The second-MCU pulse fixture proposed in TODO can provide repeatable stimuli.

References: [Arduino-Pico installation](https://arduino-pico.readthedocs.io/en/latest/install.html),
[Pico SDK high-level APIs](https://www.raspberrypi.com/documentation/pico-sdk/high_level.html),
[shared controller design](../docs/SHARED_CONTROLLER.md).
