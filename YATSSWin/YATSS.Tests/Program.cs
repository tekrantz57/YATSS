using YATSS;
using System.Text.Json;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Net;
using System.Net.Sockets;
using System.Text;
using Microsoft.Data.Sqlite;

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}

if (args.Length > 0 && args[0] == "--validation")
{
    if (args.Length is < 2 or > 3 || (args.Length == 3 && (!int.TryParse(args[2], out int seconds) || seconds is < 30 or > 3600)))
        throw new ArgumentException("Usage: --validation <results-directory> [suite-timeout-seconds:30..3600]");
    Environment.ExitCode = RegressionRunner.Run(args[1], args.Length == 3 ? int.Parse(args[2]) : 600);
    return;
}
TestWorkspace.Initialize();
if (args.Length == 1 && args[0] == "--tcp-test-ui") { TcpSimulatorTests.RunUi(); return; }
if (args.Length == 2 && args[0] == "--regression-suite" && RegressionRunner.RunSuite(args[1])) return;
if (args.Contains("--recovery-crash-fixture")) { RecoveryTests.CrashFixture(args[1]); return; }
if (args.Contains("--export-crash-fixture")) { ExportRecoveryTests.CrashFixture(args[1], int.Parse(args[2])); return; }
if (args.Contains("--recovery-ui")) { RecoveryTests.RunUi(); return; }
if (args.Contains("--distance-ui")) { DistanceUiTests.Run(); return; }
if (args.Contains("--rerun-ui-check")) { RerunTests.CheckUi(args[1]); return; }
if (args.Contains("--support-ui-check")) { SupportTests.CheckUi(args[1]); return; }
if (args.Contains("--archives-ui-check")) { ArchiveTests.CheckUi(args[1]); return; }
if (!args.Contains("--regression-suite"))
{
    ValidationRunnerTests.Run();
    ArchiveTests.Run();
    UnoQUpdateTests.Run();
    TimingSessionTests.Run();
    TcpSimulatorTests.Run();
    SupportTests.Run(); GroupedHeatTests.Run(); RecoveryTests.Run(); HeatDurationTests.Run();
    RerunTests.Run(); ExportRecoveryTests.Run(); LapFinishTests.Run();
}
bool originalSpeechEnabled = SpeechAnnouncer.Enabled;
if (!args.Contains("--regression-suite")) DistanceTests.Run();
SpeechBackendMode originalSpeechBackend = SpeechAnnouncer.BackendMode;
try
{
    List<int> countdownEvents = new();
    using ManualResetEventSlim goStarted = new(false);
    SpeechAnnouncer.Enabled = false;
    SpeechAnnouncer.BackendMode = SpeechBackendMode.None;
    SpeechAnnouncer.SpeakCountdownAsync(
        "",
        step => countdownEvents.Add(step),
        () =>
        {
            countdownEvents.Add(4);
            goStarted.Set();
        });

    Assert(goStarted.Wait(TimeSpan.FromSeconds(5)), "silent countdown should reach the start callback");
    Assert(countdownEvents.SequenceEqual(new[] { 1, 2, 3, 4 }),
        "countdown should show three lights before starting at Let's go");
}
finally
{
    SpeechAnnouncer.Enabled = originalSpeechEnabled;
    SpeechAnnouncer.BackendMode = originalSpeechBackend;
}

Assert(Serial.GetBetweenHeatsAnnouncements(59).Count == 0,
    "intermissions under one minute should not schedule time announcements");
Assert(Serial.GetBetweenHeatsAnnouncements(60).SequenceEqual(new[]
{
    (60, TimeSpan.Zero),
    (30, TimeSpan.FromSeconds(30)),
    (15, TimeSpan.FromSeconds(45))
}), "one-minute intermissions should announce at 60, 30, and 15 seconds remaining");
Assert(Serial.GetBetweenHeatsAnnouncements(90).SequenceEqual(new[]
{
    (60, TimeSpan.FromSeconds(30)),
    (30, TimeSpan.FromSeconds(60)),
    (15, TimeSpan.FromSeconds(75))
}), "longer intermissions should schedule announcements from their start time");

string encodedEdge = LapProtocolParser.EncodeFrame("EDGE:3:42:12345");
LapProtocolMessage edge = LapProtocolParser.Parse(encodedEdge);
Assert(edge.Kind == LapProtocolMessageKind.Edge, "checksummed EDGE should parse");
Assert(edge.Edge is { LaneIndex: 3, Sequence: 42, TimestampMillis: 12345 }, "EDGE fields should parse");

LapProtocolMessage corrupt = LapProtocolParser.Parse("EDGE:3:42:12345*00");
Assert(corrupt.Kind == LapProtocolMessageKind.Invalid, "bad checksum should be rejected");

LapProtocolMessage boot = LapProtocolParser.Parse(LapProtocolParser.EncodeFrame("HELLO:YATSSMC:2:8"));
Assert(boot.Kind == LapProtocolMessageKind.Hello, "HELLO should parse");
Assert(boot.ControllerIdentity is { ProtocolVersion: 2, LaneCount: 8, HasBoardProfile: false },
    "legacy HELLO should retain protocol and lane count without claiming a board identity");

LapProtocolMessage identifiedBoot = LapProtocolParser.Parse(LapProtocolParser.EncodeFrame(
    "HELLO:YATSSMC:3:8:ESP32_C6_DEVKITC1:0.20.0-beta.2"));
Assert(identifiedBoot.ControllerIdentity is
    {
        ProtocolVersion: 3,
        LaneCount: 8,
        BoardProfile: "ESP32_C6_DEVKITC1",
        FirmwareVersion: "0.20.0-beta.2"
    }, "protocol-v3 HELLO should identify board and firmware");

LapProtocolMessage capacityBoot = LapProtocolParser.Parse(LapProtocolParser.EncodeFrame(
    "HELLO:YATSSMC:4:8:ESP32_C6_DEVKITC1:0.20.0-beta.2:4194304"));
Assert(capacityBoot.ControllerIdentity is
    {
        ProtocolVersion: 4,
        FlashCapacityBytes: 4194304
    }, "protocol-v4 HELLO should report runtime flash capacity");

ControllerIdentity unoQIdentity = LapProtocolParser.Parse(LapProtocolParser.EncodeFrame(
    "HELLO:YATSSMC:4:8:ARDUINO_UNO_Q_STM32U585:0.20.0-beta.2:2097152")).ControllerIdentity!;
Assert(
    ControllerFirmwareUpdatePolicy.RequiresUnoQAppLab(ControllerEndpoint.UnoQ, null),
    "the configured UNO Q endpoint should require App Lab even before identification");
Assert(
    ControllerFirmwareUpdatePolicy.RequiresUnoQAppLab("TCP:localhost:45991", unoQIdentity),
    "an identified UNO Q should require App Lab regardless of endpoint spelling");
Assert(
    !ControllerFirmwareUpdatePolicy.RequiresUnoQAppLab("COM9", capacityBoot.ControllerIdentity),
    "supported USB controllers should continue through the in-app firmware updater");

LapProtocolMessage c5Boot = LapProtocolParser.Parse(LapProtocolParser.EncodeFrame(
    "HELLO:YATSSMC:4:8:ESP32_C5_WAVESHARE_WIFI6_N16R8:0.20.0-beta.2:16777216"));
Assert(c5Boot.ControllerIdentity is
    {
        ProtocolVersion: 4,
        LaneCount: 8,
        BoardProfile: "ESP32_C5_WAVESHARE_WIFI6_N16R8",
        FlashCapacityBytes: 16777216
    }, "protocol-v4 HELLO should identify the Waveshare C5 N16R8");

if (string.Equals(
        Environment.GetEnvironmentVariable("YATSS_TEST_OFFICIAL_DOWNLOADS"),
        "1",
        StringComparison.Ordinal))
{
    string downloadTestDirectory = Path.Combine(
        Path.GetTempPath(),
        "YATSS.Tests",
        Guid.NewGuid().ToString("N"));
    try
    {
        string downloadedDfuUtil = await DfuToolProvider.DownloadOfficialDfuUtilAsync(
            localApplicationData: downloadTestDirectory);
        Assert(File.Exists(downloadedDfuUtil) && new FileInfo(downloadedDfuUtil).Length > 0,
            "official Arduino DFU utility should download, verify, and extract");
    }
    finally
    {
        if (Directory.Exists(downloadTestDirectory))
        {
            Directory.Delete(downloadTestDirectory, recursive: true);
        }
    }
}

using (TcpListener speechListener = new(IPAddress.Loopback, 0))
{
    speechListener.Start();
    int speechPort = ((IPEndPoint)speechListener.LocalEndpoint).Port;
    Task speechServer = Task.Run(async () =>
    {
        for (int requestNumber = 0; requestNumber < 4; requestNumber++)
        {
            using TcpClient connection = await speechListener.AcceptTcpClientAsync();
            using NetworkStream stream = connection.GetStream();
            using StreamReader reader = new(stream, Encoding.UTF8, leaveOpen: true);
            using StreamWriter writer = new(stream, new UTF8Encoding(false), leaveOpen: true)
            {
                AutoFlush = true,
                NewLine = "\n"
            };
            using JsonDocument request = JsonDocument.Parse((await reader.ReadLineAsync())!);
            string command = request.RootElement.GetProperty("command").GetString()!;
            if (command == "ping")
            {
                await writer.WriteLineAsync("{\"ok\":true}");
            }
            else if (command == "voices")
            {
                await writer.WriteLineAsync("{\"ok\":true,\"voices\":[\"en-us\",\"en-gb\"]}");
            }
            else if (command == "warmup")
            {
                Assert(request.RootElement.GetProperty("voice").GetString() == "en-us",
                    "speech client should preserve the warm-up voice");
                await writer.WriteLineAsync("{\"ok\":true}");
            }
            else
            {
                Assert(command == "speak", "Linux speech client should send a speak command");
                Assert(request.RootElement.GetProperty("text").GetString() == "Green flag",
                    "Linux speech client should preserve announcement text");
                await writer.WriteLineAsync("{\"ok\":true}");
            }
        }
    });

    SpeechHelperClient speechClient = new(speechPort);
    Assert(speechClient.Ping(), "speech client should ping a running helper");
    Assert(speechClient.GetVoices().SequenceEqual(new[] { "en-gb", "en-us" }),
        "Linux speech client should discover and sort helper voices");
    speechClient.WarmUp("en-us");
    speechClient.Speak("Green flag", "en-us", 2);
    await speechServer;
}

if (string.Equals(
        Environment.GetEnvironmentVariable("YATSS_TEST_PIPER"),
        "1",
        StringComparison.Ordinal))
{
    using PiperSpeechBackend piper = PiperSpeechBackend.TryCreate()
        ?? throw new InvalidOperationException("Piper backend should start with an installed voice");
    IReadOnlyList<string> voices = piper.GetVoices();
    Assert(voices.Contains("en_US-lessac-medium", StringComparer.OrdinalIgnoreCase),
        "Piper backend should discover the installed Lessac voice");
    piper.WarmUp("en_US-lessac-medium");
    piper.Speak("YATSS Piper integration test", "en_US-lessac-medium", null);
}

string firmwarePackageTestDirectory = Path.Combine(
    Path.GetTempPath(),
    "YATSS.Tests",
    Guid.NewGuid().ToString("N"));
