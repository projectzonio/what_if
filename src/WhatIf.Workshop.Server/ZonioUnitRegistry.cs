using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace WhatIf.Workshop.Server;

public sealed class ZonioUnitRegistry : IAsyncDisposable
{
    public const int DeltaThrottleMs = 250; // navrh, nezmereno (4 Hz, contract §4.2)

    private readonly ZonioObserverOptions _options;
    private readonly ZonioRequestStore _store;
    private readonly WorkshopEventHub _eventHub;
    private readonly IReadOnlyDictionary<string, BuildingDef> _buildings;
    private readonly IClock _clock;
    private readonly HttpClient _http;
    private readonly object _gate = new();

    private readonly Dictionary<string, ZonioUnitDescriptor> _units = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ZonioUnitLinkDef> _links = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _unitIdBySimInstanceId = new(StringComparer.Ordinal);
    private readonly HashSet<string> _mqttPublishedBases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _gateConfigStatusByMac = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _gateSchemaErrorByMac = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _exitReasonByInstanceId = new(StringComparer.Ordinal);
    private readonly HashSet<string> _consoleInstanceIds = new(StringComparer.Ordinal);
    private readonly HashSet<string> _configGateMqttReadyInstanceIds = new(StringComparer.Ordinal);
    // WI-064 telemetry: in memory only (a persisted value would be a lie after a restart)
    private readonly Dictionary<string, ZonioTelemetry.UnitState> _telemetry = new(StringComparer.Ordinal);
    private readonly HashSet<string> _faultInstanceIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _telemetryFingerprint = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _telemetryBroadcastMs = new(StringComparer.Ordinal);
    private DateTime? _offlineSinceUtc;

    private ZonioUnitFamilyDef[] _families = Array.Empty<ZonioUnitFamilyDef>();
    private ZonioCapabilities _capabilities = new();
    private string _currentRunId = "";
    private long _catalogRevision;
    private bool _familiesProbed;
    private long _lastDeltaBroadcastMs;
    private int _disposed;

    public ZonioUnitRegistry(
        ZonioObserverOptions options,
        ZonioRequestStore store,
        WorkshopEventHub eventHub,
        IReadOnlyDictionary<string, BuildingDef> buildings,
        IClock? clock = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _eventHub = eventHub ?? throw new ArgumentNullException(nameof(eventHub));
        _buildings = buildings ?? throw new ArgumentNullException(nameof(buildings));
        _clock = clock ?? new SystemUtcClock();

        int timeoutMs = Math.Max(200, _options.RequestTimeoutMs);
        _http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
        if (!string.IsNullOrWhiteSpace(_options.UpstreamBearerToken))
        {
            _http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", _options.UpstreamBearerToken.Trim());
        }

        foreach (ZonioUnitDescriptor u in _store.GetPersistedUnits())
        {
            _units[u.unitId] = ZonioRequestStore.CloneUnit(u);
            if (!string.IsNullOrWhiteSpace(u.simInstanceId))
            {
                _unitIdBySimInstanceId[u.simInstanceId] = u.unitId;
            }
        }
        foreach (ZonioUnitLinkDef l in _store.GetPersistedLinks())
        {
            _links[l.linkId] = ZonioRequestStore.CloneLink(l);
        }
    }

    public ZonioUnitsResponse GetUnitsResponse()
    {
        lock (_gate)
        {
            return new ZonioUnitsResponse
            {
                protocol = WorkshopProtocol.Version,
                runId = _currentRunId,
                catalogRevision = _catalogRevision,
                capabilities = CloneCapabilities(_capabilities),
                families = CloneFamilies(_families),
                units = SortedUnitsLocked(),
                links = SortedLinksLocked()
            };
        }
    }

    public string GetCurrentRunId()
    {
        lock (_gate)
        {
            return _currentRunId;
        }
    }

    public ZonioCapabilities GetCapabilities()
    {
        lock (_gate)
        {
            return CloneCapabilities(_capabilities);
        }
    }

    public ZonioUnitFamilyDef? FindFamily(string familyId)
    {
        lock (_gate)
        {
            for (int i = 0; i < _families.Length; i++)
            {
                if (string.Equals(_families[i].id, familyId, StringComparison.Ordinal))
                {
                    return CloneFamily(_families[i]);
                }
            }
            return null;
        }
    }

    public bool HasAnyFamiliesCatalog()
    {
        lock (_gate)
        {
            return _families.Length > 0;
        }
    }

    public ZonioUnitDescriptor? FindUnit(string unitId)
    {
        lock (_gate)
        {
            return _units.TryGetValue(unitId, out ZonioUnitDescriptor? u) ? CloneWithTelemetryLocked(u) : null;
        }
    }

    public ZonioUnitLinkDef? FindLink(string linkId)
    {
        if (string.IsNullOrWhiteSpace(linkId))
        {
            return null;
        }

        lock (_gate)
        {
            return _links.TryGetValue(linkId, out ZonioUnitLinkDef? l) ? ZonioRequestStore.CloneLink(l) : null;
        }
    }

