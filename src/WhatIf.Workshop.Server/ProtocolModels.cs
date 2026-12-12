using System.Globalization;
using System.Text.Json;

namespace WhatIf.Workshop.Server;

public static class WorkshopProtocol
{
    public const string Version = "v0";
    public const string ServiceName = "WhatIf.Workshop.Server";

    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        IncludeFields = true
    };

    public static readonly JsonSerializerOptions IndentedJsonOptions = new()
    {
        IncludeFields = true,
        WriteIndented = true
    };

    public static string FormatUtc(DateTime utc)
    {
        DateTime normalized = utc.Kind == DateTimeKind.Utc
            ? utc
            : DateTime.SpecifyKind(utc.ToUniversalTime(), DateTimeKind.Utc);
        return normalized.ToString("O", CultureInfo.InvariantCulture);
    }
}

[Serializable]
public sealed class HealthResponse
{
    public string protocol = WorkshopProtocol.Version;
    public bool ok;
    public string service = WorkshopProtocol.ServiceName;
    public string utc = "";
}

[Serializable]
public sealed class SiteResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string id = "";
    public string name = "";
    public PlotDef[] plots = Array.Empty<PlotDef>();
}

[Serializable]
public sealed class ModulesResponse
{
    public string protocol = WorkshopProtocol.Version;
    public ModuleManifest[] manifests = Array.Empty<ModuleManifest>();
    public ModuleSelection selection = new();
}

[Serializable]
public sealed class ClockResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string utc = "";
    public string source = "";
}

[Serializable]
public sealed class FloorHeaderDef
{
    public int index;
    public double elevation;
    public double height;
    public double slabThickness;
    public string bandId = "";
}

[Serializable]
public sealed class BuildingHeaderResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string id = "";
    public double width;
    public double depth;
    public double slabThickness;
    public int floorCount;
    public double totalHeight;
    public CoreDef core = new();
    public FloorHeaderDef[] floors = Array.Empty<FloorHeaderDef>();
}

[Serializable]
public sealed class FloorResponse
{
    public string protocol = WorkshopProtocol.Version;
    public int index;
    public double elevation;
    public double height;
    public double slabThickness;
    public string bandId = "";
    public ColumnDef[] columns = Array.Empty<ColumnDef>();
    public SlotDef[] slots = Array.Empty<SlotDef>();
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public HomeFloorplan? homeFloorplan;
}

[Serializable]
public sealed class ElevatorResponse
{
    public string protocol = WorkshopProtocol.Version;
    public bool ok;
    public string reason = "";
    public int floorIndex;
    public double x;
    public double y;
    public double z;
    public double durationSeconds;
}

[Serializable]
public sealed class OccupantState
{
    public string occupantId = "";
    public string buildingId = "";
    public int floorIndex;
    public double x;
    public double y;
    public double z;
    public string updatedUtc = "";
}

[Serializable]
public sealed class StateResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string updatedUtc = "";
    public OccupantState[] occupants = Array.Empty<OccupantState>();
}

[Serializable]
public sealed class ErrorResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string error = "";
    public string message = "";
}

[Serializable]
public sealed class ClockEventMessage
{
    public string protocol = WorkshopProtocol.Version;
    public string type = "clock";
    public string utc = "";
    public string source = "";
}

[Serializable]
public sealed class OccupantMovedEventMessage
{
    public string protocol = WorkshopProtocol.Version;
    public string type = "occupant-moved";
    public string occupantId = "";
    public string buildingId = "";
    public string shaftId = "";
    public int fromFloor;
    public int toFloor;
    public int floorIndex;
    public double x;
    public double y;
    public double z;
    public string utc = "";
}

[Serializable]
public sealed class ZonioStateResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string connectionState = "offline";
    public string syncMode = "offline";
    public bool resyncRequired;
    public string lastEventId = "";
    public int gapCount;
    public string updatedUtc = "";
    public string staleSinceUtc = "";
    public string dashboardUrl = "https://localhost:3000/home.html";
    public string runId = "";
    public string mode = "";
    public string runtimeVersion = "";
    public string fwBuildSha = "";
    public string scenarioId = "";
    public string scenarioHash = "";
    public string seed = "";
    public string configHash = "";
    public string inputDatasetHash = "";
    public double simTimeSec = -1.0;
    public long simTick;
    public double pwmPct;
    public double measuredLux;
    public double canopyTempC;
    public double ambientTempC;
    public string safetyMode = "";
    public string sampleQuality = "stale";
    public int warnCount;
    public int errorCount;
    public string verdict = "INCONCLUSIVE";
    public string labActivityState = "idle";
    public string activeTicketId = "";
    public string pendingDecisionSummary = "";
}

