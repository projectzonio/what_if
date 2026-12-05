using System;
using System.Text;
using UnityEngine;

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
        public ZonioUnitPlacement placement = new ZonioUnitPlacement();
        public string updatedUtc = "";
        // WI-064/065: per-unit telemetry (server ProtocolModels.cs ZonioUnitDescriptor). Read hasNum before numValue: a metric that was not read is absent, never 0.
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
        public string key = "";
        public double numValue;          // meaningful ONLY when hasNum == true
        public string textValue = "";    // "ON", "open", "true" ... (only when hasNum == false)
        public bool hasNum;
        public string unit = "";
        public string sourceTopic = "";
        public string updatedUtc = "";
    }

    [Serializable]
    public sealed class ZonioActuatorState
    {
        public string id = "";           // relay | blind | pwm
        public string state = "";
        public double level;             // 0..100, meaningful only when hasLevel
        public bool hasLevel;
        public bool controllable;
    }

    /// <summary>WS /v0/events type "zonio-unit-telemetry" (server ProtocolModels.cs ZonioUnitTelemetryEventMessage): the full telemetry state of ONE unit, no board rebuild.</summary>
    [Serializable]
    public sealed class ZonioUnitTelemetryEventMessage
    {
        public string protocol = "v0";
        public string type = "zonio-unit-telemetry";
        public string runId = "";
        public string unitId = "";
        public string telemetryQuality = ZonioTelemetryQuality.Stale;
        public string lastTelemetryUtc = "";
        public ZonioTelemetryMetric[] values = Array.Empty<ZonioTelemetryMetric>();
        public ZonioActuatorState[] actuators = Array.Empty<ZonioActuatorState>();
    }

    /// <summary>POST /v0/zonio/units/{id}/control (WI-064): the command goes to fw.control upstream; the effect shows up in telemetry, not in the answer.</summary>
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
        public string protocol = "v0";
        public string runId = "";
        public string unitId = "";
        public string simInstanceId = "";
        public string command = "";
        public string idempotencyKey = "";
        public string status = "sent";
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
        public string definitionId = "";
        public string spawnId = "";
        public string sessionId = "default";
        public bool held;
        public string heldBy = "";
        public bool provision;
        public bool autoGateConfig;
        public ZonioUnitPlacement placement = new ZonioUnitPlacement();
        public ZonioUnitConfigDto config = new ZonioUnitConfigDto();
        public string mac = "";
    }

    [Serializable]
    public sealed class ZonioUnitPlacementMutationRequest
    {
        public string idempotencyKey = "";
        public string expectedRunId = "";
        public string expectedGeneration = "";
        public long expectedRevision;
        public string operation = "";
        public string heldBy = "";
        public ZonioUnitPlacement placement = new ZonioUnitPlacement();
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
        public string spawnId = "";
        public string definitionId = "";
        public string sessionId = "default";
        public string generation = "";
        public long revision;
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
    /// One place that turns unit telemetry into text (unit label and //values use it), so a quality can never be shown differently in the two.
    /// Rule (WI-064 DTO): a metric with hasNum == false has NO number, textValue is shown instead; a quality other than ok never shows a number as current,
    /// and nothing here ever prints a number that was not read (no "0" for missing).
    /// </summary>
    public static class ZonioTelemetryText
    {
        static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

        public static string QualityOf(ZonioUnitDescriptor u)
        {
            string q = u != null ? u.telemetryQuality : null;
            return string.IsNullOrEmpty(q) ? ZonioTelemetryQuality.Stale : q;
        }

        /// <summary>Human wording of a quality, the English key stays in brackets so the log and the oracle can grep it.</summary>
        public static string QualityWord(string q)
        {
            switch (q)
            {
                case ZonioTelemetryQuality.Ok: return "ok";
                case ZonioTelemetryQuality.Stale: return "zastaralé (stale)";
                case ZonioTelemetryQuality.Unreadable: return "nečitelné (unreadable)";
                case ZonioTelemetryQuality.Fault: return "porucha (fault)";
                default: return "neznámá kvalita (" + q + ")";
            }
        }

        public static int CountValues(ZonioUnitDescriptor u) { return u != null && u.values != null ? u.values.Length : 0; }

        /// <summary>"25.5 °C", "ON" ... or "?" when the metric carries neither a number nor a text.</summary>
        public static void AppendMetricValue(StringBuilder sb, ZonioTelemetryMetric m)
        {
            if (m.hasNum)
            {
                sb.Append(m.numValue.ToString("0.##", Inv));
                if (!string.IsNullOrEmpty(m.unit)) sb.Append(' ').Append(m.unit);
            }
            else if (!string.IsNullOrEmpty(m.textValue)) sb.Append(m.textValue);
            else sb.Append('?');
        }

        public static void AppendActuator(StringBuilder sb, ZonioActuatorState a)
        {
            sb.Append(a.id);
            if (!string.IsNullOrEmpty(a.state)) sb.Append(' ').Append(a.state);
            if (a.hasLevel) sb.Append(' ').Append(a.level.ToString("0.##", Inv)).Append(" %");
        }

        /// <summary>Colour of the unit label per quality (ok white, stale yellow, unreadable orange, fault red).</summary>
        public static Color32 ColorOf(string q)
        {
            switch (q)
            {
                case ZonioTelemetryQuality.Ok: return new Color32(255, 255, 255, 255);
                case ZonioTelemetryQuality.Stale: return new Color32(255, 214, 90, 255);
                case ZonioTelemetryQuality.Unreadable: return new Color32(255, 150, 60, 255);
                case ZonioTelemetryQuality.Fault: return new Color32(255, 90, 80, 255);
                default: return new Color32(190, 190, 190, 255);
            }
        }

        /// <summary>
        /// Short text for the unit label under the name: numeric metrics two per line (at most 4), a quality line when not ok.
        /// unreadable / fault never print a value; stale prints the last known one under a "zastaralé" header.
        /// </summary>
        public static void AppendLabelBlock(StringBuilder sb, ZonioUnitDescriptor u)
        {
            string q = QualityOf(u);
            if (q == ZonioTelemetryQuality.Unreadable) { sb.Append("[NEČITELNÉ] bez hodnoty"); return; }
            if (q == ZonioTelemetryQuality.Fault) { sb.Append("[PORUCHA] bez hodnoty"); return; }
            var vals = u != null ? u.values : null;
            int shown = 0;
            if (vals != null)
            {
                for (int i = 0; i < vals.Length && shown < 4; i++)
                {
                    var m = vals[i];
                    if (m == null || !m.hasNum) continue;
                    if (shown == 0 && q == ZonioTelemetryQuality.Stale) sb.Append("[zastaralé] ");
                    else if (shown > 0) sb.Append((shown & 1) == 0 ? '\n' : ' ').Append(' ');
                    sb.Append(m.key).Append(' ');
                    AppendMetricValue(sb, m);
                    shown++;
                }
                if (shown < 4)
                {
                    for (int i = 0; i < vals.Length && shown < 4; i++)
                    {
                        var m = vals[i];
                        if (m == null || m.hasNum || string.IsNullOrEmpty(m.textValue) || m.textValue == "true" || m.textValue == "false") continue;
                        if (shown == 0 && q == ZonioTelemetryQuality.Stale) sb.Append("[zastaralé] ");
                        else if (shown > 0) sb.Append((shown & 1) == 0 ? '\n' : ' ').Append(' ');
                        sb.Append(m.key).Append(' ').Append(m.textValue);
                        shown++;
                    }
                }
            }
            if (shown == 0) sb.Append(q == ZonioTelemetryQuality.Ok ? "[ok] bez hodnot" : "[zastaralé] bez dat");
        }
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
