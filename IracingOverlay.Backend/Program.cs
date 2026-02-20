using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.WebSockets;
using System.Text.Json;
using irsdkSharp;

const string WebSocketPrefix = "http://127.0.0.1:32123/ws/";
const int LoopHz = 60;
const int MaxCars = 64;
const int MockCars = 20;

var commandLineArgs = Environment.GetCommandLineArgs();
var forceLiveMode = commandLineArgs.Any(arg =>
    string.Equals(arg, "--live", StringComparison.OrdinalIgnoreCase));
var useMockMode = !forceLiveMode;
var modeController = new DataSourceModeController(useMockMode ? DataSourceMode.Mock : DataSourceMode.Live);

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, eventArgs) =>
{
    eventArgs.Cancel = true;
    cts.Cancel();
};

var sdk = new IRacingSDK();
await using var webSocketHub = new LocalWebSocketHub(WebSocketPrefix, modeController);

Console.WriteLine($"WebSocket escuchando en ws://127.0.0.1:32123/ws/");
Console.WriteLine(useMockMode
    ? "Modo MOCK activo (sin iRacing)."
    : "Modo LIVE activo (requiere iRacing abierto).");
Console.WriteLine("Control modo en runtime: POST http://127.0.0.1:32123/ws/mode {\"mode\":\"mock|live\"}");
Console.WriteLine("Presiona Ctrl+C para salir.");

await webSocketHub.StartAsync(cts.Token);
var telemetryTask = Task.Run(() => TelemetryLoopAsync(sdk, webSocketHub, modeController, cts.Token), cts.Token);

try
{
    await telemetryTask;
}
catch (OperationCanceledException)
{
    // Cierre esperado.
}

static async Task TelemetryLoopAsync(IRacingSDK sdk, LocalWebSocketHub hub, DataSourceModeController modeController, CancellationToken cancellationToken)
{
    using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(1000.0 / LoopHz));
    var writerBuffer = new ArrayBufferWriter<byte>(2048);

    var previous = TelemetrySnapshot.Empty;
    var hasPrevious = false;
    var mapState = new ParticipantMapState(MaxCars);
    var listsState = new RaceListsState(MaxCars);
    var mock = new MockTelemetryGenerator(MockCars);
    var previousTrackKey = string.Empty;
    var previousSessionType = string.Empty;
    var previousEstimatedLaps = -1;
    var previousStrengthOfField = -1;
    var previousTrackLengthMeters = -1f;
    var previousMode = modeController.Mode;
    var tick = 0;

    while (await timer.WaitForNextTickAsync(cancellationToken))
    {
        tick++;

        var mode = modeController.Mode;
        if (mode != previousMode)
        {
            hasPrevious = false;
            mapState.Reset();
            listsState.Reset();
            previousTrackKey = string.Empty;
            previousSessionType = string.Empty;
            previousEstimatedLaps = -1;
            previousStrengthOfField = -1;
            previousTrackLengthMeters = -1f;
            previousMode = mode;
        }

        var useMockMode = mode == DataSourceMode.Mock;
        var hasLiveConnection = sdk.IsConnected();

        if (!useMockMode && !hasLiveConnection)
        {
            hasPrevious = false;
            mapState.Reset();
            listsState.Reset();
            continue;
        }

        TelemetrySnapshot current;
        int playerCarIdx;
        object? lapPctData;
        object? carPositionData;
        object? classPositionData;
        object? classIdData;
        object? driverNameData;
        object? iratingData;
        object? carBrandData;
        object? lapCompletedData;
        object? tireCompoundData;
        object? incidentsData;
        object? countryData;
        object? driverInfoData;
        object? trackSurfaceData;
        string trackKey;
        string sessionType;
        int estimatedLaps;
        int strengthOfField;
        float trackLengthMeters;

        if (useMockMode)
        {
            var frame = mock.Next();
            current = frame.Telemetry;
            playerCarIdx = frame.PlayerCarIdx;
            lapPctData = frame.CarIdxLapDistPct;
            carPositionData = frame.CarIdxPosition;
            classPositionData = frame.CarIdxClassPosition;
            classIdData = frame.CarIdxClassId;
            driverNameData = frame.CarIdxDriverName;
            iratingData = frame.CarIdxIRating;
            carBrandData = frame.CarIdxCarBrand;
            lapCompletedData = frame.CarIdxLapCompleted;
            tireCompoundData = frame.CarIdxTireCompound;
            incidentsData = frame.CarIdxIncidentCount;
            countryData = frame.CarIdxCountryCode;
            driverInfoData = null;
            trackSurfaceData = frame.CarIdxTrackSurface;
            trackKey = frame.TrackKey;
            sessionType = frame.SessionType;
            estimatedLaps = frame.EstimatedLaps;
            strengthOfField = frame.StrengthOfField;
            trackLengthMeters = frame.TrackLengthMeters;
        }
        else
        {
            current = ReadTelemetry(sdk);
            lapPctData = sdk.GetData("CarIdxLapDistPct");
            carPositionData = sdk.GetData("CarIdxPosition");
            classPositionData = sdk.GetData("CarIdxClassPosition");
            classIdData = ReadFirstAvailableData(sdk, "CarIdxClass", "CarIdxCarClass");
            driverNameData = ReadFirstAvailableData(sdk, "CarIdxUserName", "CarIdxName", "CarIdxDriverName");
            iratingData = ReadFirstAvailableData(sdk, "CarIdxIRating", "CarIdxiRating");
            carBrandData = ReadFirstAvailableData(sdk, "CarIdxCarScreenName", "CarIdxCarName", "CarIdxCarPath");
            lapCompletedData = sdk.GetData("CarIdxLapCompleted");
            tireCompoundData = ReadFirstAvailableData(sdk, "CarIdxTireCompound", "CarIdxTireCompounds", "CarIdxTireType");
            incidentsData = ReadFirstAvailableData(sdk, "CarIdxMyIncidentCount", "CarIdxIncidentCount");
            countryData = ReadFirstAvailableData(sdk, "CarIdxCountryCode", "CarIdxCountry", "CarIdxClubName");
            driverInfoData = sdk.GetSessionInfo();
            trackSurfaceData = sdk.GetData("CarIdxTrackSurface");
            playerCarIdx = ReadPlayerCarIdx(sdk, driverInfoData);
            trackKey = ReadTrackKey(sdk);
            sessionType = ReadSessionType(sdk);
            estimatedLaps = ReadEstimatedLaps(sdk);
            strengthOfField = ReadStrengthOfField(sdk);
            trackLengthMeters = ReadTrackLengthMeters(sdk);
        }

        var delta = TelemetryDelta.From(previous, current, hasPrevious);
        var trackChanged = !string.Equals(previousTrackKey, trackKey, StringComparison.Ordinal);
        var sessionChanged =
            !string.Equals(previousSessionType, sessionType, StringComparison.Ordinal) ||
            previousEstimatedLaps != estimatedLaps ||
            previousStrengthOfField != strengthOfField ||
            MathF.Abs(previousTrackLengthMeters - trackLengthMeters) >= 1f;

        var mapDelta = mapState.BuildDelta(
            lapPctObject: lapPctData,
            playerCarIdx: playerCarIdx,
            tick: tick,
            forceFull: !hasPrevious);

        var listsDelta = listsState.BuildDelta(
            carPositionObject: carPositionData,
            classPositionObject: classPositionData,
            classIdObject: classIdData,
            driverNameObject: driverNameData,
            iratingObject: iratingData,
            carBrandObject: carBrandData,
            lapCompletedObject: lapCompletedData,
            lapPctObject: lapPctData,
            tireCompoundObject: tireCompoundData,
            incidentsObject: incidentsData,
            countryObject: countryData,
            driverInfoObject: driverInfoData,
            trackSurfaceObject: trackSurfaceData,
            playerCarIdx: playerCarIdx,
            tick: tick,
            forceFull: !hasPrevious);

        if (!delta.HasChanges && !mapDelta.HasChanges && !listsDelta.HasChanges && !trackChanged && !sessionChanged)
        {
            continue;
        }

        writerBuffer.Clear();
        WriteOverlayPayload(
            writerBuffer,
            telemetry: delta,
            writeTelemetry: delta.HasChanges,
            telemetryFull: !hasPrevious,
            mapDelta: mapDelta,
            listsDelta: listsDelta,
            playerCarIdx: playerCarIdx,
            trackKey: trackKey,
            writeSession: trackChanged || sessionChanged || !hasPrevious,
            sessionType: sessionType,
            estimatedLaps: estimatedLaps,
            strengthOfField: strengthOfField,
            trackLengthMeters: trackLengthMeters,
            dataMode: mode);
        await hub.BroadcastAsync(writerBuffer.WrittenMemory, cancellationToken);

        previous = current;
        previousTrackKey = trackKey;
        previousSessionType = sessionType;
        previousEstimatedLaps = estimatedLaps;
        previousStrengthOfField = strengthOfField;
        previousTrackLengthMeters = trackLengthMeters;
        hasPrevious = true;
    }
}