try
{
    Directory.CreateDirectory(firmwarePackageTestDirectory);
    byte[] testImage = new byte[4 * 1024 * 1024];
    for (int index = 0; index < 256; index++)
    {
        testImage[index * 4096] = (byte)index;
    }
    string imageName = "test-c6.bin";
    string packagePath = Path.Combine(firmwarePackageTestDirectory, "test.yatssfw");
    ControllerFirmwareManifest manifest = new(
        FormatVersion: ControllerFirmwarePackage.CurrentFormatVersion,
        Product: "YATSSMC",
        FirmwareVersion: "test-version",
        BoardProfile: ControllerFirmwarePackage.Esp32C6BoardProfile,
        BoardDisplayName: "ESP32-C6-DevKitC-1 N4",
        Chip: "esp32c6",
        UploaderBackend: "esptool",
        ArduinoFqbn: "esp32:esp32:esp32c6:FlashSize=4M,PartitionScheme=default",
        ArduinoCoreVersion: "test-core",
        ImageFile: imageName,
        ImageSizeBytes: testImage.Length,
        FlashOffset: 0,
        Sha256: Convert.ToHexString(SHA256.HashData(testImage)),
        FlashCapacityBytes: 4 * 1024 * 1024);
    using (ZipArchive archive = ZipFile.Open(packagePath, ZipArchiveMode.Create))
    {
        using (Stream manifestStream = archive.CreateEntry("manifest.json").Open())
        {
            JsonSerializer.Serialize(manifestStream, manifest);
        }
        using Stream imageStream = archive.CreateEntry(imageName).Open();
        imageStream.Write(testImage);
    }

    ControllerFirmwarePackage loadedPackage = ControllerFirmwarePackage.Load(packagePath);
    Assert(loadedPackage.ImageBytes.SequenceEqual(testImage),
        "firmware package should retain an image that matches its manifest hash");
    Assert(loadedPackage.Matches(identifiedBoot.ControllerIdentity!),
        "legacy firmware identity should match the controller board profile before probing");
    Assert(loadedPackage.Matches(capacityBoot.ControllerIdentity!),
        "N4 package should match an N4 protocol-v4 controller");
    Assert(!loadedPackage.Matches(new ControllerIdentity(
            4,
            8,
            ControllerFirmwarePackage.Esp32C6BoardProfile,
            "test-version",
            8 * 1024 * 1024)),
        "N4 package should not match an N8 protocol-v4 controller");

    IReadOnlyList<string> flashArguments = Esp32FirmwareFlasher.CreateFlashArguments(
        "esp32c6",
        "COM9",
        "firmware.bin");
    Assert(flashArguments.Contains("esp32c6") && flashArguments.TakeLast(2).SequenceEqual(new[] { "0x0", "firmware.bin" }),
        "C6 flasher should enforce the chip and merged-image offset");
    Assert(Esp32FirmwareFlasher.ParseFlashCapacity(new[] { "Detected flash size: 4MB" }) == 4 * 1024 * 1024,
        "C6 probe should parse an N4 capacity");
    Assert(Esp32FirmwareFlasher.ParseFlashCapacity(new[] { "Flash size: 8 MB" }) == 8 * 1024 * 1024,
        "C6 probe should parse an N8 capacity with optional spacing");
    Assert(EspToolProvider.GetCachedEspToolPath("C:\\LocalData").EndsWith(
        $"YATSS\\Tools\\esptool\\{EspToolProvider.OfficialVersion}\\esptool.exe",
        StringComparison.OrdinalIgnoreCase),
        "official uploader should be cached outside the YATSS installation");

    byte[] c5Image = new byte[16 * 1024 * 1024];
    string c5ImageName = "test-c5.bin";
    string c5PackagePath = Path.Combine(firmwarePackageTestDirectory, "test-c5.yatssfw");
    ControllerFirmwareManifest c5Manifest = new(
        FormatVersion: ControllerFirmwarePackage.CurrentFormatVersion,
        Product: "YATSSMC",
        FirmwareVersion: "test-version",
        BoardProfile: ControllerFirmwarePackage.Esp32C5WaveshareBoardProfile,
        BoardDisplayName: "Waveshare ESP32-C5-WIFI6-KIT N16R8",
        Chip: "esp32c5",
        UploaderBackend: "esptool",
        ArduinoFqbn: "esp32:esp32:esp32c5:FlashSize=16M,PartitionScheme=fatflash,PSRAM=enabled",
        ArduinoCoreVersion: "test-core",
        ImageFile: c5ImageName,
        ImageSizeBytes: c5Image.Length,
        FlashOffset: 0,
        Sha256: Convert.ToHexString(SHA256.HashData(c5Image)),
        FlashCapacityBytes: 16 * 1024 * 1024);
    using (ZipArchive archive = ZipFile.Open(c5PackagePath, ZipArchiveMode.Create))
    {
        using (Stream manifestStream = archive.CreateEntry("manifest.json").Open())
        {
            JsonSerializer.Serialize(manifestStream, c5Manifest);
        }
        using Stream imageStream = archive.CreateEntry(c5ImageName).Open();
        imageStream.Write(c5Image);
    }

    ControllerFirmwarePackage loadedC5Package = ControllerFirmwarePackage.Load(c5PackagePath);
    Assert(loadedC5Package.Manifest.BoardProfile == ControllerFirmwarePackage.Esp32C5WaveshareBoardProfile,
        "firmware package should accept the Waveshare ESP32-C5 N16R8 profile");
    Assert(loadedC5Package.Matches(c5Boot.ControllerIdentity!),
        "C5 package should match the N16R8 controller identity");
    IReadOnlyList<string> c5Arguments = Esp32FirmwareFlasher.CreateFlashArguments(
        "esp32c5",
        "COM10",
        "c5.bin");
    Assert(c5Arguments.Contains("esp32c5") && c5Arguments.TakeLast(2).SequenceEqual(new[] { "0x0", "c5.bin" }),
        "C5 flasher should enforce the chip and merged-image offset");
    Assert(Esp32FirmwareFlasher.CreateProbeArguments("esp32c5", "COM10").Contains("esp32c5"),
        "C5 probe should enforce the connected chip family");
    Assert(Esp32FirmwareFlasher.ParseFlashCapacity(new[] { "Detected flash size: 16MB" }) == 16 * 1024 * 1024,
        "C5 probe should parse the N16 capacity");

    using (ZipArchive archive = ZipFile.Open(packagePath, ZipArchiveMode.Update))
    {
        ZipArchiveEntry imageEntry = archive.GetEntry(imageName)!;
        imageEntry.Delete();
        using Stream replacement = archive.CreateEntry(imageName).Open();
        replacement.Write(new byte[testImage.Length]);
    }
    bool tamperedPackageRejected = false;
    try
    {
        _ = ControllerFirmwarePackage.Load(packagePath);
    }
    catch (InvalidDataException)
    {
        tamperedPackageRejected = true;
    }
    Assert(tamperedPackageRejected, "firmware package should reject an image that fails SHA-256 validation");

    byte[] nanoImage = Enumerable.Range(0, 2048).Select(value => (byte)(value * 3)).ToArray();
    string nanoImageName = "test-nano.bin";
    string nanoPackagePath = Path.Combine(firmwarePackageTestDirectory, "test-nano.yatssfw");
    ControllerFirmwareManifest nanoManifest = new(
        FormatVersion: ControllerFirmwarePackage.CurrentFormatVersion,
        Product: "YATSSMC",
        FirmwareVersion: "test-version",
        BoardProfile: ControllerFirmwarePackage.ArduinoNanoEsp32BoardProfile,
        BoardDisplayName: "Arduino Nano ESP32",
        Chip: "esp32s3",
        UploaderBackend: "dfu-util",
        ArduinoFqbn: "arduino:esp32:nano_nora",
        ArduinoCoreVersion: "test-core",
        ImageFile: nanoImageName,
        ImageSizeBytes: nanoImage.Length,
        FlashOffset: 0,
        Sha256: Convert.ToHexString(SHA256.HashData(nanoImage)),
        FlashCapacityBytes: 16 * 1024 * 1024,
        UsbVendorId: "2341",
        UsbProductId: "0070");
    using (ZipArchive archive = ZipFile.Open(nanoPackagePath, ZipArchiveMode.Create))
    {
        using (Stream manifestStream = archive.CreateEntry("manifest.json").Open())
        {
            JsonSerializer.Serialize(manifestStream, nanoManifest);
        }
        using Stream imageStream = archive.CreateEntry(nanoImageName).Open();
        imageStream.Write(nanoImage);
    }
    ControllerFirmwarePackage loadedNanoPackage = ControllerFirmwarePackage.Load(nanoPackagePath);
    Assert(loadedNanoPackage.Manifest.BoardProfile == ControllerFirmwarePackage.ArduinoNanoEsp32BoardProfile,
        "firmware package should accept the Arduino Nano ESP32 DFU profile");
    IReadOnlyList<string> nanoArguments = ArduinoNanoFirmwareFlasher.CreateFlashArguments(
        loadedNanoPackage.Manifest,
        "nano.bin");
    Assert(nanoArguments.SequenceEqual(new[] { "--device", "2341:0070", "-D", "nano.bin", "-Q" }),
        "Nano flasher should use Arduino's VID/PID and quiet-reset DFU upload recipe");
    Assert(DfuToolProvider.GetCachedDfuUtilPath("C:\\LocalData").EndsWith(
        $"YATSS\\Tools\\dfu-util\\{DfuToolProvider.OfficialVersion}\\dfu-util.exe",
        StringComparison.OrdinalIgnoreCase),
        "Arduino DFU utility should be cached outside the YATSS installation");
}
finally
{
    if (Directory.Exists(firmwarePackageTestDirectory))
    {
        Directory.Delete(firmwarePackageTestDirectory, recursive: true);
    }
}

LapProtocolMessage heartbeat = LapProtocolParser.Parse(LapProtocolParser.EncodeFrame("HEARTBEAT:12345"));
Assert(heartbeat.Kind == LapProtocolMessageKind.Heartbeat, "HEARTBEAT should parse");
Assert(heartbeat.ControllerTimestampMillis == 12345, "HEARTBEAT timestamp should parse");
Assert(
    Serial.ShouldAcknowledgePhysicalControllerHeartbeatDuringDemo(
        isDemoLine: false,
        demoActive: true,
        heartbeat.Kind),
    "demo input should acknowledge physical controller heartbeats");
Assert(
    !Serial.ShouldAcknowledgePhysicalControllerHeartbeatDuringDemo(
        isDemoLine: true,
        demoActive: true,
        heartbeat.Kind),
    "demo-generated heartbeats should not be sent back to the physical controller");
Assert(
    !Serial.ShouldAcknowledgePhysicalControllerHeartbeatDuringDemo(
        isDemoLine: false,
        demoActive: true,
        edge.Kind),
    "demo input should continue ignoring physical controller edges for scoring");

LapProtocolMessage watchdog = LapProtocolParser.Parse(
    LapProtocolParser.EncodeFrame("ERR:WINDOWS_WATCHDOG:23456"));
Assert(watchdog.Kind == LapProtocolMessageKind.Error, "watchdog trip should parse as a controller error");
Assert(watchdog.ControllerTimestampMillis == 23456, "watchdog trip should retain its controller timestamp");

LapProtocolMessage diagnosticStatus = LapProtocolParser.Parse(
    LapProtocolParser.EncodeFrame("DIAG:STATUS:05:A3:1800:2:12345"));
Assert(diagnosticStatus.Kind == LapProtocolMessageKind.Diagnostic, "diagnostic status should parse");
Assert(
    diagnosticStatus.Diagnostic is ControllerDiagnosticStatus
    {
        SensorActiveMask: 0x05,
        TrackPowerEnabledMask: 0xA3,
        DebounceMilliseconds: 1800,
        DroppedEvents: 2,
        TimestampMillis: 12345
    },
    "diagnostic status fields should parse");

LapProtocolMessage diagnosticSensor = LapProtocolParser.Parse(
    LapProtocolParser.EncodeFrame("DIAG:SENSOR:3:ACTIVE:7:2:12500"));
Assert(
    diagnosticSensor.Diagnostic is ControllerDiagnosticSensor
    {
        LaneIndex: 3,
        Active: true,
        TransitionCount: 7,
        AcceptedEdgeCount: 2,
        TimestampMillis: 12500
    },
    "diagnostic sensor fields should parse");

LapProtocolMessage diagnosticRelay = LapProtocolParser.Parse(
    LapProtocolParser.EncodeFrame("DIAG:RELAY:2:PULSING:FB:13000"));
Assert(
    diagnosticRelay.Diagnostic is ControllerDiagnosticRelay
    {
        LaneIndex: 2,
        State: "PULSING",
        TrackPowerEnabledMask: 0xFB,
        TimestampMillis: 13000
    },
    "diagnostic relay fields should parse");

LapProtocolMessage diagnosticSession = LapProtocolParser.Parse(
    LapProtocolParser.EncodeFrame("DIAG:SESSION:STOPPED:TIMEOUT:14000"));