[Serializable]
public sealed class ZonioSeriesPoint
{
    public long seq;
    public string tsWall = "";
    public double simTimeSec = -1.0;
    public double pwmPct;
    public double measuredLux;
    public double canopyTempC;
    public string quality = "ok";
}

[Serializable]
public sealed class ZonioSeriesResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string runId = "";
    public bool resetSeries;
    public ZonioSeriesPoint[] points = Array.Empty<ZonioSeriesPoint>();
}

[Serializable]
public sealed class ZonioRunSummary
{
    public string runId = "";
    public string scenarioId = "";
    public string profileId = "";
    public string verdict = "";
    public double durationSec;
    public int observations;
    public string baselineRunId = "";
    public string candidateRunId = "";
    public string evidencePath = "";
}

[Serializable]
public sealed class ZonioRunsResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string currentRunId = "";
    public ZonioRunSummary[] runs = Array.Empty<ZonioRunSummary>();
}

[Serializable]
public sealed class ZonioStateEventMessage
{
    public string protocol = WorkshopProtocol.Version;
    public string type = "zonio-state";
    public ZonioStateResponse state = new();
}

[Serializable]
public sealed class ZonioUnitPlacement
{
    public string buildingId = "";
    public int floorIndex;
    public string slotId = "";
    public string targetKind = "slot";
    public string openingId = "";
    public string mountId = "";
    public string parentSpawnId = "";
    public string parentUnitId = "";
    public double x;
    public double y;
    public double z;
    public double yawDeg;
}

[Serializable]
public sealed class ZonioUnitDescriptor
{
    public string unitId = "";
    public string definitionId = "";
    public string spawnId = "";
    public string simInstanceId = "";
    public string sessionId = "default";
    public string generation = "";
    public string chipId = "";
    public long revision = 1;
    public string placementState = "placed";
    public string heldBy = "";
    public string family = "";
    public string displayLabel = "";
    public string provisionMode = "seeded";
    public string lifecycleState = "mount_accepted";
    public string readinessReason = "";
    public string lastMqttUtc = "";
    public string baseTopic = "";
    public string mac = "";
    public int gatePort;
    public int apCtrlPort;
    public string homeUnitId = "";
    public string schemaError = "";
    public string origin = "sim";
    public string idempotencyKey = "";
    public string openingId = "";
    public string mountId = "";
    public string parentSpawnId = "";
    public string parentUnitId = "";
    public ZonioUnitPlacement placement = new();
    public string updatedUtc = "";
    // WI-064: per-unit telemetry from fw-lab (mqtt.publish data.plain). Defaults keep old clients/files valid.
    public ZonioTelemetryMetric[] values = Array.Empty<ZonioTelemetryMetric>();
    public ZonioActuatorState[] actuators = Array.Empty<ZonioActuatorState>();
    public string telemetryQuality = ZonioTelemetryQuality.Stale;
    public string lastTelemetryUtc = "";
}

public static class ZonioTelemetryQuality
{
    public const string Ok = "ok";
    public const string Stale = "stale";
    public const string Fault = "fault";
    public const string Unreadable = "unreadable";
}

[Serializable]
public sealed class ZonioTelemetryMetric
{
    public string key = "";          // temp, hum, pres, lux, relay, position, out, ...
    public double numValue;          // meaningful ONLY when hasNum == true (never read 0 as a measurement otherwise)
    public string textValue = "";    // "ON", "open", "true", ... (only when hasNum == false)
    public bool hasNum;
    public string unit = "";
    public string sourceTopic = "";  // sub-topic under baseTopic ("data" for the base topic itself)
    public string updatedUtc = "";   // fw-lab event tsWall of the sample
}

[Serializable]
public sealed class ZonioActuatorState
{
    public string id = "";           // relay | blind | pwm
    public string state = "";
    public double level;             // 0..100, meaningful only when hasLevel
    public bool hasLevel;
    public bool controllable;        // true when fw.control (POST /v0/zonio/units/{id}/control) can drive it
}

[Serializable]
public sealed class ZonioUnitTelemetryEventMessage
{
    public string protocol = WorkshopProtocol.Version;
    public string type = "zonio-unit-telemetry";
    public string runId = "";
    public string unitId = "";
    public string telemetryQuality = ZonioTelemetryQuality.Stale;
    public string lastTelemetryUtc = "";
    public ZonioTelemetryMetric[] values = Array.Empty<ZonioTelemetryMetric>();
    public ZonioActuatorState[] actuators = Array.Empty<ZonioActuatorState>();
}

