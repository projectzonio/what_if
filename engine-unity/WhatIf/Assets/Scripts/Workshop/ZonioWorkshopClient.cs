using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEngine;
using Debug = UnityEngine.Debug;

namespace WhatIf.Workshop.Client
{
    /// <summary>
    /// Reality 1 client (D-019, D-043, D-044): consumes WS /v0/events (zonio-state, zonio-units-delta,
    /// zonio-request-status), polls GET /v0/zonio/{state,series,runs,units}, and dispatches bidirectional
    /// assembly commands (POST /v0/zonio/units, /remove, /links). If the server returns 404
    /// (zonio-observer-disabled), Reality 1 stays disabled and Reality 2 continues unchanged.
    /// </summary>
    public sealed class ZonioWorkshopClient : MonoBehaviour
    {
        public WorkshopClient Client;

        public bool Probed { get; private set; }
        public bool Reality1Enabled { get; private set; }
        public bool UnitsProbed { get; private set; }
        public ZonioStateResponse LatestState { get; private set; }
        public ZonioRunsResponse LatestRuns { get; private set; }
        public ZonioRingBuffer Series { get; } = new ZonioRingBuffer();

        public ZonioCapabilities Capabilities { get; private set; } = new ZonioCapabilities();
        public ZonioUnitFamilyDef[] Families { get; private set; } = Array.Empty<ZonioUnitFamilyDef>();
        public IReadOnlyList<ZonioUnitDescriptor> Units => _units;
        public IReadOnlyList<ZonioUnitLinkDef> Links => _links;
        public long CatalogRevision { get; private set; }
        public string UnitsRunId { get; private set; } = "";
        public ZonioAssemblyRequestResponse LatestRequest { get; private set; }
        public string LastCommandError { get; private set; } = "";

        public int StateVersion { get; private set; }
        public int SeriesVersion { get; private set; }
        public int UnitsVersion { get; private set; }
        /// <summary>Bumped by every WS zonio-unit-telemetry that changed a known unit. Telemetry never bumps <see cref="UnitsVersion"/>: boards are not rebuilt for a value.</summary>
        public int TelemetryVersion { get; private set; }
        public int BoardCatalogVersion { get; private set; }
        public int MountsVersion { get; private set; }
        public int RequestsVersion { get; private set; }
        public ZonioBoardCatalogResponse BoardCatalog { get; private set; }
        public WorkshopMountsResponse CurrentMounts { get; private set; }
        public long LastSampleRecvTicks { get; private set; }
        public double LastDisplayLatencyMs { get; private set; }

        readonly List<ZonioUnitDescriptor> _units = new List<ZonioUnitDescriptor>();
        readonly List<ZonioUnitLinkDef> _links = new List<ZonioUnitLinkDef>();
        readonly Dictionary<string, ZonioAssemblyRequestResponse> _requests = new Dictionary<string, ZonioAssemblyRequestResponse>(StringComparer.Ordinal);

        long _lastSeq;
        string _currentRunId = "";
        string _mountsBuildingId = "building.skyscraper.v0";
        int _mountsFloorIndex;
        Coroutine _pollRoutine;
        bool _unitsRefreshPending;
        bool _unitsRefreshInFlight;
        bool _mountsRefreshPending;
        bool _mountsRefreshInFlight;

        public void Begin(WorkshopClient client)
        {
            Client = client;
            if (string.Equals(Environment.GetEnvironmentVariable(OracleMutantEnv), OracleMutantValue, StringComparison.Ordinal))
            {
                DisableTelemetryForOracle = true;
                WorkshopUiLog.Warn("ui", "MUTANT " + OracleMutantValue + " applied (the WS zonio-unit-telemetry handler ignores every message)");
            }
            Client.OnZonioState += HandleWsZonioState;
            Client.OnZonioUnitsDelta += HandleWsUnitsDelta;
            Client.OnZonioRequestStatus += HandleWsRequestStatus;
            Client.OnZonioUnitTelemetry += HandleWsUnitTelemetry;
            Client.OnWebSocketReconnected += HandleWsReconnected;
            if (_pollRoutine == null) _pollRoutine = StartCoroutine(PollLoop());
        }

        void OnDestroy()
        {
            if (Client != null)
            {
                Client.OnZonioState -= HandleWsZonioState;
                Client.OnZonioUnitsDelta -= HandleWsUnitsDelta;
                Client.OnZonioRequestStatus -= HandleWsRequestStatus;
                Client.OnZonioUnitTelemetry -= HandleWsUnitTelemetry;
                Client.OnWebSocketReconnected -= HandleWsReconnected;
            }
        }

        public void RecordDisplayed(long recvTicks)
        {
            if (recvTicks <= 0) return;
            long now = Stopwatch.GetTimestamp();
            LastDisplayLatencyMs = (now - recvTicks) * 1000.0 / Stopwatch.Frequency;
        }