static string ReadSessionType(IRacingSDK sdk)
{
    var direct = ReadString(ReadFirstAvailableData(sdk, "SessionName", "SessionType"));
    if (!string.IsNullOrWhiteSpace(direct))
    {
        return direct.Trim().ToUpperInvariant();
    }

    var state = ReadInt(ReadFirstAvailableData(sdk, "SessionState"));
    return state switch
    {
        <= 1 => "PRACTICE",
        2 => "QUALIFY",
        _ => "RACE"
    };
}

static int ReadEstimatedLaps(IRacingSDK sdk)
{
    var remaining = ReadFloat(ReadFirstAvailableData(sdk, "SessionLapsRemainEx", "SessionLapsRemain", "SessionLaps"));
    if (remaining <= 0f)
    {
        return -1;
    }

    return Math.Max(1, (int)MathF.Ceiling(remaining));
}

static int ReadStrengthOfField(IRacingSDK sdk)
{
    var value = ReadFirstAvailableData(sdk, "SessionSof", "SessionSOF", "StrengthOfField", "SOF");
    var sof = ReadInt(value);
    return sof > 0 ? sof : -1;
}

static float ReadTrackLengthMeters(IRacingSDK sdk)
{
    var rawValue = ReadFirstAvailableData(sdk, "TrackLength", "TrackConfigLength", "TrackLengthOfficial");
    if (rawValue is null)
    {
        return -1f;
    }

    if (rawValue is float f)
    {
        if (f <= 0f)
        {
            return -1f;
        }

        if (f > 100f)
        {
            return f;
        }

        return f < 30f ? f * 1000f : -1f;
    }

    if (rawValue is double d)
    {
        return ReadTrackLengthMetersFromNumber((float)d);
    }

    if (rawValue is int i)
    {
        return ReadTrackLengthMetersFromNumber(i);
    }

    return ParseTrackLengthMeters(ReadString(rawValue));
}

static float ReadTrackLengthMetersFromNumber(float value)
{
    if (value <= 0f)
    {
        return -1f;
    }

    if (value > 100f)
    {
        return value;
    }

    return value < 30f ? value * 1000f : -1f;
}

static float ParseTrackLengthMeters(string raw)
{
    if (string.IsNullOrWhiteSpace(raw))
    {
        return -1f;
    }

    var normalized = raw.Trim().ToLowerInvariant().Replace(',', '.');
    Span<char> buffer = stackalloc char[normalized.Length];
    var idx = 0;

    for (var i = 0; i < normalized.Length; i++)
    {
        var c = normalized[i];
        if ((c >= '0' && c <= '9') || c == '.')
        {
            buffer[idx++] = c;
            continue;
        }

        if (idx > 0)
        {
            break;
        }
    }

    if (idx == 0)
    {
        return -1f;
    }

    if (!float.TryParse(buffer[..idx], NumberStyles.Float, CultureInfo.InvariantCulture, out var value) || value <= 0f)
    {
        return -1f;
    }

    if (normalized.Contains("km", StringComparison.Ordinal))
    {
        return value * 1000f;
    }

    if (normalized.Contains("mi", StringComparison.Ordinal))
    {
        return value * 1609.34f;
    }

    if (normalized.Contains("m", StringComparison.Ordinal))
    {
        return value;
    }

    return value < 30f ? value * 1000f : value;
}

static object? ReadFirstAvailableData(IRacingSDK sdk, params string[] names)
{
    for (var i = 0; i < names.Length; i++)
    {
        var value = sdk.GetData(names[i]);
        if (value is not null)
        {
            return value;
        }
    }

    return null;
}

static int ReadPlayerCarIdx(IRacingSDK sdk, object? sessionInfoData)
{
    var direct = ReadInt(sdk.GetData("PlayerCarIdx"));
    if (direct is >= 0 and < MaxCars)
    {
        return direct;
    }

    var fromSession = ParsePlayerCarIdxFromSessionInfo(sessionInfoData);
    if (fromSession is >= 0 and < MaxCars)
    {
        return fromSession;
    }

    return -1;
}

static int ParsePlayerCarIdxFromSessionInfo(object? sessionInfoData)
{
    if (sessionInfoData is not string text || string.IsNullOrWhiteSpace(text))
    {
        return -1;
    }

    var lines = text.Replace("\r", string.Empty).Split('\n');
    for (var i = 0; i < lines.Length; i++)
    {
        var line = lines[i].Trim();
        if (!line.StartsWith("DriverCarIdx:", StringComparison.Ordinal))
        {
            continue;
        }

        var separator = line.IndexOf(':');
        if (separator < 0 || separator + 1 >= line.Length)
        {
            return -1;
        }

        var parsed = int.TryParse(line[(separator + 1)..].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var value)
            ? value
            : -1;
        return parsed;
    }

    return -1;
}

static string ReadTrackKey(IRacingSDK sdk)
{
    var raw = ReadString(ReadFirstAvailableData(sdk, "TrackName", "TrackDisplayName", "TrackDisplayShortName"));
    if (string.IsNullOrWhiteSpace(raw))
    {
        return "";
    }

    Span<char> buffer = stackalloc char[raw.Length];
    var idx = 0;

    for (var i = 0; i < raw.Length; i++)
    {
        var c = char.ToLowerInvariant(raw[i]);
        if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
        {
            buffer[idx++] = c;
            continue;
        }

        if (c == ' ' || c == '-' || c == '_')
        {
            if (idx > 0 && buffer[idx - 1] != '-')
            {
                buffer[idx++] = '-';
            }
        }
    }

    if (idx > 0 && buffer[idx - 1] == '-')
    {
        idx--;
    }

    return idx == 0 ? "" : new string(buffer[..idx]);
}

static TelemetrySnapshot ReadTelemetry(IRacingSDK sdk)
{
    var rpm = ReadFloat(sdk.GetData("RPM"));
    var gear = ReadInt(sdk.GetData("Gear"));
    var speedMps = ReadFloat(sdk.GetData("Speed"));
    var throttle = ReadFloat(sdk.GetData("Throttle"));
    var brake = ReadFloat(sdk.GetData("Brake"));
    var clutch = ReadFloat(sdk.GetData("Clutch"));
    var steeringDeg = ReadSteeringDegrees(sdk);
    var tcActive = ReadAssistActive(sdk, "TractionControlActive", "TCActive", "TcActive", "TCSactive");
    var absActive = ReadAssistActive(sdk, "ABSActive", "AbsActive", "BrakeABSactive", "BrakeABSActive");

    return new TelemetrySnapshot(
        Rpm: rpm,
        Gear: gear,
        SpeedKph: speedMps * 3.6f,
        Throttle: throttle,
        Brake: brake,
        Clutch: clutch,
        SteeringDeg: steeringDeg,
        TcActive: tcActive,
        AbsActive: absActive,
        TimestampMs: Stopwatch.GetTimestamp());
}

static float ReadSteeringDegrees(IRacingSDK sdk)
{
    var value = ReadFirstAvailableData(sdk, "SteeringWheelAngle", "SteeringWheelAngleDeg");
    var angle = ReadFloat(value);

    var looksRadians = MathF.Abs(angle) <= 7f;
    return looksRadians ? angle * (180f / MathF.PI) : angle;
}

static bool ReadAssistActive(IRacingSDK sdk, params string[] names)
{
    var value = ReadFirstAvailableData(sdk, names);
    return ReadAssistFlag(value);
}

static bool ReadAssistFlag(object? value)
{
    if (value is null)
    {
        return false;
    }

    return value switch
    {
        bool b => b,
        byte b => b != 0,
        sbyte b => b != 0,
        short s => s != 0,
        ushort s => s != 0,
        int i => i != 0,
        uint i => i != 0,
        long l => l != 0,
        ulong l => l != 0,
        float f => MathF.Abs(f) >= 0.001f,
        double d => Math.Abs(d) >= 0.001,
        _ => false
    };
}

static float ReadFloat(object? value)
{
    if (value is null)
    {
        return 0f;
    }

    return value switch
    {
        float f => f,
        double d => (float)d,
        int i => i,
        long l => l,
        _ => Convert.ToSingle(value)
    };
}

static int ReadInt(object? value)
{
    if (value is null)
    {
        return 0;
    }

    return value switch
    {
        int i => i,
        short s => s,
        long l => (int)l,
        float f => (int)f,
        double d => (int)d,
        _ => Convert.ToInt32(value)
    };
}

static string ReadString(object? value)
{
    return value?.ToString() ?? string.Empty;
}