[Serializable]
public sealed class ZonioUnitControlRequest
{
    public string idempotencyKey = "";
    public string command = "";
    public string expectedRunId = "";
}

[Serializable]
public sealed class ZonioUnitControlResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string runId = "";
    public string unitId = "";
    public string simInstanceId = "";
    public string command = "";
    public string idempotencyKey = "";
    public string status = "sent";   // sent: upstream fw.control answered 2xx (the effect shows up in telemetry, not here)
    public bool replayed;
    public string sentUtc = "";
}

[Serializable]
public sealed class ZonioUnitLinkDef
{
    public string linkId = "";
    public string kind = "";
    public string sourceUnitId = "";
    public string targetUnitId = "";
    public string trigger = "";
    public string targetSuffix = "";
    public string configKey = "";
    public string state = "";
    public string reason = "";
    public string matchPlain = "";
    public string outputPlain = "";
}

[Serializable]
public sealed class ZonioUnitFamilyDef
{
    public string id = "";
    public string label = "";
    public string mode = "seeded";
    public bool requiresGateProvisioning;
    public string[] defaultSlotKinds = Array.Empty<string>();
    public string[] supportedTriggers = Array.Empty<string>();
}

[Serializable]
public sealed class ZonioCapabilities
{
    public bool canAssemble;
    public bool canLinkHttp;
    public bool canLinkHome;
    public string upstreamKind = "offline";
    public string rejectReason = "";
}

[Serializable]
public sealed class ZonioUnitsResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string runId = "";
    public long catalogRevision;
    public ZonioCapabilities capabilities = new();
    public ZonioUnitFamilyDef[] families = Array.Empty<ZonioUnitFamilyDef>();
    public ZonioUnitDescriptor[] units = Array.Empty<ZonioUnitDescriptor>();
    public ZonioUnitLinkDef[] links = Array.Empty<ZonioUnitLinkDef>();
}

[Serializable]
public sealed class ZonioUnitMqttConfigDto
{
    public string base_topic = "";
}

[Serializable]
public sealed class ZonioUnitSensorConfigDto
{
    public string temp_source_decrypt = "";
}

[Serializable]
public sealed class ZonioUnitConfigDto
{
    public ZonioUnitMqttConfigDto mqtt = new();
    public ZonioUnitSensorConfigDto sensor = new();
}

[Serializable]
public sealed class ZonioCreateUnitRequest
{
    public string idempotencyKey = "";
    public string expectedRunId = "";
    public string family = "";
    public string definitionId = "";
    public string spawnId = "";
    public string sessionId = "default";
    public bool held;
    public string heldBy = "";
    public bool provision;
    public bool autoGateConfig;
    public ZonioUnitPlacement placement = new();
    public ZonioUnitConfigDto config = new();
    public string mac = "";
}

[Serializable]
public sealed class ZonioUnitPlacementMutationRequest
{
    public string idempotencyKey = "";
    public string expectedRunId = "";
    public string expectedGeneration = "";
    public long expectedRevision;
    public string operation = ""; // grab | place | move | release-hold
    public string heldBy = "";
    public ZonioUnitPlacement placement = new();
}

[Serializable]
public sealed class ZonioRemoveUnitRequest
{
    public string idempotencyKey = "";
    public string expectedRunId = "";
    public string reason = "";
}

[Serializable]
public sealed class ZonioLinkRequest
{
    public string idempotencyKey = "";
    public string expectedRunId = "";
    public string operation = "create";
    public string kind = "home_binding";
    public string sourceUnitId = "";
    public string targetUnitId = "";
    public string trigger = "";
    public string targetSuffix = "";
    public string configKey = "";
    public string homeUnitId = "";
    public string matchPlain = "";
    public string outputPlain = "";
    public string linkId = "";
}

[Serializable]
public sealed class ZonioAssemblyRequestResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string requestId = "";
    public string idempotencyKey = "";
    public string runId = "";
    public string operation = "";
    public string status = "accepted";
    public string unitId = "";
    public string spawnId = "";
    public string definitionId = "";
    public string sessionId = "default";
    public string generation = "";
    public long revision;
    public string simInstanceId = "";
    public string openingId = "";
    public string mountId = "";
    public string parentSpawnId = "";
    public string parentUnitId = "";
    public string errorCode = "";
    public string message = "";
    public string createdUtc = "";
    public string updatedUtc = "";
}