    public void RegisterUnityUnitReservation(
        string unitId,
        string simInstanceId,
        string family,
        bool provision,
        string baseTopic,
        ZonioUnitPlacement placement,
        string idempotencyKey,
        string utc)
    {
        lock (_gate)
        {
            var desc = new ZonioUnitDescriptor
            {
                unitId = unitId,
                simInstanceId = simInstanceId ?? "",
                sessionId = "default",
                family = family,
                displayLabel = string.IsNullOrWhiteSpace(simInstanceId) ? family : $"{family}:{simInstanceId}",
                provisionMode = string.Equals(family, "configgate", StringComparison.Ordinal) ? "provisioning" : (provision ? "gate" : "seeded"),
                lifecycleState = provision ? "provisioning" : "online",
                baseTopic = baseTopic ?? "",
                mac = "",
                origin = "unity",
                idempotencyKey = idempotencyKey ?? "",
                placement = ZonioRequestStore.ClonePlacement(placement),
                updatedUtc = utc
            };

            _units[unitId] = desc;
            if (!string.IsNullOrWhiteSpace(simInstanceId))
            {
                _unitIdBySimInstanceId[simInstanceId] = unitId;
            }
            _catalogRevision++;
            _store.SaveUnitsAndLinks(_units.Values, _links.Values, utc);

            EmitDeltaLocked(
                resetRequired: false,
                upsertedUnits: new[] { CloneWithTelemetryLocked(desc) },
                removedUnitIds: Array.Empty<string>(),
                upsertedLinks: Array.Empty<ZonioUnitLinkDef>(),
                removedLinkIds: Array.Empty<string>(),
                forceImmediate: true);
        }
    }

