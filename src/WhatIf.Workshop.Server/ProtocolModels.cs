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