        public ZonioAssemblyRequestResponse GetTrackedRequest(string requestId)
        {
            if (string.IsNullOrEmpty(requestId)) return null;
            return _requests.TryGetValue(requestId, out var r) ? r : null;
        }

        public void RequestUnitsRefresh()
        {
            if (!Reality1Enabled) return;
            _unitsRefreshPending = true;
        }

        public static string GenerateIdempotencyKey(int floorIndex, string slotId)
        {
            var sb = new StringBuilder(48);
            sb.Append("unity-f").Append(floorIndex).Append('-');
            if (!string.IsNullOrEmpty(slotId))
            {
                for (int i = 0; i < slotId.Length && sb.Length < 40; i++)
                {
                    char c = slotId[i];
                    if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_' || c == '.' || c == '-' || c == ':')
                        sb.Append(c);
                    else
                        sb.Append('_');
                }
            }
            else
            {
                sb.Append("slot");
            }
            sb.Append('-').Append(Guid.NewGuid().ToString("N").Substring(0, 8));
            return sb.ToString();
        }

        public void CreateUnit(
            string family,
            SlotDef slot,
            FloorDef floor,
            string buildingId,
            bool provision,
            bool autoGateConfig,
            string idempotencyKey = null,
            Action<HttpResult<ZonioAssemblyRequestResponse>> onDone = null)
        {
            if (!Reality1Enabled || Client == null || slot == null || floor == null) return;
            string key = string.IsNullOrEmpty(idempotencyKey) ? GenerateIdempotencyKey(floor.index, slot.id) : idempotencyKey;
            string topicSuffix = SanitizeTopicSegment("f" + floor.index + "_" + slot.id + "_" + key.Substring(Math.Max(0, key.Length - 4)));
            var req = new ZonioCreateUnitRequest
            {
                idempotencyKey = key,
                expectedRunId = _currentRunId ?? "",
                family = family ?? "",
                definitionId = family ?? "",
                sessionId = "default",
                provision = provision,
                autoGateConfig = autoGateConfig,
                placement = new ZonioUnitPlacement
                {
                    buildingId = buildingId ?? "",
                    floorIndex = floor.index,
                    slotId = slot.id ?? "",
                    x = slot.x,
                    y = floor.elevation,
                    z = slot.z,
                    yawDeg = 0.0
                },
                config = new ZonioUnitConfigDto
                {
                    mqtt = new ZonioUnitMqttConfigDto { base_topic = "zonio/sim/fw_twin/workshop/" + topicSuffix },
                    sensor = new ZonioUnitSensorConfigDto { temp_source_decrypt = "full" }
                }
            };
            StartCoroutine(PostAssemblyRoutine("/v0/zonio/units", JsonUtility.ToJson(req), onDone));
        }

        /// <summary>
        /// Creates a unit directly in held state (<c>held = true</c>, no slot assigned yet) for WI-086 <c>//spawn_id</c> and catalog spawn.
        /// </summary>
        public void CreateHeldUnit(
            string family,
            string definitionId,
            FloorDef floor,
            string buildingId,
            bool provision,
            bool autoGateConfig,
            string heldBy = "player",
            string idempotencyKey = null,
            Action<HttpResult<ZonioAssemblyRequestResponse>> onDone = null)
        {
            if (!Reality1Enabled || Client == null || floor == null) return;
            string key = string.IsNullOrEmpty(idempotencyKey) ? GenerateIdempotencyKey(floor.index, "held") : idempotencyKey;
            string topicSuffix = SanitizeTopicSegment("f" + floor.index + "_held_" + key.Substring(Math.Max(0, key.Length - 4)));
            var req = new ZonioCreateUnitRequest
            {
                idempotencyKey = key,
                expectedRunId = _currentRunId ?? "",
                family = family ?? "",
                definitionId = string.IsNullOrEmpty(definitionId) ? (family ?? "") : definitionId,
                sessionId = "default",
                held = true,
                heldBy = string.IsNullOrEmpty(heldBy) ? "player" : heldBy,
                provision = provision,
                autoGateConfig = autoGateConfig,
                placement = new ZonioUnitPlacement
                {
                    buildingId = buildingId ?? "",
                    floorIndex = floor.index,
                    slotId = "",
                    x = 0.0,
                    y = floor.elevation,
                    z = 0.0,
                    yawDeg = 0.0
                },
                config = new ZonioUnitConfigDto
                {
                    mqtt = new ZonioUnitMqttConfigDto { base_topic = "zonio/sim/fw_twin/workshop/" + topicSuffix },
                    sensor = new ZonioUnitSensorConfigDto { temp_source_decrypt = "full" }
                }
            };
            StartCoroutine(PostAssemblyRoutine("/v0/zonio/units", JsonUtility.ToJson(req), onDone));
        }