    public bool HasConsoleEvents(string instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return false;
        }
        lock (_gate)
        {
            return _consoleInstanceIds.Contains(instanceId);
        }
    }

    public bool IsConfigGateMqttReady(string instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return false;
        }
        lock (_gate)
        {
            return _configGateMqttReadyInstanceIds.Contains(instanceId);
        }
    }

    public void RegisterLink(ZonioUnitLinkDef link, string utc)
    {
        if (link == null || string.IsNullOrWhiteSpace(link.linkId))
        {
            return;
        }

        lock (_gate)
        {
            ZonioUnitLinkDef stored = ZonioRequestStore.CloneLink(link);
            _links[stored.linkId] = stored;
            _catalogRevision++;
            _store.SaveUnitsAndLinks(_units.Values, _links.Values, utc);

            EmitDeltaLocked(
                resetRequired: false,
                upsertedUnits: Array.Empty<ZonioUnitDescriptor>(),
                removedUnitIds: Array.Empty<string>(),
                upsertedLinks: new[] { ZonioRequestStore.CloneLink(stored) },
                removedLinkIds: Array.Empty<string>(),
                forceImmediate: true);
        }
    }

    public void RemoveLink(string linkId, string utc)
    {
        if (string.IsNullOrWhiteSpace(linkId))
        {
            return;
        }

        lock (_gate)
        {
            if (!_links.Remove(linkId))
            {
                return;
            }
            _catalogRevision++;
            _store.SaveUnitsAndLinks(_units.Values, _links.Values, utc);

            EmitDeltaLocked(
                resetRequired: false,
                upsertedUnits: Array.Empty<ZonioUnitDescriptor>(),
                removedUnitIds: Array.Empty<string>(),
                upsertedLinks: Array.Empty<ZonioUnitLinkDef>(),
                removedLinkIds: new[] { linkId },
                forceImmediate: true);
        }
    }

    public void MarkUnitRemovedLocally(string unitId, string utc)
    {
        lock (_gate)
        {
            if (_units.TryGetValue(unitId, out ZonioUnitDescriptor? desc))
            {
                desc.lifecycleState = "removed";
                desc.updatedUtc = utc;
                _catalogRevision++;
                _store.SaveUnitsAndLinks(_units.Values, _links.Values, utc);
                EmitDeltaLocked(
                    resetRequired: false,
                    upsertedUnits: Array.Empty<ZonioUnitDescriptor>(),
                    removedUnitIds: new[] { unitId },
                    upsertedLinks: Array.Empty<ZonioUnitLinkDef>(),
                    removedLinkIds: Array.Empty<string>(),
                    forceImmediate: true);
            }
        }
    }

    public async Task OnPollObservedAsync(ZonioReadObserver.ZonioPollObservation obs, CancellationToken ct = default)
    {
        if (obs.UpstreamOffline)
        {
            lock (_gate)
            {
                _capabilities.canAssemble = false;
                _capabilities.canLinkHttp = false;
                _capabilities.canLinkHome = false;
                _capabilities.upstreamKind = "offline";
                _capabilities.rejectReason = "upstream-offline";
                _offlineSinceUtc ??= _clock.UtcNow;
                EmitTelemetryChangesLocked();
            }
            return;
        }

        if (!_familiesProbed || obs.IsNewRun)
        {
            await ProbeCapabilitiesAndFamiliesAsync(ct);
        }

        string nowUtc = WorkshopProtocol.FormatUtc(_clock.UtcNow);
        List<ZonioAssemblyRequestResponse> recoveredNotifications = new();

        lock (_gate)
        {
            bool runChanged = !string.Equals(_currentRunId, obs.RunId, StringComparison.Ordinal);
            if (runChanged)
            {
                _currentRunId = obs.RunId;
                _catalogRevision = 0;
                _mqttPublishedBases.Clear();
                _gateConfigStatusByMac.Clear();
                _gateSchemaErrorByMac.Clear();
                _exitReasonByInstanceId.Clear();
                _consoleInstanceIds.Clear();
                _configGateMqttReadyInstanceIds.Clear();
                _unitIdBySimInstanceId.Clear();
                _units.Clear();
                _links.Clear();
                _telemetry.Clear();
                _faultInstanceIds.Clear();
                _telemetryFingerprint.Clear();
                _telemetryBroadcastMs.Clear();
            }

            if (!string.IsNullOrWhiteSpace(obs.EventsJson))
            {
                ApplyEventsJsonLocked(obs.EventsJson);
            }

            Dictionary<string, ZonioUnitDescriptor> prevUnits = new(_units.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, ZonioUnitDescriptor> kv in _units)
            {
                prevUnits[kv.Key] = ZonioRequestStore.CloneUnit(kv.Value);
            }

            Dictionary<string, ZonioUnitLinkDef> prevLinks = new(_links.Count, StringComparer.Ordinal);
            foreach (KeyValuePair<string, ZonioUnitLinkDef> kv in _links)
            {
                prevLinks[kv.Key] = ZonioRequestStore.CloneLink(kv.Value);
            }

            if (!string.IsNullOrWhiteSpace(obs.SnapshotJson))
            {
                ApplySnapshotJsonLocked(obs.SnapshotJson, obs.RunId, obs.IsNewRun, nowUtc, recoveredNotifications);
            }

            _offlineSinceUtc = null;
            if (!string.IsNullOrWhiteSpace(obs.EventsJson))
            {
                ApplyTelemetryEventsJsonLocked(obs.EventsJson);
            }

            ComputeAndEmitDeltaLocked(prevUnits, prevLinks, resetRequired: obs.IsNewRun || obs.CursorEvicted || runChanged, nowUtc);
            EmitTelemetryChangesLocked();
        }

        for (int i = 0; i < recoveredNotifications.Count; i++)
        {
            var statusEvt = new ZonioRequestStatusEventMessage
            {
                protocol = WorkshopProtocol.Version,
                type = "zonio-request-status",
                request = recoveredNotifications[i]
            };
            await _eventHub.BroadcastZonioRequestStatusAsync(statusEvt, ct);
        }
    }

    private async Task ProbeCapabilitiesAndFamiliesAsync(CancellationToken ct)
    {
        string baseUrl = (_options.UpstreamUrl ?? ZonioObserverOptions.DefaultUpstreamUrl).TrimEnd('/');
        string prefix = ZonioReadObserver.NormalizePathPrefix(_options.UpstreamPathPrefix);

        string[] candidateUrls = string.Equals(prefix, ZonioObserverOptions.DefaultUpstreamPathPrefix, StringComparison.Ordinal)
            ? new[] { $"{baseUrl}/api/families", $"{baseUrl}{prefix}/families" }
            : new[] { $"{baseUrl}{prefix}/families" };

        ZonioUnitFamilyDef[]? loadedFamilies = null;
        HttpStatusCode? lastStatus = null;

        for (int i = 0; i < candidateUrls.Length; i++)
        {
            try
            {
                using HttpResponseMessage resp = await _http.GetAsync(candidateUrls[i], ct);
                lastStatus = resp.StatusCode;
                if (resp.IsSuccessStatusCode)
                {
                    string json = await resp.Content.ReadAsStringAsync(ct);
                    using JsonDocument doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                    {
                        loadedFamilies = ParseFamilies(doc.RootElement);
                        break;
                    }
                    if (doc.RootElement.TryGetProperty("families", out JsonElement famArr) && famArr.ValueKind == JsonValueKind.Array)
                    {
                        loadedFamilies = ParseFamilies(famArr);
                        break;
                    }
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch
            {
            }
        }

        lock (_gate)
        {
            _familiesProbed = true;
            if (loadedFamilies != null)
            {
                _families = loadedFamilies;
                _capabilities.canAssemble = true;
                _capabilities.canLinkHttp = true;
                _capabilities.upstreamKind = "viz-lab";
                _capabilities.rejectReason = "";
            }
            else
            {
                _families = Array.Empty<ZonioUnitFamilyDef>();
                _capabilities.canAssemble = false;
                _capabilities.canLinkHttp = false;
                _capabilities.canLinkHome = false;
                _capabilities.upstreamKind = prefix.Contains("ai-bridge", StringComparison.OrdinalIgnoreCase)
                    ? "app-readonly"
                    : (lastStatus == null ? "offline" : "soak-readonly");
                _capabilities.rejectReason = "write-upstream-readonly";
            }
        }
    }

    private void ApplyEventsJsonLocked(string eventsJson)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(eventsJson);
            if (!doc.RootElement.TryGetProperty("events", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return;
            }

            foreach (JsonElement evt in arr.EnumerateArray())
            {
                string kind = GetString(evt, "kind");
                JsonElement data = evt.TryGetProperty("data", out JsonElement d) && d.ValueKind == JsonValueKind.Object ? d : default;

                if (string.Equals(kind, "mqtt.publish", StringComparison.Ordinal))
                {
                    string topic = data.ValueKind == JsonValueKind.Object ? GetString(data, "topic") : GetString(evt, "entity");
                    if (!string.IsNullOrWhiteSpace(topic))
                    {
                        _mqttPublishedBases.Add(topic);
                    }
                }
                else if (string.Equals(kind, "fw.exit", StringComparison.Ordinal))
                {
                    string instId = data.ValueKind == JsonValueKind.Object ? GetString(data, "instanceId") : GetString(evt, "entity");
                    if (!string.IsNullOrWhiteSpace(instId))
                    {
                        int code = TryGetInt(data, "code", out int c) ? c : 0;
                        _exitReasonByInstanceId[instId] = code == 0 ? "exited-0" : $"exit-code-{code}";
                    }
                }
                else if (string.Equals(kind, "fw.gate.configstatus", StringComparison.Ordinal))
                {
                    string mac = data.ValueKind == JsonValueKind.Object ? GetString(data, "mac") : GetString(evt, "entity");
                    string status = data.ValueKind == JsonValueKind.Object ? GetString(data, "status") : "";
                    if (!string.IsNullOrWhiteSpace(mac) && !string.IsNullOrWhiteSpace(status))
                    {
                        _gateConfigStatusByMac[mac] = status;
                    }
                }
                else if (string.Equals(kind, "fw.console", StringComparison.Ordinal))
                {
                    string instId = GetString(evt, "entity");
                    if (!string.IsNullOrWhiteSpace(instId))
                    {
                        _consoleInstanceIds.Add(instId);
                        string summary = GetString(evt, "summary");
                        if (summary.Contains("[MQTT] connected", StringComparison.Ordinal))
                        {
                            _configGateMqttReadyInstanceIds.Add(instId);
                        }
                    }
                }
                else if (string.Equals(kind, "fw.gate.schema", StringComparison.Ordinal))
                {
                    string mac = data.ValueKind == JsonValueKind.Object ? GetString(data, "mac") : GetString(evt, "entity");
                    string err = data.ValueKind == JsonValueKind.Object ? GetString(data, "schemaError") : "";
                    if (!string.IsNullOrWhiteSpace(mac) && !string.IsNullOrWhiteSpace(err))
                    {
                        _gateSchemaErrorByMac[mac] = err;
                    }
                }
            }
        }
        catch
        {
        }
    }

    private void ApplySnapshotJsonLocked(
        string snapshotJson,
        string runId,
        bool isNewRun,
        string nowUtc,
        List<ZonioAssemblyRequestResponse> recoveredNotifications)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(snapshotJson);
            JsonElement snap = doc.RootElement;
            if (snap.TryGetProperty("snapshot", out JsonElement inner) && inner.ValueKind == JsonValueKind.Object)
            {
                snap = inner;
            }

            bool hasHome = snap.TryGetProperty("home", out JsonElement homeEl) && homeEl.ValueKind == JsonValueKind.Object;
            if (_capabilities.canAssemble)
            {
                _capabilities.canLinkHome = hasHome;
            }

            var liveInstancesById = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (snap.TryGetProperty("instances", out JsonElement instArr) && instArr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement inst in instArr.EnumerateArray())
                {
                    string instId = GetString(inst, "instanceId");
                    if (!string.IsNullOrWhiteSpace(instId))
                    {
                        liveInstancesById[instId] = inst;
                    }
                }
            }

            var pendingGateByMac = new Dictionary<string, (string ConfigStatus, string SchemaError)>(StringComparer.OrdinalIgnoreCase);
            if (snap.TryGetProperty("gate", out JsonElement gateEl)
                && gateEl.ValueKind == JsonValueKind.Object
                && gateEl.TryGetProperty("pending", out JsonElement pendArr)
                && pendArr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement p in pendArr.EnumerateArray())
                {
                    string mac = GetString(p, "mac");
                    if (!string.IsNullOrWhiteSpace(mac))
                    {
                        pendingGateByMac[mac] = (GetString(p, "configStatus"), GetString(p, "schemaError"));
                    }
                }
            }

            // Kill/restart recovery (Contract §5.4.3): never re-issue fw.mount!
            List<ZonioAssemblyRequestRecord> pendingRecovery = _store.GetPendingRecoveryRecords();
            for (int i = 0; i < pendingRecovery.Count; i++)
            {
                ZonioAssemblyRequestRecord rec = pendingRecovery[i];
                bool sameRun = string.Equals(rec.response.runId, runId, StringComparison.Ordinal);
                JsonElement instEl = default;
                bool hasInst = !string.IsNullOrWhiteSpace(rec.simInstanceId)
                    && liveInstancesById.TryGetValue(rec.simInstanceId, out instEl);
                bool exited = hasInst && TryGetBool(instEl, "exited", out bool ex) && ex;

                bool confirmed = false;
                if (string.Equals(rec.operation, "remove-unit", StringComparison.Ordinal))
                {
                    confirmed = sameRun && (!hasInst || exited);
                }
                else
                {
                    confirmed = sameRun && hasInst && !exited;
                }

                ZonioAssemblyRequestResponse? updated = _store.UpdateRequest(rec.response.requestId, r =>
                {
                    r.pendingRecovery = false;
                    r.response.status = confirmed ? "confirmed" : "rejected";
                    if (!confirmed)
                    {
                        r.response.errorCode = "server-restarted-before-confirm";
                        r.response.message = "Server restarted before operation was confirmed by Zonio sim.";
                    }
                }, nowUtc);

                if (updated != null)
                {
                    recoveredNotifications.Add(updated);
                }

                if (!confirmed && string.Equals(rec.operation, "create-unit", StringComparison.Ordinal)
                    && !string.IsNullOrWhiteSpace(rec.unitId)
                    && _units.TryGetValue(rec.unitId, out ZonioUnitDescriptor? reservedUnit)
                    && string.IsNullOrWhiteSpace(reservedUnit.simInstanceId))
                {
                    _units.Remove(rec.unitId);
                }
            }

            // Reconcile live instances from snapshot
            foreach (KeyValuePair<string, JsonElement> kv in liveInstancesById)
            {
                string instId = kv.Key;
                JsonElement inst = kv.Value;

                string family = GetString(inst, "family");
                string baseTopic = GetString(inst, "base");
                string mode = GetString(inst, "mode");
                bool provision = TryGetBool(inst, "provision", out bool prov) && prov;
                bool exited = TryGetBool(inst, "exited", out bool exVal) && exVal;
                int exitCode = TryGetInt(inst, "exitCode", out int ecVal) ? ecVal : 0;
                int gatePort = TryGetInt(inst, "gatePort", out int gpVal) ? gpVal : 0;
                int apCtrlPort = TryGetInt(inst, "apCtrlPort", out int apVal) ? apVal : 0;
                string mac = GetString(inst, "mac");

                string schemaError = "";
                string gateConfigStatus = "";
                if (!string.IsNullOrWhiteSpace(mac))
                {
                    if (pendingGateByMac.TryGetValue(mac, out var gp))
                    {
                        gateConfigStatus = gp.ConfigStatus;
                        schemaError = gp.SchemaError;
                    }
                    if (string.IsNullOrWhiteSpace(gateConfigStatus) && _gateConfigStatusByMac.TryGetValue(mac, out string? evStatus))
                    {
                        gateConfigStatus = evStatus;
                    }
                    if (string.IsNullOrWhiteSpace(schemaError) && _gateSchemaErrorByMac.TryGetValue(mac, out string? evErr))
                    {
                        schemaError = evErr;
                    }
                }

                string lifecycleState;
                if (!string.IsNullOrWhiteSpace(schemaError) || (exited && exitCode != 0))
                {
                    lifecycleState = "fault";
                }
                else if (exited)
                {
                    lifecycleState = "removed";
                }
                else if (provision || string.Equals(mode, "provisioning", StringComparison.Ordinal))
                {
                    bool hasMqtt = !string.IsNullOrWhiteSpace(baseTopic) && HasMqttForBaseLocked(baseTopic);
                    lifecycleState = string.Equals(gateConfigStatus, "success", StringComparison.OrdinalIgnoreCase) || hasMqtt
                        ? "online"
                        : "provisioning";
                }
                else
                {
                    lifecycleState = "online";
                }

                if (!_unitIdBySimInstanceId.TryGetValue(instId, out string? unitId) || !_units.TryGetValue(unitId, out ZonioUnitDescriptor? desc))
                {
                    unitId = "sim:" + instId;
                    ZonioUnitPlacement placement = AssignDeterministicFloor0PlacementLocked(unitId);
                    desc = new ZonioUnitDescriptor
                    {
                        unitId = unitId,
                        simInstanceId = instId,
                        sessionId = "default",
                        family = family,
                        displayLabel = $"{family}:{instId}",
                        provisionMode = string.Equals(mode, "provisioning", StringComparison.Ordinal) ? "provisioning" : (provision ? "gate" : "seeded"),
                        lifecycleState = lifecycleState,
                        baseTopic = baseTopic,
                        mac = mac,
                        gatePort = gatePort,
                        apCtrlPort = apCtrlPort,
                        schemaError = schemaError,
                        origin = "sim",
                        idempotencyKey = "",
                        placement = placement,
                        updatedUtc = nowUtc
                    };
                    _units[unitId] = desc;
                    _unitIdBySimInstanceId[instId] = unitId;
                }
                else
                {
                    desc.family = string.IsNullOrWhiteSpace(family) ? desc.family : family;
                    desc.displayLabel = $"{desc.family}:{instId}";
                    desc.baseTopic = string.IsNullOrWhiteSpace(baseTopic) ? desc.baseTopic : baseTopic;
                    desc.mac = string.IsNullOrWhiteSpace(mac) ? desc.mac : mac;
                    desc.gatePort = gatePort > 0 ? gatePort : desc.gatePort;
                    desc.apCtrlPort = apCtrlPort > 0 ? apCtrlPort : desc.apCtrlPort;
                    desc.schemaError = schemaError;
                    desc.lifecycleState = lifecycleState;
                    desc.updatedUtc = nowUtc;
                }
            }

            // Units that disappeared from snapshot.instances[] while runId remained the same -> removed
            if (!isNewRun)
            {
                foreach (ZonioUnitDescriptor u in _units.Values)
                {
                    if (!string.IsNullOrWhiteSpace(u.simInstanceId)
                        && !liveInstancesById.ContainsKey(u.simInstanceId)
                        && !string.Equals(u.lifecycleState, "removed", StringComparison.Ordinal))
                    {
                        u.lifecycleState = "removed";
                        u.updatedUtc = nowUtc;
                    }
                }
            }
        }
        catch
        {
        }
    }

    private bool HasMqttForBaseLocked(string baseTopic)
    {
        foreach (string t in _mqttPublishedBases)
        {
            if (t.StartsWith(baseTopic, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private ZonioUnitPlacement AssignDeterministicFloor0PlacementLocked(string excludeUnitId)
    {
        const string defaultBuildingId = "building.skyscraper.v0";
        if (_buildings.TryGetValue(defaultBuildingId, out BuildingDef? building)
            && building.floors != null
            && building.floors.Length > 0
            && building.floors[0].slots != null
            && building.floors[0].slots.Length > 0)
        {
            var occupiedSlots = new HashSet<string>(StringComparer.Ordinal);
            foreach (ZonioUnitDescriptor u in _units.Values)
            {
                if (!string.Equals(u.unitId, excludeUnitId, StringComparison.Ordinal)
                    && !string.Equals(u.lifecycleState, "removed", StringComparison.Ordinal)
                    && string.Equals(u.placement.buildingId, defaultBuildingId, StringComparison.Ordinal)
                    && u.placement.floorIndex == 0
                    && !string.IsNullOrWhiteSpace(u.placement.slotId))
                {
                    occupiedSlots.Add(u.placement.slotId);
                }
            }

            var sortedSlots = new List<SlotDef>(building.floors[0].slots);
            sortedSlots.Sort((a, b) => string.CompareOrdinal(a.id, b.id));
            for (int i = 0; i < sortedSlots.Count; i++)
            {
                SlotDef s = sortedSlots[i];
                if (!string.IsNullOrWhiteSpace(s.id) && !occupiedSlots.Contains(s.id))
                {
                    return new ZonioUnitPlacement
                    {
                        buildingId = defaultBuildingId,
                        floorIndex = 0,
                        slotId = s.id,
                        x = s.x,
                        y = building.floors[0].elevation,
                        z = s.z,
                        yawDeg = 0.0
                    };
                }
            }
        }

        // Fallback near ZonioDesk3D (67.8, 0, 48.8)
        return new ZonioUnitPlacement
        {
            buildingId = defaultBuildingId,
            floorIndex = 0,
            slotId = "lab-desk-auto",
            x = 67.8,
            y = 0.0,
            z = 48.8,
            yawDeg = 0.0
        };
    }

    private void ComputeAndEmitDeltaLocked(
        Dictionary<string, ZonioUnitDescriptor> prevUnits,
        Dictionary<string, ZonioUnitLinkDef> prevLinks,
        bool resetRequired,
        string nowUtc)
    {
        var upsertedUnits = new List<ZonioUnitDescriptor>();
        var removedUnitIds = new List<string>();
        var upsertedLinks = new List<ZonioUnitLinkDef>();
        var removedLinkIds = new List<string>();

        foreach (KeyValuePair<string, ZonioUnitDescriptor> kv in _units)
        {
            if (!prevUnits.TryGetValue(kv.Key, out ZonioUnitDescriptor? prev) || !UnitEquals(prev, kv.Value))
            {
                upsertedUnits.Add(CloneWithTelemetryLocked(kv.Value));
            }
        }
        foreach (string prevId in prevUnits.Keys)
        {
            if (!_units.ContainsKey(prevId))
            {
                removedUnitIds.Add(prevId);
            }
        }

        foreach (KeyValuePair<string, ZonioUnitLinkDef> kv in _links)
        {
            if (!prevLinks.TryGetValue(kv.Key, out ZonioUnitLinkDef? prev) || !LinkEquals(prev, kv.Value))
            {
                upsertedLinks.Add(ZonioRequestStore.CloneLink(kv.Value));
            }
        }
        foreach (string prevId in prevLinks.Keys)
        {
            if (!_links.ContainsKey(prevId))
            {
                removedLinkIds.Add(prevId);
            }
        }

        bool hasChanges = resetRequired
            || upsertedUnits.Count > 0
            || removedUnitIds.Count > 0
            || upsertedLinks.Count > 0
            || removedLinkIds.Count > 0;

        if (!hasChanges)
        {
            return;
        }

        _catalogRevision++;
        _store.SaveUnitsAndLinks(_units.Values, _links.Values, nowUtc);

        EmitDeltaLocked(
            resetRequired,
            upsertedUnits.ToArray(),
            removedUnitIds.ToArray(),
            upsertedLinks.ToArray(),
            removedLinkIds.ToArray(),
            forceImmediate: resetRequired);
    }

    private void EmitDeltaLocked(
        bool resetRequired,
        ZonioUnitDescriptor[] upsertedUnits,
        string[] removedUnitIds,
        ZonioUnitLinkDef[] upsertedLinks,
        string[] removedLinkIds,
        bool forceImmediate)
    {
        long nowMs = Environment.TickCount64;
        if (!forceImmediate && nowMs - _lastDeltaBroadcastMs < DeltaThrottleMs)
        {
            return;
        }
        _lastDeltaBroadcastMs = nowMs;

        var msg = new ZonioUnitsDeltaEventMessage
        {
            protocol = WorkshopProtocol.Version,
            type = "zonio-units-delta",
            runId = _currentRunId,
            catalogRevision = _catalogRevision,
            resetRequired = resetRequired,
            upsertedUnits = upsertedUnits,
            removedUnitIds = removedUnitIds,
            upsertedLinks = upsertedLinks,
            removedLinkIds = removedLinkIds
        };

        _ = Task.Run(() => _eventHub.BroadcastZonioUnitsDeltaAsync(msg));
    }

    // WI-064 --------------------------------------------------------------------------------------------------------------------

    private ZonioUnitDescriptor CloneWithTelemetryLocked(ZonioUnitDescriptor u)
    {
        ZonioUnitDescriptor c = ZonioRequestStore.CloneUnit(u);
        if (_telemetry.TryGetValue(u.unitId, out ZonioTelemetry.UnitState? st))
        {
            st.Fill(c, st.Quality(c.family, c.lifecycleState, IsFaultInstanceLocked(c), _clock.UtcNow, OfflineForLocked()));
        }
        else
        {
            c.telemetryQuality = IsFaultInstanceLocked(c) || string.Equals(c.lifecycleState, "fault", StringComparison.Ordinal)
                ? ZonioTelemetryQuality.Fault
                : ZonioTelemetryQuality.Stale;
        }
        return c;
    }

    private bool IsFaultInstanceLocked(ZonioUnitDescriptor u) =>
        !string.IsNullOrEmpty(u.simInstanceId) && _faultInstanceIds.Contains(u.simInstanceId);

    private TimeSpan? OfflineForLocked() => _offlineSinceUtc.HasValue ? _clock.UtcNow - _offlineSinceUtc.Value : null;

    private ZonioUnitDescriptor? FindUnitByTopicLocked(string topic, out string sub)
    {
        sub = "";
        ZonioUnitDescriptor? best = null;
        foreach (ZonioUnitDescriptor u in _units.Values)
        {
            if (string.IsNullOrEmpty(u.baseTopic) || string.Equals(u.lifecycleState, "removed", StringComparison.Ordinal))
            {
                continue;
            }
            string? s = ZonioTelemetry.SubTopic(u.baseTopic, topic);
            if (s != null && (best == null || u.baseTopic.Length > best.baseTopic.Length))
            {
                best = u;
                sub = s;
            }
        }
        return best;
    }

    // Second pass over the poll's events (the snapshot has been applied, so every unit's baseTopic is known).
    private void ApplyTelemetryEventsJsonLocked(string eventsJson)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(eventsJson);
            if (!doc.RootElement.TryGetProperty("events", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
            {
                return;
            }
            DateTime now = _clock.UtcNow;
            foreach (JsonElement evt in arr.EnumerateArray())
            {
                string kind = GetString(evt, "kind");
                JsonElement data = evt.TryGetProperty("data", out JsonElement d) && d.ValueKind == JsonValueKind.Object ? d : default;
                if (string.Equals(kind, "fw.exit", StringComparison.Ordinal))
                {
                    string instId = data.ValueKind == JsonValueKind.Object ? GetString(data, "instanceId") : "";
                    if (string.IsNullOrWhiteSpace(instId))
                    {
                        instId = GetString(evt, "entity");
                    }
                    bool failed = (TryGetInt(data, "code", out int code) && code != 0)
                        || (data.ValueKind == JsonValueKind.Object && !string.IsNullOrEmpty(GetString(data, "error")));
                    if (failed && !string.IsNullOrWhiteSpace(instId))
                    {
                        _faultInstanceIds.Add(instId);
                    }
                    continue;
                }
                if (!string.Equals(kind, "mqtt.publish", StringComparison.Ordinal) || data.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }
                string topic = GetString(data, "topic");
                ZonioUnitDescriptor? unit = FindUnitByTopicLocked(topic, out string sub);
                if (unit == null || !ZonioTelemetry.IsSupportedFamily(unit.family) || !ZonioTelemetry.IsModelledSubTopic(unit.family, sub))
                {
                    continue;
                }

                string tsText = GetString(evt, "tsWall");
                DateTime sampleUtc = DateTime.TryParse(tsText, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime ts)
                    ? ts
                    : now;
                if (string.IsNullOrEmpty(tsText))
                {
                    tsText = WorkshopProtocol.FormatUtc(sampleUtc);
                }

                if (!_telemetry.TryGetValue(unit.unitId, out ZonioTelemetry.UnitState? st))
                {
                    st = new ZonioTelemetry.UnitState();
                    _telemetry[unit.unitId] = st;
                }

                // plain == null: fw-lab could not decode the payload (enc "binary", or longer than its 300-char cap) -> unreadable, never a value.
                string? plain = data.TryGetProperty("plain", out JsonElement pl) && pl.ValueKind == JsonValueKind.String ? pl.GetString() : null;
                ZonioTelemetry.ParseOutcome outcome = ZonioTelemetry.TryParse(unit.family, sub, plain, tsText, out ZonioTelemetry.ParseResult res);
                if (outcome == ZonioTelemetry.ParseOutcome.Parsed)
                {
                    st.Apply(res, sampleUtc, tsText);
                }
                else
                {
                    st.UnreadableSeen = true;
                }
            }
        }
        catch (JsonException)
        {
        }
    }

    // One lightweight message per unit whose telemetry (values/actuators/quality) changed; max 1 per DeltaThrottleMs per unit.
    private void EmitTelemetryChangesLocked()
    {
        long nowMs = Environment.TickCount64;
        foreach (KeyValuePair<string, ZonioTelemetry.UnitState> kv in _telemetry)
        {
            if (!_units.TryGetValue(kv.Key, out ZonioUnitDescriptor? u))
            {
                continue;
            }
            ZonioUnitDescriptor c = CloneWithTelemetryLocked(u);
            string fp = ZonioTelemetry.Fingerprint(c);
            if (_telemetryFingerprint.TryGetValue(kv.Key, out string? prev) && string.Equals(prev, fp, StringComparison.Ordinal))
            {
                continue;
            }
            if (_telemetryBroadcastMs.TryGetValue(kv.Key, out long last) && nowMs - last < DeltaThrottleMs)
            {
                continue; // throttled: fingerprint stays old, so the next poll sends it
            }
            _telemetryFingerprint[kv.Key] = fp;
            _telemetryBroadcastMs[kv.Key] = nowMs;
            var msg = new ZonioUnitTelemetryEventMessage
            {
                protocol = WorkshopProtocol.Version,
                type = "zonio-unit-telemetry",
                runId = _currentRunId,
                unitId = c.unitId,
                telemetryQuality = c.telemetryQuality,
                lastTelemetryUtc = c.lastTelemetryUtc,
                values = c.values,
                actuators = c.actuators
            };
            _ = Task.Run(() => _eventHub.BroadcastZonioUnitTelemetryAsync(msg));
        }
    }

    private ZonioUnitDescriptor[] SortedUnitsLocked()
    {
        var keys = new List<string>(_units.Keys);
        keys.Sort(StringComparer.Ordinal);
        var arr = new ZonioUnitDescriptor[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            arr[i] = CloneWithTelemetryLocked(_units[keys[i]]);
        }
        return arr;
    }

    private ZonioUnitLinkDef[] SortedLinksLocked()
    {
        var keys = new List<string>(_links.Keys);
        keys.Sort(StringComparer.Ordinal);
        var arr = new ZonioUnitLinkDef[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            arr[i] = ZonioRequestStore.CloneLink(_links[keys[i]]);
        }
        return arr;
    }

    private static ZonioUnitFamilyDef[] ParseFamilies(JsonElement arr)
    {
        var list = new List<ZonioUnitFamilyDef>();
        foreach (JsonElement item in arr.EnumerateArray())
        {
            string id = GetString(item, "id");
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }
            string label = GetString(item, "label");
            string mode = GetString(item, "mode");
            bool reqGate = TryGetBool(item, "requiresGateProvisioning", out bool rg) && rg;

            list.Add(new ZonioUnitFamilyDef
            {
                id = id,
                label = string.IsNullOrWhiteSpace(label) ? id : label,
                mode = string.IsNullOrWhiteSpace(mode) ? "seeded" : mode,
                requiresGateProvisioning = reqGate,
                defaultSlotKinds = Array.Empty<string>(),
                supportedTriggers = Array.Empty<string>()
            });
        }
        return list.ToArray();
    }

    private static bool UnitEquals(ZonioUnitDescriptor a, ZonioUnitDescriptor b) =>
        string.Equals(a.unitId, b.unitId, StringComparison.Ordinal)
        && string.Equals(a.simInstanceId, b.simInstanceId, StringComparison.Ordinal)
        && string.Equals(a.lifecycleState, b.lifecycleState, StringComparison.Ordinal)
        && string.Equals(a.baseTopic, b.baseTopic, StringComparison.Ordinal)
        && string.Equals(a.mac, b.mac, StringComparison.Ordinal)
        && string.Equals(a.schemaError, b.schemaError, StringComparison.Ordinal)
        && string.Equals(a.homeUnitId, b.homeUnitId, StringComparison.Ordinal);

    private static bool LinkEquals(ZonioUnitLinkDef a, ZonioUnitLinkDef b) =>
        string.Equals(a.linkId, b.linkId, StringComparison.Ordinal)
        && string.Equals(a.state, b.state, StringComparison.Ordinal)
        && string.Equals(a.reason, b.reason, StringComparison.Ordinal)
        && string.Equals(a.matchPlain, b.matchPlain, StringComparison.Ordinal)
        && string.Equals(a.outputPlain, b.outputPlain, StringComparison.Ordinal);

    private static ZonioCapabilities CloneCapabilities(ZonioCapabilities c) => new()
    {
        canAssemble = c.canAssemble,
        canLinkHttp = c.canLinkHttp,
        canLinkHome = c.canLinkHome,
        upstreamKind = c.upstreamKind ?? "offline",
        rejectReason = c.rejectReason ?? ""
    };

    private static ZonioUnitFamilyDef CloneFamily(ZonioUnitFamilyDef f) => new()
    {
        id = f.id ?? "",
        label = f.label ?? "",
        mode = f.mode ?? "seeded",
        requiresGateProvisioning = f.requiresGateProvisioning,
        defaultSlotKinds = (string[])(f.defaultSlotKinds ?? Array.Empty<string>()).Clone(),
        supportedTriggers = (string[])(f.supportedTriggers ?? Array.Empty<string>()).Clone()
    };

    private static ZonioUnitFamilyDef[] CloneFamilies(ZonioUnitFamilyDef[] arr)
    {
        var copy = new ZonioUnitFamilyDef[arr.Length];
        for (int i = 0; i < arr.Length; i++)
        {
            copy[i] = CloneFamily(arr[i]);
        }
        return copy;
    }

    private static string GetString(JsonElement el, string prop)
    {
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out JsonElement val) && val.ValueKind == JsonValueKind.String)
        {
            return val.GetString() ?? "";
        }
        return "";
    }

    private static bool TryGetBool(JsonElement el, string prop, out bool value)
    {
        if (el.ValueKind == JsonValueKind.Object
            && el.TryGetProperty(prop, out JsonElement val)
            && (val.ValueKind == JsonValueKind.True || val.ValueKind == JsonValueKind.False))
        {
            value = val.GetBoolean();
            return true;
        }
        value = false;
        return false;
    }

    private static bool TryGetInt(JsonElement el, string prop, out int value)
    {
        if (el.ValueKind == JsonValueKind.Object
            && el.TryGetProperty(prop, out JsonElement val)
            && val.ValueKind == JsonValueKind.Number
            && val.TryGetInt32(out value))
        {
            return true;
        }
        value = 0;
        return false;
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            _http.Dispose();
        }
        return ValueTask.CompletedTask;
    }

    private sealed class SystemUtcClock : IClock
    {
        public string Source => "pc";
        public DateTime UtcNow => DateTime.UtcNow;
    }
}