static void WriteOverlayPayload(
    ArrayBufferWriter<byte> buffer,
    TelemetryDelta telemetry,
    bool writeTelemetry,
    bool telemetryFull,
    ParticipantMapDelta mapDelta,
    RaceListsDelta listsDelta,
    int playerCarIdx,
    string trackKey,
    bool writeSession,
    string sessionType,
    int estimatedLaps,
    int strengthOfField,
    float trackLengthMeters,
    DataSourceMode dataMode)
{
    using var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions
    {
        Indented = false,
        SkipValidation = true
    });

    writer.WriteStartObject();
    writer.WriteString("type", "overlay_update");
    writer.WriteNumber("ts", telemetry.TimestampMs);
    writer.WriteString("source", dataMode == DataSourceMode.Mock ? "mock" : "live");

    if (writeTelemetry)
    {
        writer.WriteStartObject("telemetry");
        writer.WriteString("mode", telemetryFull ? "full" : "delta");

        if (telemetryFull || telemetry.RpmChanged)
        {
            writer.WriteNumber("rpm", telemetry.Rpm);
        }

        if (telemetryFull || telemetry.GearChanged)
        {
            writer.WriteNumber("gear", telemetry.Gear);
        }

        if (telemetryFull || telemetry.SpeedChanged)
        {
            writer.WriteNumber("speedKph", telemetry.SpeedKph);
        }

        if (telemetryFull || telemetry.ThrottleChanged)
        {
            writer.WriteNumber("throttle", telemetry.Throttle);
        }

        if (telemetryFull || telemetry.BrakeChanged)
        {
            writer.WriteNumber("brake", telemetry.Brake);
        }

        if (telemetryFull || telemetry.ClutchChanged)
        {
            writer.WriteNumber("clutch", telemetry.Clutch);
        }

        if (telemetryFull || telemetry.SteeringChanged)
        {
            writer.WriteNumber("steeringDeg", telemetry.SteeringDeg);
        }

        if (telemetryFull || telemetry.TcActiveChanged)
        {
            writer.WriteBoolean("tcActive", telemetry.TcActive);
        }

        if (telemetryFull || telemetry.AbsActiveChanged)
        {
            writer.WriteBoolean("absActive", telemetry.AbsActive);
        }

        writer.WriteEndObject();
    }

    if (mapDelta.HasChanges)
    {
        writer.WriteStartObject("map");
        writer.WriteBoolean("full", mapDelta.IsFull);
        writer.WriteNumber("playerCarIdx", playerCarIdx);
        writer.WriteStartArray("cars");

        for (var i = 0; i < mapDelta.Count; i++)
        {
            writer.WriteStartArray();
            writer.WriteNumberValue(mapDelta.ChangedCarIdx[i]);
            writer.WriteRawValue(mapDelta.ChangedLapPct[i].ToString("0.0000", CultureInfo.InvariantCulture));
            writer.WriteEndArray();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    if (writeSession)
    {
        writer.WriteStartObject("session");
        writer.WriteString("trackKey", trackKey);
        writer.WriteString("sessionType", sessionType);
        writer.WriteNumber("estimatedLaps", estimatedLaps);
        writer.WriteNumber("sof", strengthOfField);
        writer.WriteNumber("trackLengthMeters", trackLengthMeters);
        writer.WriteEndObject();
    }

    if (listsDelta.HasChanges)
    {
        writer.WriteStartObject("lists");
        writer.WriteBoolean("full", listsDelta.IsFull);
        writer.WriteNumber("playerCarIdx", playerCarIdx);

        writer.WriteStartArray("standing");
        for (var i = 0; i < listsDelta.StandingCount; i++)
        {
            ref readonly var row = ref listsDelta.StandingRows[i];
            writer.WriteStartArray();
            writer.WriteNumberValue(row.CarIdx);
            writer.WriteNumberValue(row.Position);
            writer.WriteNumberValue(row.ClassPosition);
            writer.WriteNumberValue(row.LapCompleted);
            writer.WriteRawValue(row.LapPct.ToString("0.0000", CultureInfo.InvariantCulture));
            writer.WriteNumberValue(row.TireCompound);
            writer.WriteNumberValue(row.Incidents);
            writer.WriteStringValue(row.CountryCode);
            writer.WriteNumberValue(row.ClassId);
            writer.WriteStringValue(row.DriverName);
            writer.WriteNumberValue(row.IRating);
            writer.WriteStringValue(row.CarBrand);
            writer.WriteBooleanValue(row.IsInPit);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();

        writer.WriteStartArray("relative");
        for (var i = 0; i < listsDelta.RelativeCount; i++)
        {
            ref readonly var row = ref listsDelta.RelativeRows[i];
            writer.WriteStartArray();
            writer.WriteNumberValue(row.CarIdx);
            writer.WriteNumberValue(row.Position);
            writer.WriteNumberValue(row.ClassPosition);
            writer.WriteRawValue(row.DeltaLaps.ToString("0.0000", CultureInfo.InvariantCulture));
            writer.WriteNumberValue(row.TireCompound);
            writer.WriteNumberValue(row.Incidents);
            writer.WriteStringValue(row.CountryCode);
            writer.WriteNumberValue(row.ClassId);
            writer.WriteStringValue(row.DriverName);
            writer.WriteNumberValue(row.IRating);
            writer.WriteStringValue(row.CarBrand);
            writer.WriteBooleanValue(row.IsInPit);
            writer.WriteEndArray();
        }
        writer.WriteEndArray();

        writer.WriteEndObject();
    }

    writer.WriteEndObject();
    writer.Flush();
}

readonly record struct TelemetrySnapshot(
    float Rpm,
    int Gear,
    float SpeedKph,
    float Throttle,
    float Brake,
    float Clutch,
    float SteeringDeg,
    bool TcActive,
    bool AbsActive,
    long TimestampMs)
{
    public static TelemetrySnapshot Empty => new(0f, 0, 0f, 0f, 0f, 0f, 0f, false, false, 0L);
}

readonly record struct TelemetryDelta(
    float Rpm,
    int Gear,
    float SpeedKph,
    float Throttle,
    float Brake,
    float Clutch,
    float SteeringDeg,
    bool TcActive,
    bool AbsActive,
    long TimestampMs,
    bool RpmChanged,
    bool GearChanged,
    bool SpeedChanged,
    bool ThrottleChanged,
    bool BrakeChanged,
    bool ClutchChanged,
    bool SteeringChanged,
    bool TcActiveChanged,
    bool AbsActiveChanged)
{
    public bool HasChanges => RpmChanged || GearChanged || SpeedChanged || ThrottleChanged || BrakeChanged || ClutchChanged || SteeringChanged || TcActiveChanged || AbsActiveChanged;

    public static TelemetryDelta From(TelemetrySnapshot previous, TelemetrySnapshot current, bool hasPrevious)
    {
        if (!hasPrevious)
        {
            return new TelemetryDelta(
                current.Rpm,
                current.Gear,
                current.SpeedKph,
                current.Throttle,
                current.Brake,
                current.Clutch,
                current.SteeringDeg,
                current.TcActive,
                current.AbsActive,
                current.TimestampMs,
                RpmChanged: true,
                GearChanged: true,
                SpeedChanged: true,
                ThrottleChanged: true,
                BrakeChanged: true,
                ClutchChanged: true,
                SteeringChanged: true,
                TcActiveChanged: true,
                AbsActiveChanged: true);
        }

        return new TelemetryDelta(
            current.Rpm,
            current.Gear,
            current.SpeedKph,
            current.Throttle,
            current.Brake,
            current.Clutch,
            current.SteeringDeg,
            current.TcActive,
            current.AbsActive,
            current.TimestampMs,
            RpmChanged: previous.Rpm != current.Rpm,
            GearChanged: previous.Gear != current.Gear,
            SpeedChanged: previous.SpeedKph != current.SpeedKph,
            ThrottleChanged: MathF.Abs(previous.Throttle - current.Throttle) >= 0.003f,
            BrakeChanged: MathF.Abs(previous.Brake - current.Brake) >= 0.003f,
            ClutchChanged: MathF.Abs(previous.Clutch - current.Clutch) >= 0.003f,
            SteeringChanged: MathF.Abs(previous.SteeringDeg - current.SteeringDeg) >= 0.15f,
            TcActiveChanged: previous.TcActive != current.TcActive,
            AbsActiveChanged: previous.AbsActive != current.AbsActive);
    }
}

readonly record struct ParticipantMapDelta(bool IsFull, int Count, int[] ChangedCarIdx, float[] ChangedLapPct)
{
    public bool HasChanges => Count > 0;
}

readonly record struct RaceListsDelta(
    bool IsFull,
    int StandingCount,
    StandingRow[] StandingRows,
    int RelativeCount,
    RelativeRow[] RelativeRows)
{
    public bool HasChanges => StandingCount > 0 || RelativeCount > 0;
}

struct StandingRow
{
    public int CarIdx;
    public int Position;
    public int ClassPosition;
    public int LapCompleted;
    public float LapPct;
    public int TireCompound;
    public int Incidents;
    public string CountryCode;
    public int ClassId;
    public string DriverName;
    public int IRating;
    public string CarBrand;
    public bool IsInPit;
}

struct RelativeRow
{
    public int CarIdx;
    public int Position;
    public int ClassPosition;
    public float DeltaLaps;
    public int TireCompound;
    public int Incidents;
    public string CountryCode;
    public int ClassId;
    public string DriverName;
    public int IRating;
    public string CarBrand;
    public bool IsInPit;
}

readonly record struct MockFrame(
    TelemetrySnapshot Telemetry,
    int PlayerCarIdx,
    string TrackKey,
    string SessionType,
    int EstimatedLaps,
    int StrengthOfField,
    float TrackLengthMeters,
    float[] CarIdxLapDistPct,
    int[] CarIdxPosition,
    int[] CarIdxClassPosition,
    int[] CarIdxClassId,
    string[] CarIdxDriverName,
    int[] CarIdxIRating,
    string[] CarIdxCarBrand,
    int[] CarIdxLapCompleted,
    int[] CarIdxTireCompound,
    int[] CarIdxIncidentCount,
    string[] CarIdxCountryCode,
    int[] CarIdxTrackSurface);

sealed class MockTelemetryGenerator
{
    private const int MaxCarsLocal = 64;
    private const int LoopHzLocal = 60;

    private readonly int _carCount;
    private readonly float[] _lapPct;
    private readonly int[] _lapCompleted;
    private readonly int[] _position;
    private readonly int[] _classPosition;
    private readonly int[] _classId;
    private readonly string[] _driverName;
    private readonly int[] _iRating;
    private readonly string[] _carBrand;
    private readonly int[] _tireCompound;
    private readonly int[] _incidentCount;
    private readonly string[] _countryCodes;
    private readonly int[] _trackSurface;
    private readonly float[] _speedLapsPerSecond;
    private readonly int _playerCarIdx;
    private int _tick;

    public MockTelemetryGenerator(int carCount)
    {
        _carCount = Math.Clamp(carCount, 6, MaxCarsLocal);
        _lapPct = new float[MaxCarsLocal];
        _lapCompleted = new int[MaxCarsLocal];
        _position = new int[MaxCarsLocal];
        _classPosition = new int[MaxCarsLocal];
        _classId = new int[MaxCarsLocal];
        _driverName = new string[MaxCarsLocal];
        _iRating = new int[MaxCarsLocal];
        _carBrand = new string[MaxCarsLocal];
        _tireCompound = new int[MaxCarsLocal];
        _incidentCount = new int[MaxCarsLocal];
        _countryCodes = new string[MaxCarsLocal];
        _trackSurface = new int[MaxCarsLocal];
        _speedLapsPerSecond = new float[MaxCarsLocal];
        _playerCarIdx = 0;
        string[] seedCountries = ["ES", "PT", "FR", "IT", "GB", "DE", "NL", "US", "BR", "AR", "MX", "JP", "AU", "SE", "FI", "NO"];

        for (var i = 0; i < _carCount; i++)
        {
            _lapPct[i] = i / (float)_carCount;
            _lapCompleted[i] = 0;
            _tireCompound[i] = i % 2;
            _incidentCount[i] = 0;
            _countryCodes[i] = seedCountries[i % seedCountries.Length];
            _trackSurface[i] = 3;
            _classId[i] = i % 3;
            _driverName[i] = i switch
            {
                0 => "Sindre Setsaas",
                1 => "Matthew Naylor",
                2 => "Neil Cooper",
                3 => "Istvan Fodor",
                4 => "Rick Zwieten",
                5 => "Alexandr Fescov",
                _ => $"Driver {i:00}"
            };
            _iRating[i] = 1700 + (i * 220) + ((i % 3) * 170);
            _carBrand[i] = (i % 5) switch
            {
                0 => "BMW",
                1 => "Porsche",
                2 => "Audi",
                3 => "Mercedes",
                _ => "Ferrari"
            };

            var classTrait = _classId[i] switch
            {
                0 => 1.05f,
                1 => 0.98f,
                _ => 0.92f
            };

            var driverTrait = 0.94f + ((i % 7) * 0.025f);
            _speedLapsPerSecond[i] = classTrait * driverTrait;
        }

        for (var i = _carCount; i < MaxCarsLocal; i++)
        {
            _lapPct[i] = -1f;
            _position[i] = 0;
            _classPosition[i] = 0;
            _lapCompleted[i] = 0;
            _classId[i] = -1;
            _driverName[i] = "--";
            _iRating[i] = -1;
            _carBrand[i] = "--";
            _tireCompound[i] = -1;
            _incidentCount[i] = -1;
            _countryCodes[i] = "--";
            _trackSurface[i] = -1;
        }
    }

    public MockFrame Next()
    {
        _tick++;
        const float dt = 1f / LoopHzLocal;

        for (var i = 0; i < _carCount; i++)
        {
            var classBasePace = _classId[i] switch
            {
                0 => 0.00755f,
                1 => 0.00700f,
                _ => 0.00635f
            };

            var variance = 1f + MathF.Sin((_tick * 0.026f) + (i * 0.41f)) * 0.16f;
            var attackPulse = ((_tick + (i * 37)) % 600) < 95 ? 1.18f : 1f;
            var mistakePulse = ((_tick + (i * 53)) % 900) > 820 ? 0.74f : 1f;
            var progress = _lapPct[i] + (classBasePace * _speedLapsPerSecond[i] * variance * attackPulse * mistakePulse * dt);

            if (progress >= 1f)
            {
                progress -= 1f;
                _lapCompleted[i]++;
            }

            _lapPct[i] = progress;

            if (_tick % (360 + (i * 11)) == 0)
            {
                var nextCompound = _tireCompound[i] + 1;
                if (nextCompound > 4)
                {
                    nextCompound = 0;
                }

                _tireCompound[i] = nextCompound;
            }

            if (_tick % (1200 + (i * 15)) == 0)
            {
                _incidentCount[i] = Math.Max(0, _incidentCount[i]) + 1;
            }
        }

        for (var i = 0; i < _carCount; i++)
        {
            var rank = 1;
            var myProgress = _lapCompleted[i] + _lapPct[i];

            for (var j = 0; j < _carCount; j++)
            {
                if (i == j)
                {
                    continue;
                }

                var otherProgress = _lapCompleted[j] + _lapPct[j];
                if (otherProgress > myProgress)
                {
                    rank++;
                }
            }

            _position[i] = rank;
            var classRank = 1;
            var myClass = _classId[i];
            for (var j = 0; j < _carCount; j++)
            {
                if (i == j || _classId[j] != myClass)
                {
                    continue;
                }

                var otherProgress = _lapCompleted[j] + _lapPct[j];
                if (otherProgress > myProgress)
                {
                    classRank++;
                }
            }

            _classPosition[i] = classRank;
        }

        var playerPct = _lapPct[_playerCarIdx];
        var playerSpeedKph = 230f + MathF.Sin(_tick * 0.025f) * 18f;
        var playerGear = playerSpeedKph < 50f ? 2 : playerSpeedKph < 90f ? 3 : playerSpeedKph < 130f ? 4 : playerSpeedKph < 175f ? 5 : 6;
        var playerRpm = 4200f + (playerSpeedKph * 31f) + MathF.Sin(playerPct * MathF.PI * 8f) * 280f;
        var throttle = 0.62f + MathF.Sin(_tick * 0.07f) * 0.32f;
        if (throttle < 0f) throttle = 0f;
        if (throttle > 1f) throttle = 1f;
        var brake = MathF.Max(0f, MathF.Sin((_tick * 0.03f) + 1.2f) * 0.75f - 0.45f);
        var clutch = MathF.Max(0f, MathF.Sin((_tick * 0.012f) + 2.5f) * 0.5f - 0.45f);
        var steeringDeg = MathF.Sin((_tick * 0.09f) + (playerPct * 3f)) * 380f;
        var tcActive = throttle > 0.72f && MathF.Sin(_tick * 0.24f) > 0.35f;
        var absActive = brake > 0.4f && MathF.Cos(_tick * 0.26f) > 0.35f;

        var telemetry = new TelemetrySnapshot(
            Rpm: playerRpm,
            Gear: playerGear,
            SpeedKph: playerSpeedKph,
            Throttle: throttle,
            Brake: brake,
            Clutch: clutch,
            SteeringDeg: steeringDeg,
            TcActive: tcActive,
            AbsActive: absActive,
            TimestampMs: Stopwatch.GetTimestamp());

        return new MockFrame(
            Telemetry: telemetry,
            PlayerCarIdx: _playerCarIdx,
            TrackKey: "sample-road",
            SessionType: ((_tick / (LoopHzLocal * 45)) % 3) switch { 0 => "PRACTICE", 1 => "QUALIFY", _ => "RACE" },
            EstimatedLaps: 24,
            StrengthOfField: 2365,
            TrackLengthMeters: 5143f,
            CarIdxLapDistPct: _lapPct,
            CarIdxPosition: _position,
            CarIdxClassPosition: _classPosition,
            CarIdxClassId: _classId,
            CarIdxDriverName: _driverName,
            CarIdxIRating: _iRating,
            CarIdxCarBrand: _carBrand,
            CarIdxLapCompleted: _lapCompleted,
            CarIdxTireCompound: _tireCompound,
            CarIdxIncidentCount: _incidentCount,
            CarIdxCountryCode: _countryCodes,
            CarIdxTrackSurface: _trackSurface);
    }
}

sealed class ParticipantMapState
{
    private const int MaxCars = 64;
    private const int MapUpdateDivisor = 1;
    private const float LapChangeThreshold = 0.00001f;

    private readonly float[] _previousLapPct;
    private readonly bool[] _knownCar;
    private readonly int[] _changedCarIdx;
    private readonly float[] _changedLapPct;

    public ParticipantMapState(int maxCars)
    {
        _previousLapPct = new float[maxCars];
        _knownCar = new bool[maxCars];
        _changedCarIdx = new int[maxCars];
        _changedLapPct = new float[maxCars];
    }

    public void Reset()
    {
        Array.Fill(_knownCar, false);
        Array.Fill(_previousLapPct, 0f);
    }

    public ParticipantMapDelta BuildDelta(object? lapPctObject, int playerCarIdx, int tick, bool forceFull)
    {
        if (!forceFull && tick % MapUpdateDivisor != 0)
        {
            return new ParticipantMapDelta(false, 0, _changedCarIdx, _changedLapPct);
        }

        if (lapPctObject is not float[] lapPct)
        {
            return new ParticipantMapDelta(false, 0, _changedCarIdx, _changedLapPct);
        }

        var count = 0;
        var max = Math.Min(lapPct.Length, _previousLapPct.Length);

        for (var i = 0; i < max; i++)
        {
            var current = lapPct[i];
            var inRaceRange = current is >= 0f and <= 1.5f;

            if (!inRaceRange)
            {
                if (_knownCar[i])
                {
                    _knownCar[i] = false;
                    _previousLapPct[i] = 0f;
                    _changedCarIdx[count] = i;
                    _changedLapPct[count] = -1f;
                    count++;
                }

                continue;
            }

            var clamped = current > 1f ? current - MathF.Floor(current) : current;
            var changed = forceFull || !_knownCar[i] || MathF.Abs(_previousLapPct[i] - clamped) >= LapChangeThreshold;

            if (changed)
            {
                _knownCar[i] = true;
                _previousLapPct[i] = clamped;
                _changedCarIdx[count] = i;
                _changedLapPct[count] = clamped;
                count++;
            }
        }

        if (playerCarIdx is >= 0 and < MaxCars && !_knownCar[playerCarIdx])
        {
            _knownCar[playerCarIdx] = true;
        }

        return new ParticipantMapDelta(forceFull, count, _changedCarIdx, _changedLapPct);
    }
}

sealed class RaceListsState
{
    private const int MaxCarsLocal = 64;
    private const int ListsUpdateDivisor = 6;
    private readonly StandingRow[] _standingRows;
    private readonly RelativeRow[] _relativeRows;

    public RaceListsState(int maxCars)
    {
        _standingRows = new StandingRow[maxCars];
        _relativeRows = new RelativeRow[maxCars];
    }

    public void Reset()
    {
        Array.Clear(_standingRows);
        Array.Clear(_relativeRows);
    }

    public RaceListsDelta BuildDelta(
        object? carPositionObject,
        object? classPositionObject,
        object? classIdObject,
        object? driverNameObject,
        object? iratingObject,
        object? carBrandObject,
        object? lapCompletedObject,
        object? lapPctObject,
        object? tireCompoundObject,
        object? incidentsObject,
        object? countryObject,
        object? driverInfoObject,
        object? trackSurfaceObject,
        int playerCarIdx,
        int tick,
        bool forceFull)
    {
        if (!forceFull && tick % ListsUpdateDivisor != 0)
        {
            return new RaceListsDelta(false, 0, _standingRows, 0, _relativeRows);
        }

        var lapCompleted = ConvertToIntArray(lapCompletedObject);
        var lapPct = ConvertToFloatArray(lapPctObject);

        if (lapCompleted is null ||
            lapPct is null)
        {
            return new RaceListsDelta(false, 0, _standingRows, 0, _relativeRows);
        }

        var tireCompound = ConvertToIntArray(tireCompoundObject);
        var incidents = ConvertToIntArray(incidentsObject);
        var countries = ConvertToStringArray(countryObject);
        var classIds = ConvertToIntArray(classIdObject);
        var driverNames = ConvertToStringArray(driverNameObject);
        var iratings = ConvertToIntArray(iratingObject);
        var carBrands = ConvertToStringArray(carBrandObject);
        var trackSurface = ConvertToIntArray(trackSurfaceObject);
        var driverInfoByCarIdx = ParseDriverInfoByCarIdx(driverInfoObject);

        if (driverInfoByCarIdx is not null)
        {
            driverNames = MergeDriverNames(driverNames, driverInfoByCarIdx);
            iratings = MergeIRatings(iratings, driverInfoByCarIdx);
            carBrands = MergeCarBrands(carBrands, driverInfoByCarIdx);
            countries = MergeCountries(countries, driverInfoByCarIdx);
        }

        if (LooksLikeUnknownCompoundArray(tireCompound, standingSourceCountHint: Math.Max(1, lapCompleted.Length)))
        {
            tireCompound = null;
        }

        var max = Math.Min(lapCompleted.Length, lapPct.Length);
        var hasLapCompleted = lapCompleted.Length >= max;
        var hasLapPct = lapPct.Length >= max;
        var activeOnTrackCount = 0;
        if (hasLapPct)
        {
            for (var i = 0; i < max; i++)
            {
                var value = lapPct[i];
                if (value is >= 0f and <= 1.5f)
                {
                    activeOnTrackCount++;
                }
            }
        }

        var playerInRange = playerCarIdx >= 0 && playerCarIdx < max;
        var onlyPlayerOnTrack = playerInRange && activeOnTrackCount <= 1;
        var standingCount = 0;

        if (onlyPlayerOnTrack)
        {
            var playerLapCompleted = hasLapCompleted && playerInRange ? lapCompleted[playerCarIdx] : 0;
            if (playerLapCompleted < 0)
            {
                playerLapCompleted = 0;
            }

            var playerLapPct = hasLapPct && playerInRange ? lapPct[playerCarIdx] : 0f;
            if (playerLapPct < 0f || playerLapPct > 1.5f)
            {
                playerLapPct = 0f;
            }

            _standingRows[standingCount] = new StandingRow
            {
                CarIdx = playerCarIdx,
                Position = 1,
                ClassPosition = 1,
                LapCompleted = playerLapCompleted,
                LapPct = playerLapPct > 1f ? playerLapPct - MathF.Floor(playerLapPct) : playerLapPct,
                TireCompound = ReadIndexedOrDefault(tireCompound, playerCarIdx, -1),
                Incidents = ReadIndexedOrDefault(incidents, playerCarIdx, -1),
                CountryCode = ReadCountryCode(countries, playerCarIdx),
                ClassId = ReadIndexedOrDefault(classIds, playerCarIdx, -1),
                DriverName = ReadIndexedOrDefault(driverNames, playerCarIdx, $"Driver {playerCarIdx:00}"),
                IRating = ReadIndexedOrDefault(iratings, playerCarIdx, -1),
                CarBrand = ReadIndexedOrDefault(carBrands, playerCarIdx, "--"),
                IsInPit = IsInPit(trackSurface, playerCarIdx)
            };
            standingCount++;
        }

        for (var carIdx = 0; carIdx < max && !onlyPlayerOnTrack; carIdx++)
        {
            var pct = hasLapPct ? lapPct[carIdx] : -1f;
            var lapCompletedValue = hasLapCompleted ? lapCompleted[carIdx] : 0;

            if (pct < 0f || pct > 1.5f)
            {
                continue;
            }

            if (lapCompletedValue < 0)
            {
                lapCompletedValue = 0;
            }

            _standingRows[standingCount] = new StandingRow
            {
                CarIdx = carIdx,
                Position = 0,
                ClassPosition = 0,
                LapCompleted = lapCompletedValue,
                LapPct = pct > 1f ? pct - MathF.Floor(pct) : pct,
                TireCompound = ReadIndexedOrDefault(tireCompound, carIdx, -1),
                Incidents = ReadIndexedOrDefault(incidents, carIdx, -1),
                CountryCode = ReadCountryCode(countries, carIdx),
                ClassId = ReadIndexedOrDefault(classIds, carIdx, -1),
                DriverName = ReadIndexedOrDefault(driverNames, carIdx, $"Driver {carIdx:00}"),
                IRating = ReadIndexedOrDefault(iratings, carIdx, -1),
                CarBrand = ReadIndexedOrDefault(carBrands, carIdx, "--"),
                IsInPit = IsInPit(trackSurface, carIdx)
            };

            standingCount++;
        }

        SortStandingRows(standingCount);
        AssignPositions(standingCount);

        var playerProgress = 0f;
        var playerStandingIndex = -1;

        for (var i = 0; i < standingCount; i++)
        {
            if (_standingRows[i].CarIdx == playerCarIdx)
            {
                playerStandingIndex = i;
                playerProgress = _standingRows[i].LapCompleted + _standingRows[i].LapPct;
                break;
            }
        }

        if (playerStandingIndex < 0 && playerCarIdx >= 0 && playerCarIdx < max && standingCount < _standingRows.Length)
        {
            var playerLapCompleted = hasLapCompleted ? lapCompleted[playerCarIdx] : 0;
            if (playerLapCompleted < 0)
            {
                playerLapCompleted = 0;
            }

            var playerLapPct = hasLapPct ? lapPct[playerCarIdx] : 0f;
            if (playerLapPct < 0f || playerLapPct > 1.5f)
            {
                playerLapPct = 0f;
            }

            _standingRows[standingCount] = new StandingRow
            {
                CarIdx = playerCarIdx,
                Position = 0,
                ClassPosition = 0,
                LapCompleted = playerLapCompleted,
                LapPct = playerLapPct > 1f ? playerLapPct - MathF.Floor(playerLapPct) : playerLapPct,
                TireCompound = ReadIndexedOrDefault(tireCompound, playerCarIdx, -1),
                Incidents = ReadIndexedOrDefault(incidents, playerCarIdx, -1),
                CountryCode = ReadCountryCode(countries, playerCarIdx),
                ClassId = ReadIndexedOrDefault(classIds, playerCarIdx, -1),
                DriverName = ReadIndexedOrDefault(driverNames, playerCarIdx, $"Driver {playerCarIdx:00}"),
                IRating = ReadIndexedOrDefault(iratings, playerCarIdx, -1),
                CarBrand = ReadIndexedOrDefault(carBrands, playerCarIdx, "--"),
                IsInPit = IsInPit(trackSurface, playerCarIdx)
            };
            standingCount++;
            SortStandingRows(standingCount);
            AssignPositions(standingCount);

            for (var i = 0; i < standingCount; i++)
            {
                if (_standingRows[i].CarIdx == playerCarIdx)
                {
                    playerStandingIndex = i;
                    playerProgress = _standingRows[i].LapCompleted + _standingRows[i].LapPct;
                    break;
                }
            }
        }

        if (playerStandingIndex < 0)
        {
            if (playerCarIdx >= 0 && playerCarIdx < max)
            {
                var playerLapCompleted = hasLapCompleted ? lapCompleted[playerCarIdx] : 0;
                if (playerLapCompleted < 0)
                {
                    playerLapCompleted = 0;
                }

                var playerLapPct = hasLapPct ? lapPct[playerCarIdx] : 0f;
                if (playerLapPct < 0f || playerLapPct > 1.5f)
                {
                    playerLapPct = 0f;
                }

                playerProgress = playerLapCompleted + playerLapPct;
            }

            playerStandingIndex = Math.Min(standingCount - 1, 0);
        }

        var relativeCount = 0;
        if (standingCount > 0)
        {
            var start = Math.Max(0, playerStandingIndex - 3);
            var end = Math.Min(standingCount - 1, playerStandingIndex + 3);

            for (var i = start; i <= end; i++)
            {
                ref readonly var row = ref _standingRows[i];
                var progress = row.LapCompleted + row.LapPct;
                _relativeRows[relativeCount] = new RelativeRow
                {
                    CarIdx = row.CarIdx,
                    Position = row.Position,
                    ClassPosition = row.ClassPosition,
                    DeltaLaps = progress - playerProgress,
                    TireCompound = row.TireCompound,
                    Incidents = row.Incidents,
                    CountryCode = row.CountryCode,
                    ClassId = row.ClassId,
                    DriverName = row.DriverName,
                    IRating = row.IRating,
                    CarBrand = row.CarBrand,
                    IsInPit = row.IsInPit
                };
                relativeCount++;
            }
        }

        return new RaceListsDelta(forceFull, standingCount, _standingRows, relativeCount, _relativeRows);
    }

    private static int ReadIndexedOrDefault(int[]? values, int idx, int fallback)
    {
        if (values is null || idx < 0 || idx >= values.Length)
        {
            return fallback;
        }

        return values[idx];
    }

    private static bool IsInPit(int[]? trackSurface, int carIdx)
    {
        if (trackSurface is null || carIdx < 0 || carIdx >= trackSurface.Length)
        {
            return false;
        }

        return trackSurface[carIdx] == 1;
    }

    private static string ReadCountryCode(string[]? values, int idx)
    {
        if (values is null || idx < 0 || idx >= values.Length)
        {
            return "--";
        }

        var raw = values[idx] ?? "--";
        raw = raw.Trim();
        if (raw.Length == 2 && char.IsLetter(raw[0]) && char.IsLetter(raw[1]))
        {
            return raw.ToUpperInvariant();
        }

        return "--";
    }

    private static string ReadIndexedOrDefault(string[]? values, int idx, string fallback)
    {
        if (values is null || idx < 0 || idx >= values.Length)
        {
            return fallback;
        }

        var value = values[idx] ?? fallback;
        value = value.Trim();
        return value.Length == 0 ? fallback : value;
    }

    private static int[]? ConvertToIntArray(object? value)
    {
        if (value is null)
        {
            return null;
        }

        if (value is int[] direct)
        {
            return direct;
        }

        if (value is not Array array)
        {
            return null;
        }

        var result = new int[array.Length];
        for (var i = 0; i < array.Length; i++)
        {
            result[i] = ConvertToInt(array.GetValue(i));
        }

        return result;
    }

    private static float[]? ConvertToFloatArray(object? value)
    {
        if (value is null)
        {
            return null;
        }

        if (value is float[] direct)
        {
            return direct;
        }

        if (value is not Array array)
        {
            return null;
        }

        var result = new float[array.Length];
        for (var i = 0; i < array.Length; i++)
        {
            result[i] = ConvertToFloat(array.GetValue(i));
        }

        return result;
    }

    private static string[]? ConvertToStringArray(object? value)
    {
        if (value is null)
        {
            return null;
        }

        if (value is string[] direct)
        {
            return direct;
        }

        if (value is not Array array)
        {
            return null;
        }

        var result = new string[array.Length];
        for (var i = 0; i < array.Length; i++)
        {
            var raw = array.GetValue(i)?.ToString() ?? string.Empty;
            result[i] = raw.Trim();
        }

        return result;
    }

    private static int ConvertToInt(object? value)
    {
        if (value is null)
        {
            return -1;
        }

        return value switch
        {
            int v => v,
            short v => v,
            ushort v => v,
            byte v => v,
            sbyte v => v,
            long v => (int)v,
            uint v => (int)v,
            ulong v => (int)v,
            float v => (int)MathF.Round(v),
            double v => (int)Math.Round(v),
            decimal v => (int)Math.Round(v),
            bool v => v ? 1 : 0,
            _ => ParseIntString(value.ToString())
        };
    }

    private static int ParseIntString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return -1;
        }

        var text = raw.Trim();
        if (int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        if (float.TryParse(text.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var asFloat))
        {
            return (int)MathF.Round(asFloat);
        }

        var normalized = text.ToLowerInvariant();
        if (normalized.Contains("soft", StringComparison.Ordinal)) return 0;
        if (normalized.Contains("med", StringComparison.Ordinal)) return 1;
        if (normalized.Contains("hard", StringComparison.Ordinal)) return 2;
        if (normalized.Contains("inter", StringComparison.Ordinal)) return 3;
        if (normalized.Contains("wet", StringComparison.Ordinal)) return 4;

        return -1;
    }

    private static float ConvertToFloat(object? value)
    {
        if (value is null)
        {
            return -1f;
        }

        return value switch
        {
            float v => v,
            double v => (float)v,
            decimal v => (float)v,
            int v => v,
            short v => v,
            long v => v,
            uint v => v,
            ushort v => v,
            byte v => v,
            sbyte v => v,
            _ => ParseFloatString(value.ToString())
        };
    }

    private static float ParseFloatString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return -1f;
        }

        if (float.TryParse(raw.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed))
        {
            return parsed;
        }

        return -1f;
    }

    private static bool LooksLikeUnknownCompoundArray(int[]? compounds, int standingSourceCountHint)
    {
        if (compounds is null || compounds.Length == 0)
        {
            return false;
        }

        var sample = Math.Min(compounds.Length, Math.Max(8, Math.Min(standingSourceCountHint, 64)));
        if (sample <= 0)
        {
            return false;
        }

        var nonNegative = 0;
        var zeros = 0;
        var nonZero = 0;

        for (var i = 0; i < sample; i++)
        {
            var value = compounds[i];
            if (value < 0)
            {
                continue;
            }

            nonNegative++;
            if (value == 0)
            {
                zeros++;
            }
            else
            {
                nonZero++;
            }
        }

        if (nonNegative == 0)
        {
            return false;
        }

        if (nonZero > 0)
        {
            return false;
        }

        return zeros == nonNegative && nonNegative >= Math.Min(6, sample);
    }

    private static Dictionary<int, DriverInfoMeta>? ParseDriverInfoByCarIdx(object? raw)
    {
        if (raw is null)
        {
            return null;
        }

        if (raw is string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return null;
            }

            var trimmed = text.TrimStart();
            if (!trimmed.StartsWith("{", StringComparison.Ordinal) && !trimmed.StartsWith("[", StringComparison.Ordinal))
            {
                return ParseDriverInfoByCarIdxFromYaml(text);
            }

            try
            {
                using var doc = JsonDocument.Parse(text);
                return ParseDriverInfoByCarIdx(doc.RootElement);
            }
            catch
            {
                return null;
            }
        }

        if (raw is JsonElement element)
        {
            return ParseDriverInfoByCarIdx(element);
        }

        try
        {
            var json = JsonSerializer.Serialize(raw);
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            using var doc = JsonDocument.Parse(json);
            return ParseDriverInfoByCarIdx(doc.RootElement);
        }
        catch
        {
            return null;
        }
    }

    private static Dictionary<int, DriverInfoMeta>? ParseDriverInfoByCarIdxFromYaml(string yaml)
    {
        if (string.IsNullOrWhiteSpace(yaml))
        {
            return null;
        }

        var lines = yaml.Replace("\r", string.Empty).Split('\n');
        var map = new Dictionary<int, DriverInfoMeta>(capacity: 64);
        var inDriversSection = false;
        var currentCarIdx = -1;
        var currentDriverName = string.Empty;
        var currentIRating = -1;
        var currentCarBrand = string.Empty;
        var currentCountry = string.Empty;

        void CommitCurrent()
        {
            if (currentCarIdx < 0)
            {
                return;
            }

            map[currentCarIdx] = new DriverInfoMeta(
                DriverName: currentDriverName.Trim(),
                IRating: currentIRating,
                CarBrand: currentCarBrand.Trim(),
                CountryCode: currentCountry.Trim());
        }

        for (var i = 0; i < lines.Length; i++)
        {
            var rawLine = lines[i];
            if (string.IsNullOrWhiteSpace(rawLine))
            {
                continue;
            }

            var trimmed = rawLine.Trim();
            if (!inDriversSection)
            {
                if (trimmed.Equals("Drivers:", StringComparison.Ordinal))
                {
                    inDriversSection = true;
                }

                continue;
            }

            if (trimmed.StartsWith("SplitTimeInfo:", StringComparison.Ordinal) || trimmed.StartsWith("DriverCar", StringComparison.Ordinal))
            {
                continue;
            }

            if (trimmed.StartsWith("- ", StringComparison.Ordinal))
            {
                CommitCurrent();
                currentCarIdx = -1;
                currentDriverName = string.Empty;
                currentIRating = -1;
                currentCarBrand = string.Empty;
                currentCountry = string.Empty;

                var inline = trimmed[2..].Trim();
                if (inline.Length > 0)
                {
                    ParseYamlDriverProperty(inline, ref currentCarIdx, ref currentDriverName, ref currentIRating, ref currentCarBrand, ref currentCountry);
                }

                continue;
            }

            if (!trimmed.Contains(':', StringComparison.Ordinal))
            {
                continue;
            }

            ParseYamlDriverProperty(trimmed, ref currentCarIdx, ref currentDriverName, ref currentIRating, ref currentCarBrand, ref currentCountry);
        }

        CommitCurrent();
        return map.Count == 0 ? null : map;
    }

    private static void ParseYamlDriverProperty(
        string trimmedLine,
        ref int carIdx,
        ref string driverName,
        ref int iRating,
        ref string carBrand,
        ref string country)
    {
        var separator = trimmedLine.IndexOf(':');
        if (separator <= 0)
        {
            return;
        }

        var key = trimmedLine[..separator].Trim();
        var rawValue = separator + 1 < trimmedLine.Length
            ? trimmedLine[(separator + 1)..].Trim()
            : string.Empty;
        var value = UnquoteYaml(rawValue);

        switch (key)
        {
            case "CarIdx":
                carIdx = ParseIntString(value);
                break;
            case "UserName":
            case "AbbrevName":
                if (string.IsNullOrWhiteSpace(driverName) || key == "UserName")
                {
                    driverName = value;
                }

                break;
            case "IRating":
                iRating = ParseIntString(value);
                break;
            case "CarScreenName":
            case "CarScreenNameShort":
            case "CarPath":
                if (string.IsNullOrWhiteSpace(carBrand) || key == "CarScreenName")
                {
                    carBrand = value;
                }

                break;
            case "LicCountryCode":
            case "CountryCode":
            case "ClubName":
                if (string.IsNullOrWhiteSpace(country) || key == "LicCountryCode")
                {
                    country = value;
                }

                break;
        }
    }

    private static string UnquoteYaml(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var value = raw.Trim();
        if (value.Length >= 2)
        {
            var first = value[0];
            var last = value[^1];
            if ((first == '"' && last == '"') || (first == '\'' && last == '\''))
            {
                return value[1..^1].Trim();
            }
        }

        return value;
    }

    private static Dictionary<int, DriverInfoMeta>? ParseDriverInfoByCarIdx(JsonElement root)
    {
        if (!TryGetDriversArray(root, out var driversArray))
        {
            return null;
        }

        var map = new Dictionary<int, DriverInfoMeta>(capacity: 64);
        foreach (var entry in driversArray.EnumerateArray())
        {
            var carIdx = ReadIntFromJson(entry, "CarIdx", "carIdx");
            if (carIdx < 0)
            {
                continue;
            }

            var userName = ReadStringFromJson(entry, "UserName", "userName", "Name", "name", "AbbrevName", "abbrevName");
            var irating = ReadIntFromJson(entry, "IRating", "iRating", "irating", "UserIRating", "userIRating");
            var carScreen = ReadStringFromJson(entry, "CarScreenName", "carScreenName", "CarScreenNameShort", "carScreenNameShort", "CarClassShortName", "carClassShortName", "CarPath", "carPath");
            var country = ReadStringFromJson(entry, "LicCountryCode", "licCountryCode", "CountryCode", "countryCode", "Country", "country", "ClubName", "clubName");

            map[carIdx] = new DriverInfoMeta(
                DriverName: userName,
                IRating: irating,
                CarBrand: carScreen,
                CountryCode: country);
        }

        return map.Count == 0 ? null : map;
    }

    private static bool TryGetDriversArray(JsonElement root, out JsonElement drivers)
    {
        if (root.ValueKind == JsonValueKind.Object)
        {
            if (root.TryGetProperty("Drivers", out drivers) || root.TryGetProperty("drivers", out drivers))
            {
                return drivers.ValueKind == JsonValueKind.Array;
            }

            if ((root.TryGetProperty("DriverInfo", out var nested) || root.TryGetProperty("driverInfo", out nested)) &&
                nested.ValueKind == JsonValueKind.Object &&
                (nested.TryGetProperty("Drivers", out drivers) || nested.TryGetProperty("drivers", out drivers)) &&
                drivers.ValueKind == JsonValueKind.Array)
            {
                return true;
            }
        }

        drivers = default;
        return false;
    }

    private static int ReadIntFromJson(JsonElement obj, params string[] propertyNames)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return -1;
        }

        foreach (var propertyName in propertyNames)
        {
            if (!obj.TryGetProperty(propertyName, out var prop))
            {
                continue;
            }

            switch (prop.ValueKind)
            {
                case JsonValueKind.Number:
                    if (prop.TryGetInt32(out var i)) return i;
                    if (prop.TryGetInt64(out var l)) return (int)l;
                    break;
                case JsonValueKind.String:
                    return ParseIntString(prop.GetString());
            }
        }

        return -1;
    }

    private static string ReadStringFromJson(JsonElement obj, params string[] propertyNames)
    {
        if (obj.ValueKind != JsonValueKind.Object)
        {
            return string.Empty;
        }

        foreach (var propertyName in propertyNames)
        {
            if (!obj.TryGetProperty(propertyName, out var prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                return (prop.GetString() ?? string.Empty).Trim();
            }

            if (prop.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False)
            {
                return prop.ToString().Trim();
            }
        }

        return string.Empty;
    }

    private static string[]? MergeDriverNames(string[]? baseValues, Dictionary<int, DriverInfoMeta> infoByCarIdx)
    {
        var result = baseValues is null ? new string[MaxCarsLocal] : (string[])baseValues.Clone();

        foreach (var pair in infoByCarIdx)
        {
            var idx = pair.Key;
            if (idx < 0 || idx >= result.Length)
            {
                continue;
            }

            var current = result[idx] ?? string.Empty;
            var fallbackLike = string.IsNullOrWhiteSpace(current) || current.StartsWith("Driver ", StringComparison.OrdinalIgnoreCase);
            if (fallbackLike && !string.IsNullOrWhiteSpace(pair.Value.DriverName))
            {
                result[idx] = pair.Value.DriverName;
            }
        }

        return result;
    }

    private static int[]? MergeIRatings(int[]? baseValues, Dictionary<int, DriverInfoMeta> infoByCarIdx)
    {
        var result = baseValues is null ? CreateDefaultIntArray(MaxCarsLocal, -1) : (int[])baseValues.Clone();

        foreach (var pair in infoByCarIdx)
        {
            var idx = pair.Key;
            if (idx < 0 || idx >= result.Length)
            {
                continue;
            }

            if (result[idx] <= 0 && pair.Value.IRating > 0)
            {
                result[idx] = pair.Value.IRating;
            }
        }

        return result;
    }

    private static string[]? MergeCarBrands(string[]? baseValues, Dictionary<int, DriverInfoMeta> infoByCarIdx)
    {
        var result = baseValues is null ? new string[MaxCarsLocal] : (string[])baseValues.Clone();

        foreach (var pair in infoByCarIdx)
        {
            var idx = pair.Key;
            if (idx < 0 || idx >= result.Length)
            {
                continue;
            }

            var current = result[idx] ?? string.Empty;
            if ((string.IsNullOrWhiteSpace(current) || current == "--") && !string.IsNullOrWhiteSpace(pair.Value.CarBrand))
            {
                result[idx] = pair.Value.CarBrand;
            }
        }

        return result;
    }

    private static string[]? MergeCountries(string[]? baseValues, Dictionary<int, DriverInfoMeta> infoByCarIdx)
    {
        var result = baseValues is null ? new string[MaxCarsLocal] : (string[])baseValues.Clone();

        foreach (var pair in infoByCarIdx)
        {
            var idx = pair.Key;
            if (idx < 0 || idx >= result.Length)
            {
                continue;
            }

            var current = result[idx] ?? string.Empty;
            if ((string.IsNullOrWhiteSpace(current) || current == "--") && !string.IsNullOrWhiteSpace(pair.Value.CountryCode))
            {
                result[idx] = pair.Value.CountryCode;
            }
        }

        return result;
    }

    private static int[] CreateDefaultIntArray(int length, int value)
    {
        var result = new int[length];
        Array.Fill(result, value);
        return result;
    }

    private void SortStandingRows(int count)
    {
        for (var i = 0; i < count - 1; i++)
        {
            for (var j = i + 1; j < count; j++)
            {
                var leftProgress = _standingRows[i].LapCompleted + _standingRows[i].LapPct;
                var rightProgress = _standingRows[j].LapCompleted + _standingRows[j].LapPct;
                if (rightProgress > leftProgress ||
                    (MathF.Abs(rightProgress - leftProgress) < 0.0001f && _standingRows[j].CarIdx < _standingRows[i].CarIdx))
                {
                    var temp = _standingRows[i];
                    _standingRows[i] = _standingRows[j];
                    _standingRows[j] = temp;
                }
            }
        }
    }

    private void AssignPositions(int count)
    {
        var classCounters = new Dictionary<int, int>();
        for (var i = 0; i < count; i++)
        {
            _standingRows[i].Position = i + 1;
            var classId = _standingRows[i].ClassId;
            var nextClassPos = 1;
            if (classCounters.TryGetValue(classId, out var currentClassPos))
            {
                nextClassPos = currentClassPos + 1;
            }

            classCounters[classId] = nextClassPos;
            _standingRows[i].ClassPosition = nextClassPos;
        }
    }
}