Assert(
    diagnosticSession.Diagnostic is ControllerDiagnosticSession
    {
        State: "STOPPED",
        Reason: "TIMEOUT",
        TimestampMillis: 14000
    },
    "diagnostic session fields should parse");

Random demoRandom = new(1979);
int[] demoLanePaces = DemoLapTiming.CreateLanePaces(demoRandom);
Assert(demoLanePaces.Length == LapProtocolParser.LaneCount,
    "demo timing should create one reference pace per lane");
Assert(demoLanePaces.Distinct().Count() == LapProtocolParser.LaneCount,
    "demo lane reference paces should be shuffled without duplication");
DemoLapTiming demoTiming = new();
demoTiming.ConfigureRacers(new[] { "Ada", "Grace" });
int adaPace = demoTiming.GetReferencePaceMilliseconds(0, demoLanePaces, "Ada");
Assert(demoLanePaces.Contains(adaPace),
    "configured demo racers should receive a valid reference pace");
Assert(demoTiming.GetReferencePaceMilliseconds(3, demoLanePaces, "") == demoLanePaces[3],
    "practice demo timing should fall back to the lane pace");
for (int sample = 0; sample < 100; sample++)
{
    int interval = DemoLapTiming.GetLapIntervalMilliseconds(
        demoRandom,
        referenceBaseLapMilliseconds: 4300,
        trackLengthFeet: 155,
        configuredMinimumLapMilliseconds: 1800);
    Assert(interval is >= 4200 and <= 6500,
        "demo lap intervals should remain inside reference-track bounds");
}
Assert(DemoLapTiming.GetLapIntervalMilliseconds(
        demoRandom,
        referenceBaseLapMilliseconds: 4300,
        trackLengthFeet: 155,
        configuredMinimumLapMilliseconds: 15000) == 15000,
    "configured minimum lap time should constrain demo timing");
int demoBaseline = DemoLapTiming.GetFirstBaselineMilliseconds(
    demoRandom,
    referenceBaseLapMilliseconds: 4300,
    trackLengthFeet: 155,
    configuredMinimumLapMilliseconds: 1800);
Assert(demoBaseline is >= 1400 and <= 2167,
    "demo first baseline should represent roughly one-third of a lap");

LapProtocolMessage badDiagnosticMask = LapProtocolParser.Parse(
    LapProtocolParser.EncodeFrame("DIAG:STATUS:5:A3:1800:2:12345"));
Assert(badDiagnosticMask.Kind == LapProtocolMessageKind.Invalid, "diagnostic masks require two hex digits");

LapProtocolMessage badLane = LapProtocolParser.Parse(LapProtocolParser.EncodeFrame("EDGE:8:1:100"));
Assert(badLane.Kind == LapProtocolMessageKind.Invalid, "Lane 8 should be rejected");

LapProtocolMessage missingChecksum = LapProtocolParser.Parse("EDGE:2:1:10000");
Assert(missingChecksum.Kind == LapProtocolMessageKind.Invalid, "checksum-free frames should be rejected");

LapProtocolMessage obsoleteTwoPart = LapProtocolParser.Parse(LapProtocolParser.EncodeFrame("2:10000"));
Assert(obsoleteTwoPart.Kind == LapProtocolMessageKind.Invalid, "two-part edge frames should be rejected");

LapProtocolMessage obsoleteThreePart = LapProtocolParser.Parse(LapProtocolParser.EncodeFrame("1:7:12500"));
Assert(obsoleteThreePart.Kind == LapProtocolMessageKind.Invalid, "three-part edge frames should be rejected");

LapRace race = new(new LapRaceOptions(1000, 600000, 155.0));
LapUpdate started = race.Process(new LapEdge(0, 1, 1000));
Assert(started.Kind == LapUpdateKind.Started, "first edge should establish baseline");

LapUpdate duplicate = race.Process(new LapEdge(0, 2, 1500));
Assert(duplicate.Kind == LapUpdateKind.TooFast, "short edge should be rejected as too fast");
Assert(duplicate.LapMilliseconds == 500, "too-fast update should report ignored lap duration");

LapUpdate counted = race.Process(new LapEdge(0, 3, 3500));
Assert(counted.Kind == LapUpdateKind.Counted, "valid edge should count lap");
Assert(counted.LapMilliseconds == 2500, "lap duration should be computed from last accepted edge");
Assert(race.GetLane(0).getCount() == 1, "lane should have one counted lap");

LapRace bestSoundRace = new(new LapRaceOptions(1000, 600000, 155.0));
bestSoundRace.Process(new LapEdge(0, 1, 1000));
LapUpdate firstBest = bestSoundRace.Process(new LapEdge(0, 2, 3500));
Assert(firstBest.FastestLapEligible, "first timed lap should establish a fastest-lap benchmark");
Assert(!firstBest.ImprovedLaneBest, "first timed lap should establish its benchmark silently");
LapUpdate improvedBest = bestSoundRace.Process(new LapEdge(0, 3, 5800));
Assert(improvedBest.ImprovedLaneBest, "a strictly faster eligible lap should improve the lane benchmark");
Assert(
    LapBestSoundDecision.Select(true, firstBest, heatRunning: false, null) == LapBestSoundKind.None,
    "the first practice benchmark should be silent");
Assert(
    LapBestSoundDecision.Select(true, firstBest, heatRunning: true, null) == LapBestSoundKind.Heat,
    "the first eligible heat lap should establish the overall best with two pips");
Assert(
    LapBestSoundDecision.Select(true, improvedBest, heatRunning: false, null) == LapBestSoundKind.Lane,
    "a practice lane improvement should select the single pip");
Assert(
    LapBestSoundDecision.Select(true, firstBest, heatRunning: true, 2600) == LapBestSoundKind.Heat,
    "a lane's first lap should select the heat sound when it improves an established heat best");
Assert(
    LapBestSoundDecision.Select(true, improvedBest, heatRunning: true, 2400) == LapBestSoundKind.Heat,
    "an overall heat improvement should take precedence over the lane sound");
Assert(
    LapBestSoundDecision.Select(false, improvedBest, heatRunning: true, 2400) == LapBestSoundKind.None,
    "disabled lap-best sounds should remain silent");
string[] embeddedResources = typeof(LapBestSoundPlayer).Assembly.GetManifestResourceNames();
Assert(
    embeddedResources.Contains("YATSS.Assets.Sounds.lane-best.wav") &&
    embeddedResources.Contains("YATSS.Assets.Sounds.heat-best.wav"),
    "lap-best WAV files should be embedded in the application");

LapRace rawLockoutRace = new(new LapRaceOptions(1000, 600000, 155.0, RawSensorLockoutMilliseconds: 500));
Assert(rawLockoutRace.Process(new LapEdge(0, 1, 1000)).Kind == LapUpdateKind.Started, "raw lockout race should start");
LapUpdate rawIgnored = rawLockoutRace.Process(new LapEdge(0, 2, 1300));
Assert(rawIgnored.Kind == LapUpdateKind.RawIgnored, "raw lockout should reject rapid raw edges before lap validation");
Assert(rawIgnored.LapMilliseconds == 300, "raw lockout should report raw edge duration");
LapUpdate rawLockoutCounted = rawLockoutRace.Process(new LapEdge(0, 3, 2600));
Assert(rawLockoutCounted.Kind == LapUpdateKind.Counted, "edge after raw lockout and minimum lap should count");
Assert(rawLockoutCounted.LapMilliseconds == 1600, "counted lap should still measure from the last accepted lap baseline");

LapRace gapRace = new(new LapRaceOptions(1000, 600000, 155, 500));
gapRace.Process(new LapEdge(0, 1, 1000));
LapUpdate gapCrossing = gapRace.Process(new LapEdge(0, 3, 3000));
Assert(gapCrossing is { Kind: LapUpdateKind.MissedFrame, MissedFrames: 1, LapMilliseconds: null,
    FastestLapEligible: false, ImprovedLaneBest: false } && gapRace.GetLane(0).getCount() == 1 &&
    gapRace.GetLane(0).best_time == int.MaxValue, "a gap counts one crossing without a fabricated time");
QualifyingController gapQualifier = new();
gapQualifier.Configure(new[] { "Gap", "Next" }, 0, 30);
Assert(gapQualifier.Start(0) && gapQualifier.CompleteCurrent(gapRace.GetLaneSnapshots()[0].Laps, 30000),
    "qualifying can complete with only a gap crossing");
gapQualifier.ApproveLastDistance(0, "observed");
var gapResult = gapQualifier.GetRankedResults().Single();
Assert(gapResult.BestLapMilliseconds == null && gapResult.Laps.Single().LapMilliseconds == null &&
    gapResult.Distance is { CompletedLaps: 1, EstimatedPartialHundredths: null },
    "untimed crossing preserves qualifying distance without a ranking time or pace estimate");
Assert(gapRace.Process(new LapEdge(0, 4, 6000)) is { LapMilliseconds: 3000, FastestLapEligible: true },
    "next clean interval uses the observed crossing");
Assert(gapRace.Process(new LapEdge(0, 6, 6100)).Kind == LapUpdateKind.RawIgnored &&
    gapRace.Process(new LapEdge(0, 7, 6700)).Kind == LapUpdateKind.TooFast &&
    gapRace.Process(new LapEdge(0, 8, 8000)) is { Kind: LapUpdateKind.MissedFrame, LapMilliseconds: null } &&
    gapRace.GetLane(0).best_time == 3000, "lockout and minimum lap rejection cannot hide a gap");
gapRace.Process(new LapEdge(0, 10, 8100));
gapRace.ResetLane(0);
gapRace.Process(new LapEdge(0, uint.MaxValue, 9000));
Assert(gapRace.Process(new LapEdge(0, 0, 11000)).LapMilliseconds == 2000,
    "reset drops pending gaps and contiguous sequence rollover remains timed");

LapRace hundredFootRace = new(new LapRaceOptions(1000, 600000, 100.0));
Assert(
    Math.Abs(hundredFootRace.CalculateMilesPerHour(10000) - 6.8166325835) < 0.000001,
    "MPH should use configured track length");
Assert(race.AdjustLapCount(0, 1) == 2, "manual add should increase lap count");
Assert(race.AdjustLapCount(0, -1) == 1, "manual subtract should decrease lap count");
Assert(race.AdjustLapCount(0, -5) == 0, "manual subtract should not create negative lap count");

race.ResetLane(0);
Assert(race.GetLane(0).getCount() == 0, "lane reset should clear lap count");
Assert(race.Process(new LapEdge(0, 4, 5000)).Kind == LapUpdateKind.Started, "lane reset should establish a fresh baseline");

LapUpdate missed = race.Process(new LapEdge(0, 5, 6000));
Assert(missed.Kind == LapUpdateKind.Counted, "post-reset next valid edge should count without a sequence gap");

LapUpdate stale = race.Process(new LapEdge(0, 4, 9000));
Assert(stale.Kind == LapUpdateKind.Duplicate, "stale sequence should be rejected");
Assert(race.GetLane(0).getCount() == 1, "stale sequence should not count a lap");

LapRace ineligibleBestRace = new(new LapRaceOptions(1000, 600000, 155.0));
Assert(ineligibleBestRace.Process(new LapEdge(0, 1, 1000)).Kind == LapUpdateKind.Started, "ineligible best race should start");
LapUpdate ineligibleBest = ineligibleBestRace.Process(new LapEdge(0, 2, 3000), countFirstEdgeAsLap: false, fastestLapEligible: false);
Assert(ineligibleBest.Kind == LapUpdateKind.Counted, "ineligible best lap should still count");
Assert(ineligibleBestRace.GetLane(0).getCount() == 1, "ineligible best lap should increment count");
Assert(ineligibleBestRace.GetLane(0).best_time == int.MaxValue, "ineligible best lap should not set best time");

LapRace carriedCountRace = new(new LapRaceOptions(1000, 600000, 155.0));
carriedCountRace.ResetTimingForHeat(new[] { 4, 0, 0, 0, 0, 0, 0, 0 });
LapUpdate countedFirstEdge = carriedCountRace.Process(new LapEdge(0, 1, 1000), countFirstEdgeAsLap: true, fastestLapEligible: false);
Assert(countedFirstEdge.Kind == LapUpdateKind.Counted, "first edge can count in successive heats");
Assert(!countedFirstEdge.LapMilliseconds.HasValue, "first counted edge should not have a timed lap");
Assert(carriedCountRace.GetLane(0).getCount() == 5, "first counted edge should increment carried count");
Assert(carriedCountRace.GetLane(0).getMedian() == 0, "first counted edge should not affect timing samples");