        public ZonioUnitDescriptor FindHeldUnit(string heldBy = "player")
        {
            string who = string.IsNullOrEmpty(heldBy) ? "player" : heldBy;
            for (int i = 0; i < _units.Count; i++)
            {
                var u = _units[i];
                if (u == null || string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(u.placementState, "held", StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrEmpty(u.heldBy) || string.Equals(u.heldBy, who, StringComparison.OrdinalIgnoreCase)))
                    return u;
            }
            return null;
        }

        public ZonioUnitDescriptor FindUnitByIdOrSpawnId(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < _units.Count; i++)
            {
                var u = _units[i];
                if (u == null || string.Equals(u.lifecycleState, "removed", StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(u.unitId, key, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(u.spawnId) && string.Equals(u.spawnId, key, StringComparison.OrdinalIgnoreCase)))
                    return u;
            }
            return null;
        }

        public void MutatePlacement(
            string unitId,
            string operation,
            SlotDef slot,
            FloorDef floor,
            string buildingId,
            string heldBy = "player",
            long expectedRevision = 0,
            string expectedGeneration = "",
            string idempotencyKey = null,
            Action<HttpResult<ZonioAssemblyRequestResponse>> onDone = null)
        {
            if (!Reality1Enabled || Client == null || string.IsNullOrEmpty(unitId)) return;
            string key = string.IsNullOrEmpty(idempotencyKey) ? GenerateIdempotencyKey(floor != null ? floor.index : 0, "plc-" + unitId) : idempotencyKey;
            var req = new ZonioUnitPlacementMutationRequest
            {
                idempotencyKey = key,
                expectedRunId = _currentRunId ?? "",
                expectedGeneration = expectedGeneration ?? "",
                expectedRevision = expectedRevision,
                operation = operation ?? "",
                heldBy = heldBy ?? "",
                placement = slot != null && floor != null
                    ? new ZonioUnitPlacement
                    {
                        buildingId = buildingId ?? "",
                        floorIndex = floor.index,
                        slotId = slot.id ?? "",
                        x = slot.x,
                        y = floor.elevation,
                        z = slot.z,
                        yawDeg = 0.0
                    }
                    : new ZonioUnitPlacement()
            };
            StartCoroutine(PostAssemblyRoutine("/v0/zonio/units/" + Uri.EscapeDataString(unitId) + "/placement", JsonUtility.ToJson(req), onDone));
        }

        public void MutatePlacementToAnchor(
            string unitId,
            string operation,
            string targetKind,
            string openingId,
            string mountId,
            string parentSpawnId,
            string buildingId,
            int floorIndex,
            double x,
            double y,
            double z,
            double yawDeg,
            string heldBy = "player",
            long expectedRevision = 0,
            string expectedGeneration = "",
            string idempotencyKey = null,
            Action<HttpResult<ZonioAssemblyRequestResponse>> onDone = null)
        {
            if (!Reality1Enabled || Client == null || string.IsNullOrEmpty(unitId)) return;
            string key = string.IsNullOrEmpty(idempotencyKey) ? GenerateIdempotencyKey(floorIndex, "plc-" + unitId) : idempotencyKey;
            var req = new ExtendedUnitPlacementMutationRequest
            {
                idempotencyKey = key,
                expectedRunId = _currentRunId ?? "",
                expectedGeneration = expectedGeneration ?? "",
                expectedRevision = expectedRevision,
                operation = operation ?? "",
                heldBy = heldBy ?? "",
                placement = new ExtendedUnitPlacementDto
                {
                    buildingId = buildingId ?? "",
                    floorIndex = floorIndex,
                    slotId = "",
                    targetKind = targetKind ?? "anchor",
                    openingId = openingId ?? "",
                    mountId = mountId ?? "",
                    parentSpawnId = parentSpawnId ?? "",
                    x = x,
                    y = y,
                    z = z,
                    yawDeg = yawDeg
                }
            };
            StartCoroutine(PostAssemblyRoutine("/v0/zonio/units/" + Uri.EscapeDataString(unitId) + "/placement", JsonUtility.ToJson(req), onDone));
        }

        public void RequestMountsRefresh(string buildingId = null, int floorIndex = -1)
        {
            if (!string.IsNullOrEmpty(buildingId)) _mountsBuildingId = buildingId;
            if (floorIndex >= 0) _mountsFloorIndex = floorIndex;
            _mountsRefreshPending = true;
            if (Client != null && !_mountsRefreshInFlight) StartCoroutine(FetchMountsRoutine());
        }

