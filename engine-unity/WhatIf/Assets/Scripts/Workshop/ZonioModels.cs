using System;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Serializable DTOs for /v0/zonio/* and WS /v0/events (zonio-state), matching
    /// src/WhatIf.Workshop.Server/ProtocolModels.cs:169-255 for UnityEngine.JsonUtility.
    /// </summary>
    [Serializable]
    public sealed class ZonioStateResponse
    {
        public string protocol = "v0";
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
        public string protocol = "v0";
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
        public string protocol = "v0";
        public string currentRunId = "";
        public ZonioRunSummary[] runs = Array.Empty<ZonioRunSummary>();
    }

    [Serializable]
    public sealed class ZonioStateEventMessage
    {
        public string protocol = "v0";
        public string type = "zonio-state";
        public ZonioStateResponse state = new ZonioStateResponse();
    }

    // --- Bidirectional unit assembly DTOs (WI-040, matching ProtocolModels.cs:257-430) ---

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
        public ZonioUnitPlacement placement = new ZonioUnitPlacement();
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
        public string protocol = "v0";
        public string runId = "";
        public long catalogRevision;
        public ZonioCapabilities capabilities = new ZonioCapabilities();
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
        public ZonioUnitMqttConfigDto mqtt = new ZonioUnitMqttConfigDto();
        public ZonioUnitSensorConfigDto sensor = new ZonioUnitSensorConfigDto();
    }

    [Serializable]
    public sealed class ZonioCreateUnitRequest
    {
        public string idempotencyKey = "";
        public string expectedRunId = "";
        public string family = "";
        public bool provision;
        public bool autoGateConfig;
        public ZonioUnitPlacement placement = new ZonioUnitPlacement();
        public ZonioUnitConfigDto config = new ZonioUnitConfigDto();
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
        public string protocol = "v0";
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
        public string protocol = "v0";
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
        public string protocol = "v0";
        public string type = "zonio-request-status";
        public ZonioAssemblyRequestResponse request = new ZonioAssemblyRequestResponse();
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
        public string protocol = "v0";
        public string catalogVersion = "zonio-boards.v0";
        public string notes = "";
        public BoardModelSpec[] boards = Array.Empty<BoardModelSpec>();
        public PeripheralModuleSpec[] modules = Array.Empty<PeripheralModuleSpec>();
        public ProtoBoardSpec[] protoBoards = Array.Empty<ProtoBoardSpec>();
        public ZonioBoardFamilyBinding[] familyBindings = Array.Empty<ZonioBoardFamilyBinding>();
    }

    /// <summary>
    /// Pre-allocated fixed-capacity circular buffer of ZonioSeriesPoint (0 runtime allocations).
    /// </summary>
    public sealed class ZonioRingBuffer
    {
        public const int Capacity = 600;
        readonly ZonioSeriesPoint[] _slots;
        int _head;
        int _count;

        public ZonioRingBuffer()
        {
            _slots = new ZonioSeriesPoint[Capacity];
            for (int i = 0; i < Capacity; i++) _slots[i] = new ZonioSeriesPoint();
        }

        public int Count => _count;

        public void Clear()
        {
            _head = 0;
            _count = 0;
        }

        public void PushCopy(ZonioSeriesPoint src)
        {
            if (src == null) return;
            int idx = (_head + _count) % Capacity;
            if (_count == Capacity)
            {
                _head = (_head + 1) % Capacity;
            }
            else
            {
                _count++;
            }
            var dst = _slots[idx];
            dst.seq = src.seq;
            dst.tsWall = src.tsWall ?? "";
            dst.simTimeSec = src.simTimeSec;
            dst.pwmPct = src.pwmPct;
            dst.measuredLux = src.measuredLux;
            dst.canopyTempC = src.canopyTempC;
            dst.quality = src.quality ?? "ok";
        }

        public ZonioSeriesPoint GetAt(int logicalIndex)
        {
            if (logicalIndex < 0 || logicalIndex >= _count) return null;
            return _slots[(_head + logicalIndex) % Capacity];
        }
    }
}