[Serializable]
public sealed class ZonioUnitsDeltaEventMessage
{
    public string protocol = WorkshopProtocol.Version;
    public string type = "zonio-units-delta";
    public string runId = "";
    public long catalogRevision;
    public bool resetRequired;
    public ZonioUnitDescriptor[] upsertedUnits = Array.Empty<ZonioUnitDescriptor>();
    public string[] removedUnitIds = Array.Empty<string>();
    public ZonioUnitLinkDef[] upsertedLinks = Array.Empty<ZonioUnitLinkDef>();
    public string[] removedLinkIds = Array.Empty<string>();
}

[Serializable]
public sealed class ZonioRequestStatusEventMessage
{
    public string protocol = WorkshopProtocol.Version;
    public string type = "zonio-request-status";
    public ZonioAssemblyRequestResponse request = new();
}

[Serializable]
public sealed class TerminalPinSpec
{
    public string terminalUid = "";
    public string pinId = "";
    public string label = "";
    public string poleRole = "SIG_D";
    public string direction = "bidir";
    public double nominalVoltageV = 3.3;
    public float localXMm;
    public float localYMm;
    public float localZMm;
    public string gender = "M";
}

[Serializable]
public sealed class BoardModelSpec
{
    public string boardId = "";
    public string socId = "";
    public string identityStatus = "provisional";
    public string usbKind = "usb-c";
    public float widthMm;
    public float lengthMm;
    public float thicknessMm = 1.6f;
    public float pinPitchMm = 2.54f;
    public bool dimensionsProvisional = true;
    public string pcbColorHex = "#1B5E20";
    public int statusLedGpio = -1;
    public int bootButtonGpio = -1;
    public string notes = "";
    public TerminalPinSpec[] pins = Array.Empty<TerminalPinSpec>();
}

[Serializable]
public sealed class PeripheralModuleSpec
{
    public string moduleId = "";
    public string category = "";
    public float widthMm;
    public float lengthMm;
    public float heightMm;
    public bool dimensionsProvisional = true;
    public string notes = "";
    public TerminalPinSpec[] pins = Array.Empty<TerminalPinSpec>();
}

[Serializable]
public sealed class ProtoBoardSpec
{
    public string protoId = "";
    public string kind = "breadboard";
    public int cols;
    public int rows;
    public float pinPitchMm = 2.54f;
    public bool hasPowerRails = true;
    public bool dimensionsProvisional = true;
    public string notes = "";
    public TerminalPinSpec[] holes = Array.Empty<TerminalPinSpec>();
}

[Serializable]
public sealed class DupontWireSpec
{
    public string wireId = "";
    public string sourceTerminalUid = "";
    public string targetTerminalUid = "";
    public string sourceGender = "F";
    public string targetGender = "F";
    public string colorHex = "#E53935";
    public float radiusMm = 0.65f;
    public float archHeightMm = 12.0f;
    public string linkedZonioLinkId = "";
}

[Serializable]
public sealed class ZonioBoardFamilyBinding
{
    public string familyId = "";
    public string socId = "";
    public string boardId = "";
    public string[] moduleIds = Array.Empty<string>();
    public string protoId = "";
}

[Serializable]
public sealed class ZonioBoardCatalogResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string catalogVersion = "zonio-boards.v0";
    public string notes = "";
    public BoardModelSpec[] boards = Array.Empty<BoardModelSpec>();
    public PeripheralModuleSpec[] modules = Array.Empty<PeripheralModuleSpec>();
    public ProtoBoardSpec[] protoBoards = Array.Empty<ProtoBoardSpec>();
    public ZonioBoardFamilyBinding[] familyBindings = Array.Empty<ZonioBoardFamilyBinding>();
}

// --- WI-087: Semantic openings, procedural fixtures, mounting anchors, and parent-child mount links ---

[Serializable]
public sealed class WorkshopOpeningDef
{
    public string openingId = "";
    public string buildingId = "";
    public int floorIndex;
    public string wallSide = "";          // south | north | west | east
    public double x;
    public double y;
    public double z;
    public double width;
    public double height;
    public double depth;
    public double centerX;
    public double centerY;
    public double centerZ;
    public double inwardNormalX;
    public double inwardNormalZ;
    public double yawDeg;
}