        public void CreateHeldFixture(
            string definitionId,
            FloorDef floor,
            string buildingId,
            string heldBy = "player",
            string idempotencyKey = null,
            Action<HttpResult<WorkshopFixtureResponse>> onDone = null)
        {
            if (Client == null || floor == null) return;
            _mountsBuildingId = string.IsNullOrEmpty(buildingId) ? _mountsBuildingId : buildingId;
            _mountsFloorIndex = floor.index;
            string key = string.IsNullOrEmpty(idempotencyKey) ? GenerateIdempotencyKey(floor.index, "fx-" + definitionId) : idempotencyKey;
            var req = new WorkshopCreateFixtureRequest
            {
                idempotencyKey = key,
                definitionId = definitionId ?? "",
                held = true,
                heldBy = string.IsNullOrEmpty(heldBy) ? "player" : heldBy,
                buildingId = _mountsBuildingId,
                floorIndex = floor.index
            };
            StartCoroutine(PostFixtureRoutine("/v0/workshop/fixtures", JsonUtility.ToJson(req), onDone));
        }

        public void MutateFixturePlacement(
            string spawnId,
            string operation,
            string targetKind,
            string openingId,
            string slotId,
            string buildingId,
            int floorIndex,
            double x,
            double y,
            double z,
            double yawDeg,
            long expectedRevision = 0,
            string heldBy = "player",
            string idempotencyKey = null,
            Action<HttpResult<WorkshopFixtureResponse>> onDone = null)
        {
            if (Client == null || string.IsNullOrEmpty(spawnId)) return;
            string key = string.IsNullOrEmpty(idempotencyKey) ? GenerateIdempotencyKey(floorIndex, "fxp-" + spawnId) : idempotencyKey;
            var req = new WorkshopMutateFixtureRequest
            {
                idempotencyKey = key,
                expectedRevision = expectedRevision,
                operation = operation ?? "",
                heldBy = heldBy ?? "player",
                buildingId = string.IsNullOrEmpty(buildingId) ? _mountsBuildingId : buildingId,
                floorIndex = floorIndex,
                targetKind = targetKind ?? "",
                openingId = openingId ?? "",
                slotId = slotId ?? "",
                x = x,
                y = y,
                z = z,
                yawDeg = yawDeg
            };
            StartCoroutine(PostFixtureRoutine("/v0/workshop/fixtures/" + Uri.EscapeDataString(spawnId) + "/placement", JsonUtility.ToJson(req), onDone));
        }

        public void RemoveFixture(
            string spawnId,
            string reason = "unity-remove",
            string idempotencyKey = null,
            Action<HttpResult<WorkshopFixtureResponse>> onDone = null)
        {
            if (Client == null || string.IsNullOrEmpty(spawnId)) return;
            string key = string.IsNullOrEmpty(idempotencyKey) ? GenerateIdempotencyKey(0, "fxrm-" + spawnId) : idempotencyKey;
            var req = new WorkshopRemoveFixtureRequest
            {
                idempotencyKey = key,
                reason = reason ?? ""
            };
            StartCoroutine(PostFixtureRoutine("/v0/workshop/fixtures/" + Uri.EscapeDataString(spawnId) + "/remove", JsonUtility.ToJson(req), onDone));
        }

        IEnumerator PostFixtureRoutine(string path, string json, Action<HttpResult<WorkshopFixtureResponse>> onDone)
        {
            HttpResult<WorkshopFixtureResponse> res = null;
            yield return Client.Post<WorkshopFixtureResponse>(path, json, r => res = r);
            if (res != null && res.Ok)
            {
                LastCommandError = "";
                yield return FetchMountsRoutine();
            }
            else if (res != null)
            {
                LastCommandError = res.Error ?? ("HTTP " + res.Status);
            }
            onDone?.Invoke(res);
        }

        public WorkshopFixtureDescriptor FindHeldFixture(string heldBy = "player")
        {
            if (CurrentMounts == null || CurrentMounts.fixtures == null) return null;
            string who = string.IsNullOrEmpty(heldBy) ? "player" : heldBy;
            for (int i = 0; i < CurrentMounts.fixtures.Length; i++)
            {
                var f = CurrentMounts.fixtures[i];
                if (f != null && string.Equals(f.placementState, "held", StringComparison.OrdinalIgnoreCase)
                    && (string.IsNullOrEmpty(f.heldBy) || string.Equals(f.heldBy, who, StringComparison.OrdinalIgnoreCase)))
                    return f;
            }
            return null;
        }

        public WorkshopFixtureDescriptor FindFixture(string key)
        {
            if (CurrentMounts == null || CurrentMounts.fixtures == null || string.IsNullOrEmpty(key)) return null;
            for (int i = 0; i < CurrentMounts.fixtures.Length; i++)
            {
                var f = CurrentMounts.fixtures[i];
                if (f != null && string.Equals(f.spawnId, key, StringComparison.OrdinalIgnoreCase)) return f;
            }
            return null;
        }

        public bool TryGetUnitMount(string unitId, out WorkshopUnitMountLink link)
        {
            link = null;
            if (CurrentMounts == null || CurrentMounts.unitMounts == null || string.IsNullOrEmpty(unitId)) return false;
            for (int i = 0; i < CurrentMounts.unitMounts.Length; i++)
            {
                var m = CurrentMounts.unitMounts[i];
                if (m != null && string.Equals(m.unitId, unitId, StringComparison.Ordinal))
                {
                    link = m;
                    return true;
                }
            }
            return false;
        }