LapRace timedFirstLapRace = new(new LapRaceOptions(1000, 600000, 155.0));
timedFirstLapRace.ResetTimingForHeat(new[] { 4, 0, 0, 0, 0, 0, 0, 0 });
LapUpdate timedFirstLap = timedFirstLapRace.Process(
    new LapEdge(0, 1, 61000),
    countFirstEdgeAsLap: true,
    fastestLapEligible: false,
    firstLapMilliseconds: 1000);
Assert(timedFirstLap.LapMilliseconds == 1000, "successive heat first lap should report heat-start timing");
Assert(timedFirstLapRace.GetLane(0).getCount() == 5, "timed first lap should increment carried count");
Assert(timedFirstLapRace.GetLane(0).getMedian() == 1000, "timed first lap should contribute to median");
Assert(timedFirstLapRace.GetLane(0).best_time == int.MaxValue, "timed first lap should be excluded from fastest lap");
LapRaceLaneSnapshot timedFirstSnapshot = timedFirstLapRace.GetLaneSnapshots()[0];
Assert(timedFirstSnapshot.Laps.Count == 1, "lane snapshots should retain each counted crossing");
Assert(timedFirstSnapshot.Laps[0].LapMilliseconds == 1000, "lane snapshots should retain lap duration");
Assert(!timedFirstSnapshot.Laps[0].FastestLapEligible, "lane snapshots should retain fastest-lap eligibility");
Assert(timedFirstSnapshot.Laps[0].TimestampMilliseconds == 61000, "lane snapshots should retain crossing time");

LapRace wrapRace = new(new LapRaceOptions(1000, 600000, 155.0));
Assert(wrapRace.Process(new LapEdge(0, uint.MaxValue, uint.MaxValue - 500)).Kind == LapUpdateKind.Started, "wrap race should start");
LapUpdate wrappedTime = wrapRace.Process(new LapEdge(0, 0, 1500));
Assert(wrappedTime.Kind == LapUpdateKind.Counted, "wrapped sequence and timestamp should count");
Assert(wrappedTime.LapMilliseconds == 2001, "timestamp wrap should preserve elapsed milliseconds");

HeatRaceController heat = new();
string[] racers = { "R0", "R1", "R2", "R3", "R4", "R5", "R6", "R7", "R8" };
heat.Configure(60, 15, racers);
Assert(heat.State == HeatRaceState.Ready, "configured heat should be ready");
Assert(heat.BetweenHeatsSeconds == 15, "between-heats seconds should be configured");
Assert(heat.HeatNumber == 1, "configured heat should start at heat 1");
HeatRaceSnapshot firstHeat = heat.GetSnapshot(0);
Assert(firstHeat.LaneRacers[0] == "R0", "first heat should assign first racer to red");
Assert(firstHeat.LaneRacers[1] == "R1", "first heat should assign second racer to white");
Assert(firstHeat.LaneRacers[2] == "R2", "first heat should assign third racer to green");
Assert(firstHeat.LaneRacers[3] == "R3", "first heat should assign fourth racer to orange");
Assert(firstHeat.LaneRacers[4] == "R4", "first heat should assign fifth racer to blue");
Assert(firstHeat.LaneRacers[5] == "R5", "first heat should assign sixth racer to yellow");
Assert(firstHeat.LaneRacers[6] == "R6", "first heat should assign seventh racer to purple");
Assert(firstHeat.LaneRacers[7] == "R7", "first heat should assign eighth racer to black");
Assert(firstHeat.OnDeckRacer == "R8", "ninth racer should be on deck");
Assert(heat.Start(1000), "ready heat should start");
Assert(heat.PrepareEdge(new LapEdge(0, 1, 2000)).Edge.TimestampMillis == 1000, "running heat should adjust edge to active time");
Assert(heat.Pause(10000), "running heat should pause");
Assert(heat.Resume(20000), "paused heat should resume");
HeatRaceEdgeDecision adjustedAfterPause = heat.PrepareEdge(new LapEdge(0, 2, 21000));
Assert(adjustedAfterPause.Edge.TimestampMillis == 10000, "heat adjustment should subtract paused time");
Assert(!heat.IsExpired(70999), "heat should not expire before configured active time");
Assert(heat.IsExpired(71000), "heat should expire at configured active time");
Assert(heat.Complete(), "expired heat should complete");
Assert(!heat.PrepareEdge(new LapEdge(0, 9, 72000)).ShouldProcess, "edges between heats should be ignored");
Assert(heat.PrepareNextHeat(new[] { 10, 11, 12, 13, 14, 15, 16, 17 }), "completed heat should prepare next heat");
Assert(heat.HeatNumber == 2, "next heat should be heat 2");
HeatRaceSnapshot secondHeat = heat.GetSnapshot(80000);
Assert(secondHeat.LaneRacers[0] == "R8", "waiting racer should enter on red");
Assert(secondHeat.LaneRacers[2] == "R0", "red racer should rotate to green");
Assert(secondHeat.LaneRacers[4] == "R2", "green racer should rotate to blue");
Assert(secondHeat.LaneRacers[6] == "R4", "blue racer should rotate to purple");
Assert(secondHeat.LaneRacers[7] == "R6", "purple racer should rotate to black");
Assert(secondHeat.LaneRacers[5] == "R7", "black racer should rotate to yellow");
Assert(secondHeat.LaneRacers[3] == "R5", "yellow racer should rotate to orange");
Assert(secondHeat.LaneRacers[1] == "R3", "orange racer should rotate to white");
Assert(secondHeat.OnDeckRacer == "R1", "white racer should rotate out to on deck");
Assert(secondHeat.LaneLapCounts[2] == 10, "red racer's lap total should rotate to green");
Assert(secondHeat.LaneLapCounts[1] == 13, "orange racer's lap total should rotate to white");

HeatRaceController shortFieldHeat = new();
shortFieldHeat.Configure(60, 0, new[] { "A", "B", "C" });
HeatRaceSnapshot shortField = shortFieldHeat.GetSnapshot(0);
Assert(shortField.LaneRacers[0] == "A", "three racers should start red first");
Assert(shortField.LaneRacers[1] == "B", "three racers should start white second");
Assert(shortField.LaneRacers[2] == "C", "three racers should start green third");
Assert(shortFieldHeat.GetOccupiedLaneMask() == 0x07, "short field should power only occupied lanes");
Assert(shortFieldHeat.Start(100), "short field heat should start");
Assert(shortFieldHeat.PrepareEdge(new LapEdge(4, 1, 200)).ShouldProcess == false, "unoccupied heat lane should be ignored");
Assert(shortFieldHeat.PrepareEdge(new LapEdge(0, 1, 200)).ShouldProcess, "occupied heat lane should process");
Assert(shortFieldHeat.Complete(), "short field heat should complete");
Assert(shortFieldHeat.PrepareNextHeat(new[] { 1, 2, 3, 0, 0, 0, 0, 0 }), "short field should prepare its next heat");
Assert(shortFieldHeat.GetOccupiedLaneMask() == 0x15, "powered lanes should follow racer rotation");
Assert(heat.Start(80000), "next heat should start");
HeatRaceEdgeDecision secondHeatFirstEdge = heat.PrepareEdge(new LapEdge(0, 3, 81000));
Assert(secondHeatFirstEdge.Edge.TimestampMillis == 61000, "second heat adjusted time should continue after heat 1");
Assert(secondHeatFirstEdge.CountFirstEdgeAsLap, "first lane edge after heat 1 should count as a lap");
Assert(!secondHeatFirstEdge.FastestLapEligible, "first lane edge after heat 1 should not be fastest eligible");
Assert(secondHeatFirstEdge.FirstLapMilliseconds == 1000, "successive heat first lap should use active time since heat start");

HeatRaceController staleTimestampHeat = new();
staleTimestampHeat.Configure(60, 0, new[] { "A", "B" });
Assert(staleTimestampHeat.Start(10000), "stale timestamp heat should start");
Assert(!staleTimestampHeat.IsExpired(9000), "older timestamp should not expire a running heat");
Assert(staleTimestampHeat.GetRemaining(9000) == TimeSpan.FromMinutes(1), "older timestamp should not consume heat time");

HeatRaceController rolloverHeat = new();
rolloverHeat.Configure(60, 0, new[] { "A", "B" });
Assert(rolloverHeat.Start(uint.MaxValue - 499), "rollover heat should start near the controller timestamp boundary");
Assert(
    rolloverHeat.GetRemaining(500) == TimeSpan.FromMilliseconds(59000),
    "heat timing should continue across controller timestamp rollover");

long controllerTicks = 0;
ControllerSession controllerSession = new(() => controllerTicks);
controllerSession.BeginConnection();
Assert(!controllerSession.PowerAllowed && !controllerSession.AuthorizeResume(),
    "opening a transport must not authorize race starts or power");
controllerSession.ObserveIdentity();
Assert(!controllerSession.IsReady, "identity alone must not make a controller ready");
controllerSession.ObserveTimestamp(100000, heartbeat: true);
Assert(!controllerSession.IsReady, "readiness must also require acknowledgement that track power is off");
controllerSession.ObservePowerOff();
Assert(controllerSession.IsReady && !controllerSession.PowerAllowed,
    "identity, heartbeat, and power-off acknowledgement should establish readiness while power remains inhibited");
Assert(controllerSession.AuthorizeResume() && controllerSession.PowerAllowed,
    "the operator must explicitly authorize the first start");

HeatRaceController interruptedHeat = new();
interruptedHeat.Configure(60, 15, new[] { "A", "B" });
interruptedHeat.Start(100000);
LapRace interruptedLaps = new(new LapRaceOptions(1000, 600000, 155));
interruptedLaps.Process(interruptedHeat.PrepareEdge(new LapEdge(0, 1, 100500)).Edge);
interruptedLaps.Process(interruptedHeat.PrepareEdge(new LapEdge(0, 2, 102500)).Edge);
controllerSession.ObserveTimestamp(102500, heartbeat: false);
controllerTicks = 1000;
Assert(controllerSession.EstimateTimestamp() == 103500,
    "the display clock should extrapolate using monotonic host time");
controllerTicks = 3000;
Assert(controllerSession.HeartbeatExpired,
    "missing heartbeats should trigger a fault even when sensor frames have arrived");
QualifyingController inactiveQualifier = new();
controllerSession.SuspendRace(interruptedHeat, inactiveQualifier, interruptedLaps);
Assert(interruptedHeat.State == HeatRaceState.Paused &&
    interruptedHeat.GetRemaining(999999) == TimeSpan.FromMilliseconds(57500),
    "a lost connection should freeze the heat at confirmed time, excluding host extrapolation");
Assert(interruptedLaps.GetLane(0).getCount() == 1 && !controllerSession.PowerAllowed,
    "loss without a watchdog notification must preserve laps and inhibit power");
controllerSession.EndConnection();
controllerTicks = 9000;
Assert(!controllerSession.HeartbeatExpired, "a closed transport should wait for reconnect without repeated heartbeat expiry");
controllerSession.BeginConnection();
controllerSession.ObserveTimestamp(103200, heartbeat: true);
Assert(!controllerSession.IsReady, "a reconnect heartbeat must also be accompanied by identity");
controllerSession.ObserveIdentity();
controllerSession.ObservePowerOff();
Assert(controllerSession.IsReady && !controllerSession.PowerAllowed && interruptedHeat.State == HeatRaceState.Paused,
    "successful reconnect must leave the race paused until the director resumes");
controllerSession.AuthorizeResume();
interruptedHeat.Resume(103500);
LapUpdate recoveryCrossing = interruptedLaps.Process(
    interruptedHeat.PrepareEdge(new LapEdge(0, 9, 104000)).Edge);