readonly record struct DriverInfoMeta(
    string DriverName,
    int IRating,
    string CarBrand,
    string CountryCode);

enum DataSourceMode
{
    Live = 0,
    Mock = 1
}

sealed class DataSourceModeController
{
    private int _mode;

    public DataSourceModeController(DataSourceMode initial)
    {
        _mode = (int)initial;
    }

    public DataSourceMode Mode
    {
        get => (DataSourceMode)Volatile.Read(ref _mode);
        set => Volatile.Write(ref _mode, (int)value);
    }
}

sealed class LocalWebSocketHub : IAsyncDisposable
{
    private readonly HttpListener _listener;
    private readonly DataSourceModeController _modeController;
    private readonly ConcurrentDictionary<int, WebSocket> _clients = new();
    private int _clientId;
    private Task? _acceptLoopTask;

    public LocalWebSocketHub(string prefix, DataSourceModeController modeController)
    {
        _modeController = modeController;
        _listener = new HttpListener();
        _listener.Prefixes.Add(prefix);
    }

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _listener.Start();
        _acceptLoopTask = Task.Run(() => AcceptLoopAsync(cancellationToken), cancellationToken);
        return Task.CompletedTask;
    }

    public async Task BroadcastAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        if (_clients.IsEmpty)
        {
            return;
        }

        foreach (var entry in _clients)
        {
            var socket = entry.Value;

            if (socket.State != WebSocketState.Open)
            {
                RemoveClient(entry.Key, socket);
                continue;
            }

            try
            {
                await socket.SendAsync(payload, WebSocketMessageType.Text, true, cancellationToken);
            }
            catch
            {
                RemoveClient(entry.Key, socket);
            }
        }
    }

    private async Task AcceptLoopAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            HttpListenerContext? context = null;

            try
            {
                context = await _listener.GetContextAsync();
            }
            catch when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch
            {
                continue;
            }

            if (context is null)
            {
                continue;
            }

            if (!context.Request.IsWebSocketRequest)
            {
                await HandleControlRequestAsync(context, cancellationToken);
                continue;
            }

            _ = Task.Run(() => HandleClientAsync(context, cancellationToken), cancellationToken);
        }
    }

    private async Task HandleControlRequestAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        AddCorsHeaders(context.Response);

        if (context.Request.HttpMethod.Equals("OPTIONS", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = 204;
            context.Response.Close();
            return;
        }

        var path = context.Request.Url?.AbsolutePath ?? string.Empty;
        if (!path.Equals("/ws/mode", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = 404;
            context.Response.Close();
            return;
        }

        if (context.Request.HttpMethod.Equals("GET", StringComparison.OrdinalIgnoreCase))
        {
            await WriteModeResponseAsync(context.Response, cancellationToken);
            return;
        }

        if (context.Request.HttpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase))
        {
            using var doc = await JsonDocument.ParseAsync(context.Request.InputStream, cancellationToken: cancellationToken);
            var modeValue = doc.RootElement.TryGetProperty("mode", out var modeProperty)
                ? modeProperty.GetString()
                : null;

            if (string.Equals(modeValue, "mock", StringComparison.OrdinalIgnoreCase))
            {
                _modeController.Mode = DataSourceMode.Mock;
                await WriteModeResponseAsync(context.Response, cancellationToken);
                return;
            }

            if (string.Equals(modeValue, "live", StringComparison.OrdinalIgnoreCase))
            {
                _modeController.Mode = DataSourceMode.Live;
                await WriteModeResponseAsync(context.Response, cancellationToken);
                return;
            }

            context.Response.StatusCode = 400;
            await WriteJsonAsync(context.Response, "{\"error\":\"mode must be 'mock' or 'live'\"}", cancellationToken);
            return;
        }

        context.Response.StatusCode = 405;
        context.Response.Close();
    }

    private static void AddCorsHeaders(HttpListenerResponse response)
    {
        response.Headers["Access-Control-Allow-Origin"] = "*";
        response.Headers["Access-Control-Allow-Methods"] = "GET,POST,OPTIONS";
        response.Headers["Access-Control-Allow-Headers"] = "Content-Type";
    }

    private async Task WriteModeResponseAsync(HttpListenerResponse response, CancellationToken cancellationToken)
    {
        var mode = _modeController.Mode == DataSourceMode.Mock ? "mock" : "live";
        response.StatusCode = 200;
        await WriteJsonAsync(response, $"{{\"mode\":\"{mode}\"}}", cancellationToken);
    }

    private static async Task WriteJsonAsync(HttpListenerResponse response, string json, CancellationToken cancellationToken)
    {
        response.ContentType = "application/json";
        var bytes = System.Text.Encoding.UTF8.GetBytes(json);
        response.ContentLength64 = bytes.Length;
        await response.OutputStream.WriteAsync(bytes, cancellationToken);
        response.Close();
    }

    private async Task HandleClientAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        WebSocket? socket = null;
        var id = Interlocked.Increment(ref _clientId);

        try
        {
            var webSocketContext = await context.AcceptWebSocketAsync(null);
            socket = webSocketContext.WebSocket;
            _clients[id] = socket;

            var tempBuffer = ArrayPool<byte>.Shared.Rent(8);
            try
            {
                while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
                {
                    var receive = await socket.ReceiveAsync(tempBuffer, cancellationToken);
                    if (receive.MessageType == WebSocketMessageType.Close)
                    {
                        break;
                    }
                }
            }
            finally
            {
                ArrayPool<byte>.Shared.Return(tempBuffer);
            }
        }
        catch
        {
            // Cliente desconectado o error de handshake.
        }
        finally
        {
            if (socket is not null)
            {
                RemoveClient(id, socket);
            }
        }
    }

    private void RemoveClient(int clientId, WebSocket socket)
    {
        _clients.TryRemove(clientId, out _);

        if (socket.State == WebSocketState.Open || socket.State == WebSocketState.CloseReceived)
        {
            try
            {
                socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None)
                    .GetAwaiter()
                    .GetResult();
            }
            catch
            {
                // Ignorar errores de cierre.
            }
        }

        socket.Dispose();
    }

    public async ValueTask DisposeAsync()
    {
        if (_listener.IsListening)
        {
            _listener.Stop();
        }

        if (_acceptLoopTask is not null)
        {
            try
            {
                await _acceptLoopTask;
            }
            catch
            {
                // Ignorar excepciones durante cierre.
            }
        }

        foreach (var pair in _clients)
        {
            RemoveClient(pair.Key, pair.Value);
        }

        _listener.Close();
    }
}