        public WorkshopAnchorDef FindAnchor(string anchorId)
        {
            if (CurrentMounts == null || CurrentMounts.anchors == null || string.IsNullOrEmpty(anchorId)) return null;
            for (int i = 0; i < CurrentMounts.anchors.Length; i++)
            {
                var a = CurrentMounts.anchors[i];
                if (a != null && string.Equals(a.anchorId, anchorId, StringComparison.Ordinal)) return a;
            }
            return null;
        }

        public WorkshopOpeningDef FindOpening(string openingId)
        {
            if (CurrentMounts == null || CurrentMounts.openings == null || string.IsNullOrEmpty(openingId)) return null;
            for (int i = 0; i < CurrentMounts.openings.Length; i++)
            {
                var o = CurrentMounts.openings[i];
                if (o != null && string.Equals(o.openingId, openingId, StringComparison.Ordinal)) return o;
            }
            return null;
        }

        public void RemoveUnit(
            string unitId,
            string reason = "unity-remove",
            string idempotencyKey = null,
            Action<HttpResult<ZonioAssemblyRequestResponse>> onDone = null)
        {
            if (!Reality1Enabled || Client == null || string.IsNullOrEmpty(unitId)) return;
            string key = string.IsNullOrEmpty(idempotencyKey) ? GenerateIdempotencyKey(0, "rm-" + unitId) : idempotencyKey;
            var req = new ZonioRemoveUnitRequest
            {
                idempotencyKey = key,
                expectedRunId = _currentRunId ?? "",
                reason = reason ?? ""
            };
            StartCoroutine(PostAssemblyRoutine("/v0/zonio/units/" + Uri.EscapeDataString(unitId) + "/remove", JsonUtility.ToJson(req), onDone));
        }

        public void CreateLink(
            string sourceUnitId,
            string targetUnitId,
            string kind = "home_binding",
            string trigger = "",
            string idempotencyKey = null,
            Action<HttpResult<ZonioAssemblyRequestResponse>> onDone = null,
            string matchPlain = "",
            string outputPlain = "")
        {
            if (!Reality1Enabled || Client == null || string.IsNullOrEmpty(sourceUnitId)) return;
            string key = string.IsNullOrEmpty(idempotencyKey) ? GenerateIdempotencyKey(0, "lnk-" + sourceUnitId) : idempotencyKey;
            var req = new ZonioLinkRequest
            {
                idempotencyKey = key,
                expectedRunId = _currentRunId ?? "",
                operation = "create",
                kind = string.IsNullOrEmpty(kind) ? "home_binding" : kind,
                sourceUnitId = sourceUnitId,
                targetUnitId = targetUnitId ?? "",
                trigger = trigger ?? "",
                matchPlain = matchPlain ?? "",
                outputPlain = outputPlain ?? ""
            };
            StartCoroutine(PostAssemblyRoutine("/v0/zonio/links", JsonUtility.ToJson(req), onDone));
        }

        public void RemoveLink(
            string linkId,
            string idempotencyKey = null,
            Action<HttpResult<ZonioAssemblyRequestResponse>> onDone = null)
        {
            if (!Reality1Enabled || Client == null || string.IsNullOrEmpty(linkId)) return;
            string key = string.IsNullOrEmpty(idempotencyKey) ? GenerateIdempotencyKey(0, "unlnk-" + linkId) : idempotencyKey;
            var req = new ZonioLinkRequest
            {
                idempotencyKey = key,
                expectedRunId = _currentRunId ?? "",
                operation = "remove",
                kind = "link_bridge",
                linkId = linkId
            };
            StartCoroutine(PostAssemblyRoutine("/v0/zonio/links", JsonUtility.ToJson(req), onDone));
        }

        /// <summary>
        /// POST /v0/zonio/units/{id}/control: sends one fw.control command (e.g. "bme temp 30") to the unit. 200 = the upstream accepted it; the effect shows up
        /// later in the unit's telemetry (WI-064). <paramref name="onDone"/> gets the raw result (Error set on a non-2xx).
        /// </summary>
        public void ControlUnit(string unitId, string command, Action<HttpResult<ZonioUnitControlResponse>> onDone = null)
        {
            if (!Reality1Enabled || Client == null || string.IsNullOrEmpty(unitId) || string.IsNullOrEmpty(command)) return;
            var req = new ZonioUnitControlRequest
            {
                idempotencyKey = GenerateIdempotencyKey(0, "ctl-" + unitId),
                command = command,
                expectedRunId = _currentRunId ?? ""
            };
            StartCoroutine(Client.Post<ZonioUnitControlResponse>("/v0/zonio/units/" + Uri.EscapeDataString(unitId) + "/control", JsonUtility.ToJson(req), r => onDone?.Invoke(r)));
        }