[Serializable]
public sealed class WorkshopAnchorDef
{
    public string anchorId = "";          // <ownerSpawnId>:<suffix>, e.g. spn_xxx:blind, spn_yyy:relay, spn_zzz:touch
    public string anchorKind = "";        // window_blind | luminaire_relay | wall_touch
    public string ownerSpawnId = "";
    public string ownerKind = "";         // window | luminaire | touch_anchor
    public string openingId = "";
    public string surface = "";           // opening | enclosure | wall | ceiling
    public string buildingId = "";
    public int floorIndex;
    public double x;
    public double y;
    public double z;
    public double yawDeg;
    public string occupiedBySpawnId = "";
    public string occupiedByUnitId = "";
}

[Serializable]
public sealed class WorkshopTerminalDef
{
    public string terminalUid = "";       // <ownerSpawnId>:pin:<pinId>
    public string pinId = "";
    public string label = "";
    public string poleRole = "L";
    public double nominalVoltageV = 230.0;
    public float localX;
    public float localY;
    public float localZ;
}

[Serializable]
public sealed class WorkshopFixtureDescriptor
{
    public string spawnId = "";
    public string definitionId = "";
    public string kind = "";              // window | luminaire | touch_anchor
    public string buildingId = "";
    public int floorIndex;
    public string placementState = "placed"; // held | placed
    public string heldBy = "";
    public long revision = 1;
    public string targetKind = "";        // opening | ceiling | slot | wall
    public string openingId = "";
    public string slotId = "";
    public string surface = "";
    public double x;
    public double y;
    public double z;
    public double yawDeg;
    public WorkshopAnchorDef[] anchors = Array.Empty<WorkshopAnchorDef>();
    public WorkshopTerminalDef[] terminals = Array.Empty<WorkshopTerminalDef>();
    public string updatedUtc = "";
}

[Serializable]
public sealed class WorkshopCatalogItemDef
{
    public string definitionId = "";
    public string label = "";
    public string itemKind = "";          // fixture | unit
    public string family = "";
    public string targetKind = "";        // opening | ceiling | wall | anchor | slot
    public string acceptedAnchorKind = "";
    public string notes = "";
}

[Serializable]
public sealed class WorkshopUnitMountLink
{
    public string unitId = "";
    public string spawnId = "";
    public string family = "";
    public string targetKind = "";
    public string openingId = "";
    public string mountId = "";
    public string parentSpawnId = "";
    public string parentUnitId = "";
}

[Serializable]
public sealed class WorkshopMountsResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string buildingId = "";
    public int floorIndex;
    public long catalogRevision;
    public WorkshopCatalogItemDef[] catalog = Array.Empty<WorkshopCatalogItemDef>();
    public WorkshopOpeningDef[] openings = Array.Empty<WorkshopOpeningDef>();
    public WorkshopFixtureDescriptor[] fixtures = Array.Empty<WorkshopFixtureDescriptor>();
    public WorkshopAnchorDef[] anchors = Array.Empty<WorkshopAnchorDef>();
    public WorkshopUnitMountLink[] unitMounts = Array.Empty<WorkshopUnitMountLink>();
}

[Serializable]
public sealed class WorkshopCreateFixtureRequest
{
    public string idempotencyKey = "";
    public string definitionId = "";
    public string spawnId = "";
    public bool held = true;
    public string heldBy = "player";
    public string buildingId = "";
    public int floorIndex;
    public string targetKind = "";
    public string openingId = "";
    public string slotId = "";
    public double x;
    public double y;
    public double z;
    public double yawDeg;
}

[Serializable]
public sealed class WorkshopMutateFixtureRequest
{
    public string idempotencyKey = "";
    public long expectedRevision;
    public string operation = "";         // grab | place | move | release-hold
    public string heldBy = "player";
    public string buildingId = "";
    public int floorIndex;
    public string targetKind = "";
    public string openingId = "";
    public string slotId = "";
    public double x;
    public double y;
    public double z;
    public double yawDeg;
}

[Serializable]
public sealed class WorkshopRemoveFixtureRequest
{
    public string idempotencyKey = "";
    public string reason = "";
}

[Serializable]
public sealed class WorkshopFixtureResponse
{
    public string protocol = WorkshopProtocol.Version;
    public string requestId = "";
    public string idempotencyKey = "";
    public string operation = "";
    public string status = "confirmed";
    public string spawnId = "";
    public string definitionId = "";
    public long revision;
    public WorkshopFixtureDescriptor? fixture;
    public string errorCode = "";
    public string message = "";
    public string updatedUtc = "";
}