Assert(recoveryCrossing.Kind == LapUpdateKind.Counted && recoveryCrossing.LapMilliseconds == null &&
    !recoveryCrossing.FastestLapEligible && recoveryCrossing.MissedFrames == 0,
    "the first crossing after an outage should count without timing or invented sequence gaps");
Assert(interruptedLaps.GetLane(0).best_time == 2000 && interruptedLaps.GetLane(0).getCount() == 2,
    "recovery should preserve the existing best lap and cumulative count");
LapUpdate fullyTimedRecoveryLap = interruptedLaps.Process(
    interruptedHeat.PrepareEdge(new LapEdge(0, 10, 106000)).Edge);
Assert(fullyTimedRecoveryLap.LapMilliseconds == 2000,
    "the next complete lap after recovery should have normal timing");
controllerSession.ObserveTimestamp(106000, heartbeat: false);
controllerSession.SuspendRace(interruptedHeat, inactiveQualifier, interruptedLaps);
Assert(controllerSession.IsBackwardTimestamp(10), "a reboot heartbeat should be recognized as a new clock");
controllerSession.ObserveTimestamp(10, heartbeat: true, newClock: true);
controllerSession.ObserveIdentity();
controllerSession.ObservePowerOff();
controllerSession.AuthorizeResume();
interruptedHeat.Resume(10);
LapUpdate rebootCrossing = interruptedLaps.Process(
    interruptedHeat.PrepareEdge(new LapEdge(0, 1, 510)).Edge);
Assert(rebootCrossing.Kind == LapUpdateKind.Counted && rebootCrossing.LapMilliseconds == null &&
    interruptedLaps.GetLane(0).getCount() == 4,
    "a fresh MCU clock and sequence must preserve scoring across a reboot");
Assert(interruptedHeat.GetRemaining(510) == TimeSpan.FromMilliseconds(54500),
    "a reboot must retain the previously consumed active heat time");

ControllerSession wrapSession = new(() => 0);
wrapSession.BeginConnection();
wrapSession.ObserveIdentity();
wrapSession.ObserveTimestamp(uint.MaxValue - 500, heartbeat: true);
wrapSession.ObservePowerOff();
wrapSession.AuthorizeResume();
Assert(!wrapSession.IsBackwardTimestamp(1500) && wrapSession.ObserveTimestamp(1500, heartbeat: true) &&
    wrapSession.PowerAllowed, "normal uint timestamp rollover must not interrupt racing");
Assert(!wrapSession.ObserveTimestamp(1400, heartbeat: false) && wrapSession.LastConfirmedTimestamp == 1500,
    "a stale edge must not move the confirmed clock backward");

QualifyingController interruptedQualifier = new();
interruptedQualifier.Configure(new[] { "Finished", "Interrupted" }, 0, 30);
interruptedQualifier.Start(1000);
interruptedQualifier.CompleteCurrent(2000);
interruptedQualifier.Start(32000);
wrapSession.ObserveTimestamp(35000, heartbeat: true);
Assert(wrapSession.SuspendRace(new HeatRaceController(), interruptedQualifier, new LapRace()),
    "a connection fault should interrupt a running qualifier");
Assert(interruptedQualifier.State == QualifyingState.Ready && interruptedQualifier.CurrentRacer == "Interrupted" &&
    interruptedQualifier.GetRankedResults().Single().RacerName == "Finished",
    "qualifying recovery must rerun only the interrupted racer and preserve completed results");

ControllerSession silentController = new(() => controllerTicks);
silentController.BeginConnection();
silentController.ObserveIdentity();
controllerTicks += ControllerSession.HeartbeatTimeoutMilliseconds;
Assert(silentController.HeartbeatExpired && !silentController.AuthorizeResume(),
    "an open port that never sends a heartbeat must not become usable");

SpeechBackendMode cancellationBackend = SpeechAnnouncer.BackendMode;
try
{
    SpeechAnnouncer.BackendMode = SpeechBackendMode.None;
    bool countdownAllowed = true;
    List<int> cancelledCountdownSteps = new();
    using ManualResetEventSlim cancellationQueueDrained = new(false);
    SpeechAnnouncer.SpeakCountdownAsync("", step =>
    {
        cancelledCountdownSteps.Add(step);
        countdownAllowed = false;
    }, () => cancelledCountdownSteps.Add(4), () => countdownAllowed);
    SpeechAnnouncer.SpeakCountdownAsync("", _ => { }, () => cancellationQueueDrained.Set());
    Assert(cancellationQueueDrained.Wait(TimeSpan.FromSeconds(5)), "the speech queue should drain after cancellation");
    Assert(cancelledCountdownSteps.SequenceEqual(new[] { 1 }),
        "a fault during countdown must suppress remaining lights and the power/start callback");
}
finally
{
    SpeechAnnouncer.BackendMode = cancellationBackend;
}

HeatRaceController enduroHeat = new();
enduroHeat.Configure(HeatRaceController.MaximumHeatLengthSeconds, 0, new[] { "A", "B" });
Assert(enduroHeat.HeatLengthSeconds == 86400, "heat race should allow a 24-hour heat");
Assert(enduroHeat.Start(1000), "24-hour heat should start");
Assert(!enduroHeat.IsExpired(86400999), "24-hour heat should not expire one millisecond early");
Assert(enduroHeat.IsExpired(86401000), "24-hour heat should expire at exactly 24 hours");

HeatRaceController overlongHeat = new();
overlongHeat.Configure(HeatRaceController.MaximumHeatLengthSeconds + 1, 0, new[] { "A", "B" });
Assert(overlongHeat.HeatLengthSeconds == 86400, "heat length should clamp to the supported 24-hour maximum");