        public void QueryRequestStatus(string requestId, Action<HttpResult<ZonioAssemblyRequestResponse>> onDone = null)
        {
            if (!Reality1Enabled || Client == null || string.IsNullOrEmpty(requestId)) return;
            StartCoroutine(GetRequestRoutine(requestId, onDone));
        }

        IEnumerator PostAssemblyRoutine(string path, string json, Action<HttpResult<ZonioAssemblyRequestResponse>> onDone)
        {
            HttpResult<ZonioAssemblyRequestResponse> res = null;
            yield return Client.Post<ZonioAssemblyRequestResponse>(path, json, r => res = r);
            if (res != null && res.Ok && res.Body != null)
            {
                LastCommandError = "";
                TrackRequest(res.Body);
            }
            else if (res != null)
            {
                LastCommandError = res.Error ?? ("HTTP " + res.Status);
                RequestsVersion++;
            }
            onDone?.Invoke(res);
        }

        IEnumerator GetRequestRoutine(string requestId, Action<HttpResult<ZonioAssemblyRequestResponse>> onDone)
        {
            HttpResult<ZonioAssemblyRequestResponse> res = null;
            yield return Client.Get<ZonioAssemblyRequestResponse>("/v0/zonio/requests/" + Uri.EscapeDataString(requestId), r => res = r);
            if (res != null && res.Ok && res.Body != null) TrackRequest(res.Body);
            onDone?.Invoke(res);
        }

