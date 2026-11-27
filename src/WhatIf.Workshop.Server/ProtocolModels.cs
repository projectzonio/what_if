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
    public double x;
    public double y;
    public double z;
    public double yawDeg;
}

[Serializable]
public sealed class ZonioUnitDescriptor
{
    public string unitId = "";
    public string simInstanceId = "";
    public string sessionId = "default";
    public string family = "";
    public string displayLabel = "";
    public string provisionMode = "seeded";
    public string lifecycleState = "provisioning";
    public string baseTopic = "";
    public string mac = "";
    public int gatePort;
    public int apCtrlPort;
    public string homeUnitId = "";
    public string schemaError = "";
    public string origin = "sim";
    public string idempotencyKey = "";
    public ZonioUnitPlacement placement = new();
    public string updatedUtc = "";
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
    public bool provision;
    public bool autoGateConfig;
    public ZonioUnitPlacement placement = new();
    public ZonioUnitConfigDto config = new();
    public string mac = "";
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
    public string simInstanceId = "";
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