System.Reflection.MethodInfo formatClock = typeof(HeatRaceController).Assembly
    .GetType("YATSS.YATSS")!
    .GetMethod("FormatClock", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;
Assert(
    (string)formatClock.Invoke(null, new object[] { TimeSpan.FromHours(24) })! == "24:00:00",
    "24-hour heat should display 24:00:00 instead of wrapping to zero hours");

HeatRaceController fourLaneHeat = new();
fourLaneHeat.Configure(60, 0, new[] { "A", "B", "C", "D", "E" }, activeLaneCount: 4);
Assert(fourLaneHeat.TotalHeats == 5, "four-lane race with five racers should run five heats");
HeatRaceSnapshot fourLaneFirstHeat = fourLaneHeat.GetSnapshot(0);
Assert(fourLaneFirstHeat.LaneRacers.Take(4).SequenceEqual(new[] { "A", "B", "C", "D" }), "four-lane first heat should fill its four physical lanes");
Assert(fourLaneHeat.GetOccupiedLaneMask() == 0x0F, "four-lane heat should power only its four physical lanes");
Assert(fourLaneFirstHeat.OnDeckRacer == "E", "fifth racer should wait in a four-lane race");
Assert(fourLaneHeat.Start(0), "four-lane first heat should start");
Assert(fourLaneHeat.Complete(), "four-lane first heat should complete");
Assert(fourLaneHeat.PrepareNextHeat(new[] { 1, 2, 3, 4, 0, 0, 0, 0 }), "four-lane second heat should prepare");
HeatRaceSnapshot fourLaneSecondHeat = fourLaneHeat.GetSnapshot(0);
Assert(fourLaneSecondHeat.LaneRacers[0] == "E", "waiting racer should enter on red");
Assert(fourLaneSecondHeat.LaneRacers[2] == "A", "red racer should rotate to green");
Assert(fourLaneSecondHeat.LaneRacers[3] == "C", "green racer should rotate to orange");
Assert(fourLaneSecondHeat.LaneRacers[1] == "D", "orange racer should rotate to white");
Assert(fourLaneSecondHeat.OnDeckRacer == "B", "white racer should rotate out");

HeatRaceController largeFieldHeat = new();
string[] largeFieldRacers = Enumerable.Range(1, 10).Select(index => $"R{index}").ToArray();
largeFieldHeat.Configure(60, 0, largeFieldRacers, activeLaneCount: 8);
Assert(largeFieldHeat.TotalHeats == 10, "ten-racer race should run ten heats");
Assert(largeFieldHeat.CreateReport().LaneNames.Count == 8, "report should keep lane metadata to physical lanes");
Dictionary<string, int> expectedLargeFieldTotals = new(StringComparer.OrdinalIgnoreCase);
foreach (string racer in largeFieldRacers)
{
    expectedLargeFieldTotals[racer] = 0;
}

for (int heatNumber = 1; heatNumber <= largeFieldHeat.TotalHeats; heatNumber++)
{
    uint heatTimestamp = (uint)(heatNumber * 100000);
    Assert(largeFieldHeat.Start(heatTimestamp), $"large field heat {heatNumber} should start");
    HeatRaceSnapshot snapshot = largeFieldHeat.GetSnapshot(heatTimestamp);
    int[] laneLapCounts = snapshot.LaneLapCounts.ToArray();
    for (int lane = 0; lane < snapshot.LaneRacers.Count; lane++)
    {
        string racer = snapshot.LaneRacers[lane];
        if (string.IsNullOrWhiteSpace(racer))
        {
            continue;
        }

        Assert(laneLapCounts[lane] == expectedLargeFieldTotals[racer], $"{racer} lap total should appear when rotating into lane {lane + 1}");
        int heatLaps = heatNumber + lane + 1;
        laneLapCounts[lane] += heatLaps;
        expectedLargeFieldTotals[racer] += heatLaps;
    }

    largeFieldHeat.RecordHeatResults(laneLapCounts, new int?[LapProtocolParser.LaneCount]);
    if (heatNumber < largeFieldHeat.TotalHeats)
    {
        Assert(largeFieldHeat.Complete(), $"large field heat {heatNumber} should complete");
        Assert(largeFieldHeat.PrepareNextHeat(laneLapCounts), $"large field heat {heatNumber + 1} should prepare");
    }
}

HeatRaceReport largeFieldReport = largeFieldHeat.CreateReport();
foreach (string racer in largeFieldRacers)
{
    HeatRaceRacerReport racerReport = largeFieldReport.Racers.Single(result => result.RacerName == racer);
    Assert(racerReport.TotalLaps == expectedLargeFieldTotals[racer], $"{racer} total laps should follow rotations");
}

LaneConfiguration[] customLanes = LaneConfiguration.CreateDefaults().ToArray();
customLanes[0] = new LaneConfiguration("Aqua", System.Drawing.Color.Aqua.ToArgb());
customLanes[1] = new LaneConfiguration("Pink", System.Drawing.Color.HotPink.ToArgb());
HeatRaceController customLaneHeat = new();
customLaneHeat.Configure(60, 0, new[] { "A", "B" }, activeLaneCount: 4, laneConfigurations: customLanes);
HeatRaceReport customLaneReport = customLaneHeat.CreateReport();
Assert(customLaneReport.LaneNames[0] == "Aqua", "report should use configured lane names");
Assert(customLaneReport.LaneColorArgb[1] == System.Drawing.Color.HotPink.ToArgb(), "report should use configured lane colors");

HeatRaceController correctedHeat = new();
correctedHeat.Configure(60, 0, new[] { "Corrected", "Leader", "Waiting" }, activeLaneCount: 2);
Assert(correctedHeat.Start(0), "correction regression heat should start");
HeatRaceSnapshot correctionSnapshot = correctedHeat.GetSnapshot(0);
int[] correctionTotals = correctionSnapshot.LaneRacers.Select(_ => 10).ToArray();
correctedHeat.RecordHeatResults(correctionTotals, new int?[2]);
Assert(correctedHeat.Complete() && correctedHeat.PrepareNextHeat(correctionTotals), "correction regression should rotate racers");
Assert(correctedHeat.Start(100000), "second correction heat should start");
correctionSnapshot = correctedHeat.GetSnapshot(100000);
int correctedLane = correctionSnapshot.LaneRacers.ToList().IndexOf("Corrected");
Assert(correctedLane >= 0, "corrected racer should still be active in heat two");
Assert(correctedHeat.Pause(101000), "director should stop before correcting laps");
correctionTotals = correctionSnapshot.LaneLapCounts.ToArray();
correctionTotals[correctedLane] = 9;
correctedHeat.RecordManualLapAdjustment(correctedLane, -1, 9);
correctedHeat.RecordHeatResults(correctionTotals, new int?[2]);
Assert(correctedHeat.Complete() && correctedHeat.PrepareNextHeat(correctionTotals), "corrected racer should rotate out");
Assert(!correctedHeat.GetSnapshot(101000).LaneRacers.Contains("Corrected"), "corrected total should survive while racer waits");
correctedHeat.RecordHeatResults(correctedHeat.GetSnapshot(101000).LaneLapCounts, new int?[2]);
HeatRaceReport correctedReport = correctedHeat.CreateReport();
Assert(correctedReport.Racers.Single(racer => racer.RacerName == "Corrected").TotalLaps == 9,
    "final total must use latest cumulative total, not the earlier maximum of ten");
Assert(correctedReport.Racers[0].RacerName == "Leader", "corrected standings should retain the proper winner");
Assert(correctedReport.ManualAdjustments.Single().Delta == -1, "downward correction should retain its audit trail");
string correctionDirectory = Path.Combine(Path.GetTempPath(), "YATSS.Tests", Guid.NewGuid().ToString("N"));
try
{
    RaceExportPaths correctedExports = RaceArchiveWriter.Write(correctedReport, correctionDirectory);
    using JsonDocument correctedJson = JsonDocument.Parse(File.ReadAllText(correctedExports.Json!));
    JsonElement correctedRacer = correctedJson.RootElement.GetProperty("race").GetProperty("racers")
        .EnumerateArray().Single(racer => racer.GetProperty("racerName").GetString() == "Corrected");
    Assert(correctedRacer.GetProperty("totalLaps").GetInt32() == 9, "JSON must preserve corrected total");
    Assert(correctedJson.RootElement.GetProperty("race").GetProperty("manualAdjustments")[0]
        .GetProperty("delta").GetInt32() == -1, "JSON must preserve negative adjustment history");
    string correctedHtml = File.ReadAllText(correctedExports.Html);
    Assert(correctedHtml.Contains($"<td>Corrected</td>{Environment.NewLine}<td class=\"total\">9</td>"), "HTML standings must show nine corrected laps");
    Assert(correctedHtml.Contains("<td>-1</td>"), "HTML must preserve negative adjustment history");
    Assert(File.ReadAllLines(correctedExports.ResultsCsv!).Any(line => line.Contains(",Corrected,0,9,")),
        "CSV heat results must contain the latest corrected cumulative total");
    Assert(File.ReadAllText(correctedExports.AdjustmentsCsv!).Contains(",-1,9,"), "CSV audit must preserve negative correction");
}
finally
{
    if (Directory.Exists(correctionDirectory)) Directory.Delete(correctionDirectory, recursive: true);
}

string logDirectory = Path.Combine(Path.GetTempPath(), "YATSS.Tests", Guid.NewGuid().ToString("N"));
DateTimeOffset logTime = new(2026, 10, 4, 23, 59, 59, TimeSpan.FromHours(-4));
try
{
    Directory.CreateDirectory(logDirectory);
    string oldLog = Path.Combine(logDirectory, "serial-20260904.log");
    string retainedLog = Path.Combine(logDirectory, "serial-20260905.log");
    string unrelatedFile = Path.Combine(logDirectory, "notes.log");
    File.WriteAllText(oldLog, "old");
    File.WriteAllText(retainedLog, "retain");
    File.WriteAllText(unrelatedFile, "retain");
    using (SerialLog rolloverLog = new(logDirectory, () => logTime, trace: _ => throw new InvalidOperationException("listener failed")))
    {
        rolloverLog.Info("before midnight");
        await rolloverLog.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert(!File.Exists(oldLog) && File.Exists(retainedLog), "logger should retain thirty calendar days");
        Assert(File.Exists(unrelatedFile), "retention must leave unrelated files alone");
        logTime = logTime.AddSeconds(2);
        rolloverLog.Info("after midnight");
        await rolloverLog.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert(File.ReadAllText(Path.Combine(logDirectory, "serial-20261004.log")).Contains("before midnight"), "old day log should retain earlier entries");
        Assert(File.ReadAllText(Path.Combine(logDirectory, "serial-20261005.log")).Contains("after midnight"), "running logger should roll over at midnight");
        Assert(rolloverLog.Failure == null, "throwing trace listener must not prevent disk logging");
        rolloverLog.Raw(new string('X', 100000));
        await rolloverLog.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert(File.ReadAllLines(Path.Combine(logDirectory, "serial-20261005.log")).Last().Length < 8300,
            "oversized diagnostic entry should be truncated to bound queue memory");
    }

    string blockedDirectory = Path.Combine(logDirectory, "not-a-directory");
    File.WriteAllText(blockedDirectory, "block directory creation");
    using (SerialLog blockedLog = new(Path.Combine(blockedDirectory, "logs"), () => logTime, trace: _ => { }))
    {
        blockedLog.Info("cannot create log directory");
        await blockedLog.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert(blockedLog.Failure != null && blockedLog.DroppedEntries == 1,
            "real directory creation failure must not escape construction or logging");
    }

    foreach (Exception storageFailure in new Exception[] { new IOException("disk full"), new UnauthorizedAccessException("access denied") })
    {
        bool failWrites = true;
        int appendAttempts = 0;
        int warnings = 0;
        using SerialLog failingLog = new(logDirectory, () => logTime, append: (_, _) =>
        {
            appendAttempts++;
            if (failWrites) throw storageFailure;
        }, trace: _ => { });
        failingLog.Warning += _ => { warnings++; throw new InvalidOperationException("UI closed"); };
        failingLog.Raw("first failure");
        await failingLog.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert(failingLog.Failure != null && warnings == 1, "storage error should surface once even if warning callback fails");
        LapRace uninterruptedRace = new();
        uninterruptedRace.Process(new LapEdge(0, 1, 0));
        for (uint lap = 1; lap <= 100; lap++)
        {
            failingLog.Raw($"EDGE:0:{lap + 1}:{lap * 2000}");
            Assert(uninterruptedRace.Process(new LapEdge(0, lap + 1, lap * 2000)).Kind == LapUpdateKind.Counted,
                "logging failure must not stop accepted laps");
        }
        await failingLog.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert(appendAttempts == 1 && warnings == 1 && failingLog.DroppedEntries == 101,
            "failed destination should back off without recursive warnings or accumulated entries");
        failWrites = false;
        logTime = logTime.AddSeconds(31);
        failingLog.Info("retry");
        await failingLog.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
        Assert(failingLog.Failure == null && appendAttempts == 2, "logger should recover after retry interval");
    }

    using ManualResetEventSlim writerEntered = new(false);
    using ManualResetEventSlim releaseWriter = new(false);
    using SerialLog slowLog = new(logDirectory, () => logTime, append: (_, _) =>
    {
        writerEntered.Set();
        releaseWriter.Wait();
    }, trace: _ => { });
    slowLog.Raw("blocked writer");
    Assert(writerEntered.Wait(TimeSpan.FromSeconds(5)), "slow writer should begin in background");
    try
    {
        Task producer = Task.Run(() =>
        {
            for (int entry = 0; entry < SerialLog.QueueCapacity * 10; entry++) slowLog.Raw("queued entry");
        });
        Assert(producer.Wait(TimeSpan.FromSeconds(5)), "full diagnostic queue must not block producer");
        Assert(slowLog.DroppedEntries >= SerialLog.QueueCapacity * 9, "full queue should drop excess entries with bounded memory");
    }
    finally { releaseWriter.Set(); }
    await slowLog.FlushAsync().WaitAsync(TimeSpan.FromSeconds(5));
}
finally
{
    if (Directory.Exists(logDirectory)) Directory.Delete(logDirectory, recursive: true);
}

HeatRaceController reportHeat = new();
reportHeat.Configure(
    60,
    0,
    new[] { "Ada", "Grace" },
    raceName: "Thursday Night",
    trackLengthFeet: 123.5,
    qualifyingResults: new[]
    {
        new QualifyingResult("Ada", 0, 1900)
        {
            LaneIndex = 2,
            ConfiguredDurationSeconds = 30,
            ElapsedMilliseconds = 30000,
            Laps = new[]
            {
                new QualifyingLapRecord(1, 2100, 4500),
                new QualifyingLapRecord(2, 1900, 6400)
            }
        },
        new QualifyingResult("Grace", 1, null)
        {
            Laps = new[] { new QualifyingLapRecord(1, null, 5300) }
        }
    });
Assert(reportHeat.Start(0), "report heat should start");
Assert(reportHeat.Pause(1000), "paused heat should allow lap adjustment");
Assert(reportHeat.CanAdjustLapCounts, "paused heat should allow manual lap adjustment");
LapRace reportLapRace = new();
Assert(reportLapRace.Process(new LapEdge(0, 1, 0)).Kind == LapUpdateKind.Started, "report lane 1 should establish baseline");
Assert(reportLapRace.Process(new LapEdge(0, 2, 2100)).Kind == LapUpdateKind.Counted, "report lane 1 first lap should count");
Assert(reportLapRace.Process(new LapEdge(0, 3, 4200)).Kind == LapUpdateKind.Counted, "report lane 1 second lap should count");
Assert(reportLapRace.Process(new LapEdge(1, 1, 0)).Kind == LapUpdateKind.Started, "report lane 2 should establish baseline");
Assert(reportLapRace.Process(new LapEdge(1, 2, 2200)).Kind == LapUpdateKind.Counted, "report lane 2 lap should count");
Assert(reportLapRace.AdjustLapCount(0, 3) == 5, "report lane 1 manual laps should be applied");
Assert(reportLapRace.AdjustLapCount(1, 3) == 4, "report lane 2 manual laps should be applied");
reportHeat.RecordManualLapAdjustment(0, 3, 5);
reportHeat.RecordManualLapAdjustment(1, 3, 4);
reportHeat.RecordHeatResults(reportLapRace.GetLaneSnapshots());
HeatRaceReport report = reportHeat.CreateReport();
Assert(report.RaceName == "Thursday Night", "report should include race name");
Assert(report.TrackLengthFeet == 123.5, "report should include configured track length");
Assert(report.QualifyingResults[0].RacerName == "Ada", "report should include qualifying order");
Assert(report.HeatLengthSeconds == 60, "report should include heat length in seconds");
Assert(report.BetweenHeatsSeconds == 0, "report should include between-heat seconds");
Assert(report.Notes.Contains("Manual lap adjustments", StringComparison.OrdinalIgnoreCase), "report should include manual adjustment note");
Assert(report.Racers[0].RacerName == "Ada", "report should sort finish order by total laps");
Assert(report.Racers[0].TotalLaps == 5, "report should include total laps");
Assert(report.Racers[0].HeatLaps[0] == 5, "report should include heat laps");
Assert(report.Racers[0].BestLapByLaneMilliseconds[0] == 2100, "report should include fast lap by lane");
Assert(report.Laps.Count == 3, "report should retain every accepted heat lap");
Assert(report.Laps[0].RaceElapsedMilliseconds == 2100, "report lap should retain race elapsed time");
Assert(report.ManualAdjustments.Count == 2, "report should retain each manual lap adjustment");
Assert(report.QualifyingResults[0].Laps.Count == 2, "report should retain qualifying lap history");

string exportDirectory = Path.Combine(Path.GetTempPath(), "YATSS.Tests", Guid.NewGuid().ToString("N"));
try
{
    RaceExportPaths exports = RaceArchiveWriter.Write(report, exportDirectory);
    Assert(File.Exists(exports.Html), "HTML race report should be exported");
    Assert(File.Exists(exports.Json), "JSON race archive should be exported");
    Assert(File.Exists(exports.ResultsCsv), "results CSV should be exported");
    Assert(File.Exists(exports.LapsCsv), "laps CSV should be exported");
    Assert(File.Exists(exports.QualifyingCsv), "qualifying CSV should be exported");
    Assert(File.Exists(exports.AdjustmentsCsv), "adjustments CSV should be exported");

    using JsonDocument archive = JsonDocument.Parse(File.ReadAllText(exports.Json!));
    Assert(
        archive.RootElement.GetProperty("schemaVersion").GetInt32() == 5,
        "JSON archive should declare its schema version");
    Assert(archive.RootElement.GetProperty("race").GetProperty("qualifyingResults")[1]
            .GetProperty("laps")[0].GetProperty("lapMilliseconds").ValueKind == JsonValueKind.Null &&
        File.ReadAllText(exports.QualifyingCsv!).Contains(",1,,5300,false", StringComparison.Ordinal) &&
        File.ReadAllText(exports.Html).Contains("Untimed", StringComparison.Ordinal),
        "untimed qualifying crossings retain elapsed time and never mark a null time as best");
    Assert(
        archive.RootElement.GetProperty("race").GetProperty("laps").GetArrayLength() == 3,
        "JSON archive should contain accepted heat laps");
    Assert(
        File.ReadAllText(exports.QualifyingCsv!).Contains("1900", StringComparison.Ordinal),
        "qualifying CSV should contain individual qualifying laps");
    Assert(
        File.ReadAllText(exports.AdjustmentsCsv!).Contains(",3,5,", StringComparison.Ordinal),
        "adjustments CSV should contain manual correction details");

    string htmlOnlyDirectory = Path.Combine(exportDirectory, "html-only");
    RaceExportPaths htmlOnly = RaceArchiveWriter.Write(
        report,
        htmlOnlyDirectory,
        new RaceExportOptions(ExportJson: false, ExportCsv: false));
    Assert(File.Exists(htmlOnly.Html), "HTML report should always be exported");
    Assert(htmlOnly.Json == null, "disabled JSON export should not return a path");
    Assert(htmlOnly.ResultsCsv == null && htmlOnly.LapsCsv == null &&
        htmlOnly.QualifyingCsv == null && htmlOnly.AdjustmentsCsv == null,
        "disabled CSV export should not return paths");
    Assert(Directory.GetFiles(htmlOnlyDirectory).Length == 1, "HTML-only export should create only one file");

    string jsonOnlyDirectory = Path.Combine(exportDirectory, "json-only");
    RaceExportPaths jsonOnly = RaceArchiveWriter.Write(
        report,
        jsonOnlyDirectory,
        new RaceExportOptions(ExportJson: true, ExportCsv: false));
    Assert(File.Exists(jsonOnly.Html) && File.Exists(jsonOnly.Json), "JSON-only option should create HTML and JSON");
    Assert(jsonOnly.ResultsCsv == null && Directory.GetFiles(jsonOnlyDirectory).Length == 2,
        "JSON-only option should not create CSV files");

    string csvOnlyDirectory = Path.Combine(exportDirectory, "csv-only");
    RaceExportPaths csvOnly = RaceArchiveWriter.Write(
        report,
        csvOnlyDirectory,
        new RaceExportOptions(ExportJson: false, ExportCsv: true));
    Assert(csvOnly.Json == null, "CSV-only option should not create JSON");
    Assert(File.Exists(csvOnly.Html) && File.Exists(csvOnly.ResultsCsv) &&
        File.Exists(csvOnly.LapsCsv) && File.Exists(csvOnly.QualifyingCsv) &&
        File.Exists(csvOnly.AdjustmentsCsv),
        "CSV-only option should create HTML and all CSV tables");
    Assert(Directory.GetFiles(csvOnlyDirectory).Length == 5, "CSV-only option should create five files");

    Assert(
        File.ReadAllText(exports.ResultsCsv!).Contains("Thursday Night", StringComparison.Ordinal),
        "results CSV should include the race name");
    Assert(
        File.ReadAllText(exports.Html).Contains("Manual Lap Adjustments", StringComparison.Ordinal),
        "HTML report should display the manual adjustment audit");
    Assert(
        File.ReadAllText(exports.Html).Contains("2.100, 1.900", StringComparison.Ordinal),
        "HTML report should display complete qualifying lap history");
}
finally
{
    if (Directory.Exists(exportDirectory))
    {
        Directory.Delete(exportDirectory, recursive: true);
    }
}

string databaseTestDirectory = Path.Combine(
    Path.GetTempPath(),
    "YATSS.Tests",
    Guid.NewGuid().ToString("N"));
string legacyDatabasePath = Path.Combine(databaseTestDirectory, "laps.db");
string renamedDatabasePath = Path.Combine(databaseTestDirectory, "YATSS.db");
string testDatabasePath = Path.Combine(databaseTestDirectory, "active.db");
string testBackupPath = Path.Combine(databaseTestDirectory, "manual-backup.db");
string testSafetyPath = Path.Combine(databaseTestDirectory, "before-restore.db");
string testAutomaticDirectory = Path.Combine(databaseTestDirectory, "Automatic");
try
{
    Directory.CreateDirectory(databaseTestDirectory);
    File.WriteAllText(legacyDatabasePath, "legacy database");
    File.WriteAllText(legacyDatabasePath + "-wal", "legacy write-ahead log");
    File.WriteAllText(legacyDatabasePath + "-shm", "legacy shared memory");
    Assert(
        DatabaseFileMigration.MoveLegacyDatabase(legacyDatabasePath, renamedDatabasePath) ==
            Path.GetFullPath(renamedDatabasePath),
        "legacy database migration should return the YATSS database path");
    Assert(
        File.ReadAllText(renamedDatabasePath) == "legacy database" &&
        File.ReadAllText(renamedDatabasePath + "-wal") == "legacy write-ahead log" &&
        File.ReadAllText(renamedDatabasePath + "-shm") == "legacy shared memory" &&
        !File.Exists(legacyDatabasePath),
        "legacy database migration should rename the database and its SQLite sidecars");

    File.WriteAllText(legacyDatabasePath, "second legacy database");
    Assert(
        DatabaseFileMigration.MoveLegacyDatabase(legacyDatabasePath, renamedDatabasePath) ==
            Path.GetFullPath(renamedDatabasePath) &&
        File.ReadAllText(renamedDatabasePath) == "legacy database" &&
        File.ReadAllText(legacyDatabasePath) == "second legacy database",
        "legacy database migration should never replace an existing YATSS database");

    DatabaseMaintenance maintenance = new(
        testDatabasePath,
        testAutomaticDirectory,
        currentSchemaVersion: 1);

    CreateTestDatabase(testDatabasePath, schemaVersion: 0, "Pre-Migration Racer");
    maintenance.BackUpBeforeSchemaUpgrade();
    string schemaBackupPath = Directory.GetFiles(
        testAutomaticDirectory,
        "YATSS-before-schema-v0-to-v1-*.db").Single();
    Assert(ReadTestRacers(schemaBackupPath).SequenceEqual(new[] { "Pre-Migration Racer" }),
        "schema upgrade should preserve a verified copy of the old database");

    CreateTestDatabase(testDatabasePath, schemaVersion: 1, "Current Racer");

    DatabaseBackupResult manualBackup = maintenance.CreateBackup(testBackupPath);
    Assert(manualBackup.RacerCount == 1, "manual backup should report its racer count");
    Assert(ReadTestRacers(testBackupPath).SequenceEqual(new[] { "Current Racer" }),
        "manual backup should contain current data");

    CreateTestDatabase(testDatabasePath, schemaVersion: 1, "Changed Racer");
    DatabaseRestoreResult restore = maintenance.RestoreBackup(
        testBackupPath,
        testSafetyPath,
        closeActiveDatabase: () => { },
        initializeActiveDatabase: () => { });
    Assert(restore.RacerCount == 1, "restore should report its racer count");
    Assert(ReadTestRacers(testDatabasePath).SequenceEqual(new[] { "Current Racer" }),
        "restore should replace the active database");
    Assert(ReadTestRacers(testSafetyPath).SequenceEqual(new[] { "Changed Racer" }),
        "restore should preserve the previous database in a safety backup");

    Directory.CreateDirectory(testAutomaticDirectory);
    File.Copy(testBackupPath, Path.Combine(testAutomaticDirectory, "YATSS-auto-20000101.db"));
    File.Copy(testBackupPath, Path.Combine(testAutomaticDirectory, "YATSS-auto-20000102.db"));
    DatabaseBackupResult? automaticBackup = maintenance.CreateAutomaticBackup(retainedBackupCount: 2);
    Assert(automaticBackup is not null, "first daily automatic backup should be created");
    Assert(Directory.GetFiles(testAutomaticDirectory, "YATSS-auto-*.db").Length == 2,
        "automatic backup retention should remove older daily copies");
    Assert(maintenance.CreateAutomaticBackup(retainedBackupCount: 2) is null,
        "only one automatic backup should be created per day");

    string todayAutomaticBackupPath = Path.Combine(
        testAutomaticDirectory,
        $"YATSS-auto-{DateTime.Now:yyyyMMdd}.db");
    File.Delete(todayAutomaticBackupPath);
    CreateTestDatabase(todayAutomaticBackupPath, schemaVersion: 0, "Older Daily Backup");
    DatabaseBackupResult? migratedDailyBackup = maintenance.CreateAutomaticBackup(
        retainedBackupCount: 4);
    Assert(migratedDailyBackup is not null &&
        migratedDailyBackup.Path.EndsWith("-v1.db", StringComparison.OrdinalIgnoreCase),
        "a daily backup from an older schema should not block a current-schema backup");
    Assert(ReadTestRacers(todayAutomaticBackupPath).SequenceEqual(new[] { "Older Daily Backup" }),
        "creating a current-schema daily backup should preserve the older daily backup");
    Assert(maintenance.CreateAutomaticBackup(retainedBackupCount: 4) is null,
        "only one version-qualified automatic backup should be created per day");

    string legacyBackupPath = Path.Combine(databaseTestDirectory, "legacy-backup.db");
    CreateTestDatabase(legacyBackupPath, schemaVersion: 0, "Legacy Racer");
    CreateTestDatabase(testDatabasePath, schemaVersion: 1, "Before Legacy Restore");
    _ = maintenance.RestoreBackup(
        legacyBackupPath,
        testSafetyPath,
        closeActiveDatabase: () => { },
        initializeActiveDatabase: () => UpgradeTestDatabaseSchema(testDatabasePath, 1));
    Assert(ReadTestRacers(testDatabasePath).SequenceEqual(new[] { "Legacy Racer" }),
        "restore should allow an older YATSS schema and migrate it");

    CreateTestDatabase(testDatabasePath, schemaVersion: 1, "Rollback Racer");
    int initializationAttempts = 0;
    bool restoreFailed = false;
    try
    {
        _ = maintenance.RestoreBackup(
            testBackupPath,
            testSafetyPath,
            closeActiveDatabase: () => { },
            initializeActiveDatabase: () =>
            {
                initializationAttempts++;
                if (initializationAttempts == 1)
                {
                    throw new InvalidOperationException("Simulated initialization failure");
                }
            });
    }
    catch (InvalidOperationException)
    {
        restoreFailed = true;
    }

    Assert(restoreFailed, "a failed restore should report failure");
    Assert(ReadTestRacers(testDatabasePath).SequenceEqual(new[] { "Rollback Racer" }),
        "a failed restore should roll back to the previous database");

    string newerBackupPath = Path.Combine(databaseTestDirectory, "newer-backup.db");
    CreateTestDatabase(newerBackupPath, schemaVersion: 2, "Future Racer");
    bool newerBackupRejected = false;
    try
    {
        _ = maintenance.RestoreBackup(
            newerBackupPath,
            testSafetyPath,
            closeActiveDatabase: () => { },
            initializeActiveDatabase: () => { });
    }
    catch (InvalidDataException)
    {
        newerBackupRejected = true;
    }
    Assert(newerBackupRejected, "restore should reject a database from a newer schema");

    string partialBackupPath = Path.Combine(databaseTestDirectory, "partial-backup.db");
    CreatePartialTestDatabase(partialBackupPath, schemaVersion: 1, "Partial Racer");
    bool partialBackupRejected = false;
    try
    {
        _ = maintenance.RestoreBackup(
            partialBackupPath,
            testSafetyPath,
            closeActiveDatabase: () => { },
            initializeActiveDatabase: () => { });
    }
    catch (InvalidDataException)
    {
        partialBackupRejected = true;
    }
    Assert(partialBackupRejected, "restore should reject a partial current-schema database");

    string missingColumnBackupPath = Path.Combine(databaseTestDirectory, "missing-column-backup.db");
    CreateTestDatabase(missingColumnBackupPath, schemaVersion: 1, "Missing Column Racer");
    ExecuteTestDatabaseCommand(missingColumnBackupPath, "ALTER TABLE app_settings DROP COLUMN active_lane_count;");
    bool missingColumnBackupRejected = false;
    try
    {
        _ = maintenance.RestoreBackup(
            missingColumnBackupPath,
            testSafetyPath,
            closeActiveDatabase: () => { },
            initializeActiveDatabase: () => { });
    }
    catch (InvalidDataException)
    {
        missingColumnBackupRejected = true;
    }
    Assert(missingColumnBackupRejected, "restore should reject a database missing a required column");
}
finally
{
    if (Directory.Exists(databaseTestDirectory))
    {
        Directory.Delete(databaseTestDirectory, recursive: true);
    }
}

QualifyingController qualifying = new();
qualifying.Configure(new[] { "Slow", "No Lap", "Fast" }, laneIndex: 2, durationSeconds: 30);
Assert(qualifying.State == QualifyingState.Ready, "qualifying should be ready after configuration");
Assert(qualifying.CurrentRacer == "Slow", "qualifying should preserve initial racer order");
Assert(qualifying.Start(1000), "first qualifier should start");
Assert(!qualifying.IsExpired(30999), "qualifier should not expire early");
Assert(qualifying.IsExpired(31000), "qualifier should expire at configured duration");
Assert(qualifying.InterruptCurrent(), "running qualifier should allow a watchdog interruption");
Assert(qualifying.State == QualifyingState.Ready, "interrupted qualifier should be ready to rerun");
Assert(qualifying.CurrentRacer == "Slow", "interrupted qualifier should not advance the racer");
Assert(qualifying.Start(1000), "interrupted qualifier should restart");
Assert(qualifying.CompleteCurrent(
    new[]
    {
        new LaneLapRecord(2700, true, 5000),
        new LaneLapRecord(2500, true, 7500)
    },
    31000), "first qualifier should complete with lap history");
Assert(qualifying.CurrentRacer == "No Lap", "qualifying should advance to next racer");
Assert(qualifying.Start(40000), "second qualifier should start");
Assert(qualifying.CompleteCurrent(null), "no-lap qualifier should complete");
Assert(qualifying.Start(80000), "third qualifier should start");
Assert(qualifying.CompleteCurrent(2100), "third qualifier should complete");
Assert(qualifying.State == QualifyingState.Complete, "qualifying should complete after every racer");
IReadOnlyList<QualifyingResult> rankedQualifiers = qualifying.GetRankedResults();
Assert(rankedQualifiers[0].RacerName == "Fast", "fastest qualifier should rank first");
Assert(rankedQualifiers[1].RacerName == "Slow", "slower valid qualifier should rank next");
Assert(rankedQualifiers[2].RacerName == "No Lap", "qualifier without a lap should rank last");
QualifyingResult slowQualifier = rankedQualifiers.Single(result => result.RacerName == "Slow");
Assert(slowQualifier.LaneIndex == 2, "qualifying result should retain its lane");
Assert(slowQualifier.ConfiguredDurationSeconds == 30, "qualifying result should retain configured duration");
Assert(slowQualifier.ElapsedMilliseconds == 30000, "qualifying result should retain actual session duration");
Assert(slowQualifier.Laps.Count == 2, "qualifying result should retain every accepted lap");
Assert(slowQualifier.Laps[1].SessionElapsedMilliseconds == 6500, "qualifying lap should retain session elapsed time");
Assert(slowQualifier.BestLapMilliseconds == 2500, "qualifying best lap should be derived from retained laps");

Assert(
    BuildIdentity.Normalize("v0.20.0-beta.2-0-gc2fb82c", "0.20.0-beta.2") == "v0.20.0-beta.2",
    "an exact clean release tag should display without commit metadata");
Assert(
    BuildIdentity.Normalize("v0.20.0-beta.2-3-g1a2b3c4", "0.20.0-beta.2") == "v0.20.0-beta.2-3-g1a2b3c4",
    "an intermediate clean build should display commit distance and hash");
Assert(
    BuildIdentity.Normalize("v0.20.0-beta.2-0-gc2fb82c-dirty", "0.20.0-beta.2") ==
        "v0.20.0-beta.2-0-gc2fb82c-dirty",
    "an exact-tag dirty build should retain its hash and dirty marker");
Assert(
    BuildIdentity.Normalize("1a2b3c4-dirty", "0.20.0-beta.2") == "git-1a2b3c4-dirty",
    "an untagged dirty build should be identified as a Git build");
Assert(
    BuildIdentity.Normalize(null, "0.20.0-beta.2+metadata") == "v0.20.0-beta.2",
    "a source archive build should fall back to the project version");
Assert(
    TcpControllerConnection.IsReadTimeout(
        new IOException("wrapped timeout", new SocketException(10060))),
    "TCP connection should recognize a wrapped WSAETIMEDOUT socket error");
Assert(
    TcpControllerConnection.IsReadTimeout(
        new IOException("Unable to read data: Unknown error (0x274c).")),
    "TCP connection should recognize Wine's text-only WSAETIMEDOUT error");
Assert(
    !TcpControllerConnection.IsReadTimeout(
        new IOException("connection reset", new SocketException(10054))),
    "TCP connection should not classify a reset connection as a timeout");

QualifyingController trackCallQualifying = new();
trackCallQualifying.Configure(new[] { "Track Call" }, laneIndex: 0, durationSeconds: 30);
Assert(trackCallQualifying.Start(1000), "track-call qualifier should start");
LapEdge beforeTrackCall = trackCallQualifying.AdjustEdgeTimestamp(new LapEdge(0, 1, 6000));
Assert(beforeTrackCall.TimestampMillis == 6000, "qualifying timestamp should initially follow controller time");
Assert(trackCallQualifying.Pause(11000), "running qualifying should pause for a track call");
Assert(trackCallQualifying.State == QualifyingState.Paused, "qualifying track call should enter paused state");
Assert(trackCallQualifying.GetRemaining(21000) == TimeSpan.FromSeconds(20), "qualifying timer should freeze during a track call");
Assert(!trackCallQualifying.IsExpired(41000), "paused qualifying should not expire");
Assert(trackCallQualifying.Resume(21000), "paused qualifying should resume");
LapEdge afterTrackCall = trackCallQualifying.AdjustEdgeTimestamp(new LapEdge(0, 2, 26000));
Assert(afterTrackCall.TimestampMillis == 16000, "qualifying lap timing should exclude stopped time");
Assert(!trackCallQualifying.IsExpired(40999), "resumed qualifying should not expire early");
Assert(trackCallQualifying.IsExpired(41000), "resumed qualifying should expire after active time only");
Assert(trackCallQualifying.CompleteCurrent(
    new[]
    {
        new LaneLapRecord(5000, true, beforeTrackCall.TimestampMillis),
        new LaneLapRecord(10000, true, afterTrackCall.TimestampMillis)
    },
    41000), "track-call qualifier should complete");
QualifyingResult trackCallResult = trackCallQualifying.GetRankedResults().Single();
Assert(trackCallResult.ElapsedMilliseconds == 30000, "qualifying result should exclude track-call time");
Assert(trackCallResult.Laps[1].SessionElapsedMilliseconds == 15000, "qualifying report timing should exclude track-call time");

IReadOnlyList<string> seededQualifiers = QualifyingController.BuildSeededRacers(
    new[]
    {
        new QualifyingResult("A", 0, 1000),
        new QualifyingResult("B", 1, 1100),
        new QualifyingResult("C", 2, 1200),
        new QualifyingResult("D", 3, 1300),
        new QualifyingResult("E", 4, 1400)
    },
    new[] { 2, 0, 3, 1 },
    activeLaneCount: 4);
Assert(seededQualifiers.SequenceEqual(new[] { "B", "D", "A", "C", "E" }), "lane choices should seed physical lanes and preserve qualifying queue order");

Console.WriteLine("Protocol, lap race, export, and database tests passed.");

static void CreateTestDatabase(string path, int schemaVersion, params string[] racers)
{
    CreatePartialTestDatabase(path, schemaVersion, racers);
    UpgradeTestDatabaseSchema(path, schemaVersion);
}

static void UpgradeTestDatabaseSchema(string path, int schemaVersion)
{
    if (schemaVersion >= 1)
    {
        ExecuteTestDatabaseCommand(path, @"
            CREATE TABLE IF NOT EXISTS comports (
                name TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS heat_race_settings (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                heat_length_minutes INTEGER NOT NULL,
                between_heats_seconds INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS app_settings (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                min_lap_milliseconds INTEGER NOT NULL,
                sound_on_too_fast_lap INTEGER NOT NULL,
                speech_voice_name TEXT NOT NULL,
                active_lane_count INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS lane_settings (
                lane_index INTEGER PRIMARY KEY CHECK (lane_index BETWEEN 0 AND 7),
                display_name TEXT NOT NULL,
                color_argb INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS race_report_settings (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                export_json INTEGER NOT NULL,
                export_csv INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS heat_race_identity (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                race_name TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS track_configuration (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                track_length_feet REAL NOT NULL
            );
            CREATE TABLE IF NOT EXISTS qualifying_settings (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                lane_index INTEGER NOT NULL,
                duration_seconds INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS controller_settings (
                id INTEGER PRIMARY KEY CHECK (id = 1),
                debounce_milliseconds INTEGER NOT NULL
            );");
    }
    if (schemaVersion >= 2)
    {
        ExecuteTestDatabaseCommand(path,
            "ALTER TABLE app_settings ADD COLUMN voice_announcements_enabled INTEGER NOT NULL DEFAULT 1;");
    }
    if (schemaVersion >= 3)
    {
        ExecuteTestDatabaseCommand(path, @"
            ALTER TABLE app_settings ADD COLUMN speech_backend TEXT NOT NULL DEFAULT 'Automatic';
            ALTER TABLE controller_settings ADD COLUMN raw_sensor_lockout_milliseconds INTEGER;");
    }
    if (schemaVersion >= 4)
    {
        ExecuteTestDatabaseCommand(path,
            "ALTER TABLE app_settings ADD COLUMN lap_best_sounds_enabled INTEGER NOT NULL DEFAULT 1;");
    }
    SetTestSchemaVersion(path, schemaVersion);
}

static void CreatePartialTestDatabase(string path, int schemaVersion, params string[] racers)
{
    File.Delete(path);
    File.Delete(path + "-shm");
    File.Delete(path + "-wal");
    using SqliteConnection connection = new(new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Pooling = false
    }.ToString());
    connection.Open();
    using SqliteCommand command = connection.CreateCommand();
    command.CommandText = "CREATE TABLE users (name TEXT NOT NULL);";
    command.ExecuteNonQuery();
    foreach (string racer in racers)
    {
        command.CommandText = "INSERT INTO users (name) VALUES ($name);";
        command.Parameters.Clear();
        command.Parameters.AddWithValue("$name", racer);
        command.ExecuteNonQuery();
    }
    command.CommandText = $"PRAGMA user_version = {schemaVersion};";
    command.Parameters.Clear();
    command.ExecuteNonQuery();
}

static void ExecuteTestDatabaseCommand(string path, string commandText)
{
    using SqliteConnection connection = new(new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Pooling = false
    }.ToString());
    connection.Open();
    using SqliteCommand command = connection.CreateCommand();
    command.CommandText = commandText;
    command.ExecuteNonQuery();
}

static IReadOnlyList<string> ReadTestRacers(string path)
{
    using SqliteConnection connection = new(new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Mode = SqliteOpenMode.ReadOnly,
        Pooling = false
    }.ToString());
    connection.Open();
    using SqliteCommand command = connection.CreateCommand();
    command.CommandText = "SELECT name FROM users ORDER BY name;";
    using SqliteDataReader reader = command.ExecuteReader();
    List<string> racers = new();
    while (reader.Read())
    {
        racers.Add(reader.GetString(0));
    }
    return racers;
}

static void SetTestSchemaVersion(string path, int schemaVersion)
{
    using SqliteConnection connection = new(new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Pooling = false
    }.ToString());
    connection.Open();
    using SqliteCommand command = connection.CreateCommand();
    command.CommandText = $"PRAGMA user_version = {schemaVersion};";
    command.ExecuteNonQuery();
}