        static string SanitizeTopicSegment(string s)
        {
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length && sb.Length < 32; i++)
            {
                char c = s[i];
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '_')
                    sb.Append(char.ToLowerInvariant(c));
                else
                    sb.Append('_');
            }
            return sb.ToString();
        }

        void HandleWsZonioState(ZonioStateResponse state, long recvTicks)
        {
            if (!Reality1Enabled || state == null) return;
            ApplyState(state, recvTicks);
        }

        void HandleWsReconnected()
        {
            if (!Reality1Enabled) return;
            _unitsRefreshPending = true;
        }

        void HandleWsUnitsDelta(ZonioUnitsDeltaEventMessage delta)
        {
            if (!Reality1Enabled || delta == null) return;
            if (delta.resetRequired || (!string.IsNullOrEmpty(delta.runId) && !string.Equals(delta.runId, UnitsRunId, StringComparison.Ordinal)))
            {
                _requests.Clear();
                LatestRequest = null;
                LastCommandError = "";
                RequestsVersion++;
                _unitsRefreshPending = true;
                return;
            }

            if (delta.removedUnitIds != null)
            {
                for (int i = 0; i < delta.removedUnitIds.Length; i++)
                {
                    string id = delta.removedUnitIds[i];
                    if (string.IsNullOrEmpty(id)) continue;
                    for (int j = _units.Count - 1; j >= 0; j--)
                    {
                        if (string.Equals(_units[j].unitId, id, StringComparison.Ordinal))
                        {
                            _units.RemoveAt(j);
                            break;
                        }
                    }
                }
            }

            if (delta.upsertedUnits != null)
            {
                for (int i = 0; i < delta.upsertedUnits.Length; i++)
                {
                    var u = delta.upsertedUnits[i];
                    if (u == null || string.IsNullOrEmpty(u.unitId)) continue;
                    int idx = -1;
                    for (int j = 0; j < _units.Count; j++)
                    {
                        if (string.Equals(_units[j].unitId, u.unitId, StringComparison.Ordinal)) { idx = j; break; }
                    }
                    if (idx >= 0) _units[idx] = u;
                    else _units.Add(u);
                }
            }

            if (delta.removedLinkIds != null)
            {
                for (int i = 0; i < delta.removedLinkIds.Length; i++)
                {
                    string id = delta.removedLinkIds[i];
                    if (string.IsNullOrEmpty(id)) continue;
                    for (int j = _links.Count - 1; j >= 0; j--)
                    {
                        if (string.Equals(_links[j].linkId, id, StringComparison.Ordinal))
                        {
                            _links.RemoveAt(j);
                            break;
                        }
                    }
                }
            }

            if (delta.upsertedLinks != null)
            {
                for (int i = 0; i < delta.upsertedLinks.Length; i++)
                {
                    var l = delta.upsertedLinks[i];
                    if (l == null || string.IsNullOrEmpty(l.linkId)) continue;
                    int idx = -1;
                    for (int j = 0; j < _links.Count; j++)
                    {
                        if (string.Equals(_links[j].linkId, l.linkId, StringComparison.Ordinal)) { idx = j; break; }
                    }
                    if (idx >= 0) _links[idx] = l;
                    else _links.Add(l);
                }
            }

            CatalogRevision = delta.catalogRevision;
            UnitsVersion++;
            _mountsRefreshPending = true;
        }

        /// <summary>
        /// Applies the telemetry of one unit in place (arrays of the message are adopted, nothing is copied). Unknown unit: ignored, the units snapshot/delta that
        /// introduces it carries its telemetry. A message of another run is ignored (the NEW_RUN path re-reads the units).
        /// </summary>
        void HandleWsUnitTelemetry(ZonioUnitTelemetryEventMessage msg)
        {
            if (!Reality1Enabled || msg == null || string.IsNullOrEmpty(msg.unitId)) return;
            if (!string.IsNullOrEmpty(msg.runId) && !string.IsNullOrEmpty(UnitsRunId) && !string.Equals(msg.runId, UnitsRunId, StringComparison.Ordinal)) return;
            if (DisableTelemetryForOracle) return;
            for (int i = 0; i < _units.Count; i++)
            {
                var u = _units[i];
                if (!string.Equals(u.unitId, msg.unitId, StringComparison.Ordinal)) continue;
                u.telemetryQuality = string.IsNullOrEmpty(msg.telemetryQuality) ? ZonioTelemetryQuality.Stale : msg.telemetryQuality;
                u.lastTelemetryUtc = msg.lastTelemetryUtc ?? "";
                u.values = msg.values ?? Array.Empty<ZonioTelemetryMetric>();
                u.actuators = msg.actuators ?? Array.Empty<ZonioActuatorState>();
                TelemetryVersion++;
                return;
            }
        }

        /// <summary>
        /// Oracle mutant (test-the-test, WI-065): the telemetry handler ignores every message, so //values and the label keep what the units snapshot said.
        /// Set in Begin() by the environment variable WHATIF_ORACLE_MUTANT=values-ignore-telemetry (the owned paths cannot extend run-lab.ps1 -OracleMutant, see the outbox).
        /// </summary>
        public static bool DisableTelemetryForOracle;
        public const string OracleMutantEnv = "WHATIF_ORACLE_MUTANT";
        public const string OracleMutantValue = "values-ignore-telemetry";

        void HandleWsRequestStatus(ZonioRequestStatusEventMessage msg)
        {
            if (!Reality1Enabled || msg == null || msg.request == null) return;
            if (!string.IsNullOrEmpty(_currentRunId) && !string.IsNullOrEmpty(msg.request.runId)
                && !string.Equals(msg.request.runId, _currentRunId, StringComparison.Ordinal))
            {
                return;
            }
            TrackRequest(msg.request);
        }

        void TrackRequest(ZonioAssemblyRequestResponse req)
        {
            if (req == null || string.IsNullOrEmpty(req.requestId)) return;
            _requests[req.requestId] = req;
            LatestRequest = req;
            RequestsVersion++;
        }

        void ApplyState(ZonioStateResponse state, long recvTicks)
        {
            if (!string.IsNullOrEmpty(state.runId) && !string.Equals(state.runId, _currentRunId, StringComparison.Ordinal))
            {
                _currentRunId = state.runId;
                _lastSeq = 0;
                Series.Clear();
                SeriesVersion++;
                _requests.Clear();
                LatestRequest = null;
                LastCommandError = "";
                RequestsVersion++;
                _unitsRefreshPending = true;
            }
            LatestState = state;
            LastSampleRecvTicks = recvTicks;
            StateVersion++;
        }

        IEnumerator PollLoop()
        {
            // Initial probe: 404 zonio-observer-disabled => Reality 2 only.
            ZonioStateResponse init = null;
            long initStatus = 0;
            string initErr = null;
            yield return Client.Get<ZonioStateResponse>("/v0/zonio/state", r =>
            {
                init = r.Body;
                initStatus = r.Status;
                initErr = r.Error;
            });
            Probed = true;
            if (initStatus == 404 || init == null || initErr != null)
            {
                Reality1Enabled = false;
                Debug.Log("WORKSHOP reality1 disabled (status=" + initStatus + " err=" + (initErr ?? "null") + ")");
                yield break;
            }

            Reality1Enabled = true;
            ApplyState(init, Stopwatch.GetTimestamp());
            Debug.Log("WORKSHOP reality1 enabled runId=" + init.runId + " conn=" + init.connectionState);

            yield return FetchBoardCatalogRoutine();
            yield return FetchUnitsRoutine();
            yield return FetchMountsRoutine();

            float nextRunsPoll = 0f;
            while (true)
            {
                long recvTicks = Stopwatch.GetTimestamp();
                ZonioStateResponse state = null;
                yield return Client.Get<ZonioStateResponse>("/v0/zonio/state", r => { if (r.Ok) state = r.Body; });
                if (state != null) ApplyState(state, recvTicks);

                if (_unitsRefreshPending && !_unitsRefreshInFlight)
                {
                    yield return FetchUnitsRoutine();
                }

                if (_mountsRefreshPending && !_mountsRefreshInFlight)
                {
                    yield return FetchMountsRoutine();
                }

                ZonioSeriesResponse series = null;
                string seriesPath = "/v0/zonio/series?sinceSeq=" + _lastSeq + "&maxPoints=" + ZonioRingBuffer.Capacity;
                yield return Client.Get<ZonioSeriesResponse>(seriesPath, r => { if (r.Ok) series = r.Body; });
                if (series != null) ApplySeries(series);

                if (Time.unscaledTime >= nextRunsPoll)
                {
                    nextRunsPoll = Time.unscaledTime + 5f;
                    ZonioRunsResponse runs = null;
                    yield return Client.Get<ZonioRunsResponse>("/v0/zonio/runs", r => { if (r.Ok) runs = r.Body; });
                    if (runs != null) LatestRuns = runs;
                }

                yield return new WaitForSecondsRealtime(1.0f);
            }
        }

        IEnumerator FetchUnitsRoutine()
        {
            _unitsRefreshInFlight = true;
            _unitsRefreshPending = false;
            ZonioUnitsResponse resp = null;
            long status = 0;
            yield return Client.Get<ZonioUnitsResponse>("/v0/zonio/units", r =>
            {
                status = r.Status;
                if (r.Ok) resp = r.Body;
            });
            UnitsProbed = true;
            if (resp != null)
            {
                ApplyUnitsResponse(resp);
            }
            else if (status == 404)
            {
                Capabilities = new ZonioCapabilities { canAssemble = false, upstreamKind = "disabled", rejectReason = "zonio-unit-bridge-disabled" };
                UnitsVersion++;
            }
            _unitsRefreshInFlight = false;
            _mountsRefreshPending = true;
        }

        IEnumerator FetchMountsRoutine()
        {
            if (Client == null) yield break;
            _mountsRefreshInFlight = true;
            _mountsRefreshPending = false;
            WorkshopMountsResponse resp = null;
            string url = "/v0/workshop/mounts?buildingId=" + Uri.EscapeDataString(_mountsBuildingId) + "&floorIndex=" + _mountsFloorIndex;
            yield return Client.Get<WorkshopMountsResponse>(url, r =>
            {
                if (r.Ok) resp = r.Body;
            });
            if (resp != null)
            {
                CurrentMounts = resp;
                MountsVersion++;
            }
            _mountsRefreshInFlight = false;
        }

        IEnumerator FetchBoardCatalogRoutine()
        {
            ZonioBoardCatalogResponse resp = null;
            long status = 0;
            string err = null;
            yield return Client.Get<ZonioBoardCatalogResponse>("/v0/zonio/board-catalog", r =>
            {
                status = r.Status;
                err = r.Error;
                if (r.Ok) resp = r.Body;
            });
            if (resp != null)
            {
                BoardCatalog = resp;
                BoardCatalogVersion++;
            }
            else
            {
                Debug.Log("WORKSHOP board-catalog unavailable (status=" + status + " err=" + (err ?? "null") + "), using fallback visuals");
            }
        }

        void ApplyUnitsResponse(ZonioUnitsResponse resp)
        {
            bool runChanged = !string.IsNullOrEmpty(resp.runId) && !string.Equals(resp.runId, UnitsRunId, StringComparison.Ordinal);
            if (runChanged)
            {
                _requests.Clear();
                LatestRequest = null;
                RequestsVersion++;
            }
            UnitsRunId = resp.runId ?? "";
            CatalogRevision = resp.catalogRevision;
            Capabilities = resp.capabilities ?? new ZonioCapabilities();
            Families = resp.families ?? Array.Empty<ZonioUnitFamilyDef>();
            _units.Clear();
            if (resp.units != null)
            {
                for (int i = 0; i < resp.units.Length; i++)
                {
                    if (resp.units[i] != null) _units.Add(resp.units[i]);
                }
            }
            _links.Clear();
            if (resp.links != null)
            {
                for (int i = 0; i < resp.links.Length; i++)
                {
                    if (resp.links[i] != null) _links.Add(resp.links[i]);
                }
            }
            UnitsVersion++;
        }

        void ApplySeries(ZonioSeriesResponse resp)
        {
            bool changed = false;
            if (resp.resetSeries || (!string.IsNullOrEmpty(resp.runId) && !string.Equals(resp.runId, _currentRunId, StringComparison.Ordinal)))
            {
                _currentRunId = resp.runId ?? "";
                _lastSeq = 0;
                Series.Clear();
                changed = true;
            }
            if (resp.points != null && resp.points.Length > 0)
            {
                for (int i = 0; i < resp.points.Length; i++)
                {
                    var pt = resp.points[i];
                    if (pt == null || pt.seq <= _lastSeq) continue;
                    Series.PushCopy(pt);
                    _lastSeq = pt.seq;
                    changed = true;
                }
            }
            if (changed) SeriesVersion++;
        }
    }
}
