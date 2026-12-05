using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WhatIf.Workshop.Server;

[Serializable]
public sealed class ZonioUnitsPersistenceState
{
    public string protocol = WorkshopProtocol.Version;
    public string updatedUtc = "";
    public ZonioUnitDescriptor[] units = Array.Empty<ZonioUnitDescriptor>();
    public ZonioUnitLinkDef[] links = Array.Empty<ZonioUnitLinkDef>();
}

[Serializable]
public sealed class ZonioAssemblyRequestRecord
{
    public string requestHash = "";
    public string operation = "";
    public string unitId = "";
    public string simInstanceId = "";
    public string family = "";
    public bool pendingRecovery;
    public ZonioUnitPlacement placement = new();
    public ZonioAssemblyRequestResponse response = new();
}

[Serializable]
public sealed class ZonioRequestsPersistenceState
{
    public string protocol = WorkshopProtocol.Version;
    public string updatedUtc = "";
    public ZonioAssemblyRequestRecord[] records = Array.Empty<ZonioAssemblyRequestRecord>();
}

public sealed class ZonioRequestStore
{
    public const string UnitsFileName = "zonio-units.v0.json";
    public const string RequestsFileName = "zonio-assembly-requests.v0.json";
    public const int MaxRequestRecords = 1000; // navrh, nezmereno (contract §7 / ADR-017)

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly object _gate = new();
    private readonly string _stateDir;
    private readonly string _unitsFilePath;
    private readonly string _requestsFilePath;

    private readonly Dictionary<string, ZonioUnitDescriptor> _units = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ZonioUnitLinkDef> _links = new(StringComparer.Ordinal);
    private readonly List<ZonioAssemblyRequestRecord> _requests = new();
    private readonly Dictionary<string, ZonioAssemblyRequestRecord> _requestsById = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ZonioAssemblyRequestRecord> _requestsByIdempotencyKey = new(StringComparer.Ordinal);
    private string _unitsUpdatedUtc = "";
    private string _requestsUpdatedUtc = "";

    public string UnitsFilePath => _unitsFilePath;
    public string RequestsFilePath => _requestsFilePath;

    public ZonioRequestStore(string stateDir)
    {
        if (string.IsNullOrWhiteSpace(stateDir))
        {
            throw new ArgumentException("State directory path must not be empty.", nameof(stateDir));
        }

        _stateDir = Path.GetFullPath(stateDir);
        _unitsFilePath = Path.Combine(_stateDir, UnitsFileName);
        _requestsFilePath = Path.Combine(_stateDir, RequestsFileName);
        LoadIfPresent();
    }

    public static string ComputeCanonicalSha256(string rawJson)
    {
        using JsonDocument doc = JsonDocument.Parse(rawJson);
        using var ms = new MemoryStream();
        using (var writer = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = false }))
        {
            WriteCanonicalElement(writer, doc.RootElement);
        }

        byte[] hash = SHA256.HashData(ms.ToArray());
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public ZonioAssemblyRequestResponse? GetRequestById(string requestId)
    {
        if (string.IsNullOrWhiteSpace(requestId))
        {
            return null;
        }

        lock (_gate)
        {
            return _requestsById.TryGetValue(requestId, out ZonioAssemblyRequestRecord? rec)
                ? CloneResponse(rec.response)
                : null;
        }
    }

    public bool TryGetByIdempotencyKey(
        string idempotencyKey,
        string requestHash,
        out ZonioAssemblyRequestResponse? existingResponse,
        out bool hashMismatch)
    {
        lock (_gate)
        {
            if (!_requestsByIdempotencyKey.TryGetValue(idempotencyKey, out ZonioAssemblyRequestRecord? rec))
            {
                existingResponse = null;
                hashMismatch = false;
                return false;
            }

            if (!string.Equals(rec.requestHash, requestHash, StringComparison.Ordinal))
            {
                existingResponse = null;
                hashMismatch = true;
                return true;
            }

            existingResponse = CloneResponse(rec.response);
            hashMismatch = false;
            return true;
        }
    }

    public ZonioAssemblyRequestResponse CreateAcceptedRequest(
        string requestHash,
        string operation,
        string unitId,
        string runId,
        string idempotencyKey,
        string family,
        ZonioUnitPlacement? placement,
        string utc)
    {
        lock (_gate)
        {
            string reqId = "req_" + Guid.NewGuid().ToString("N")[..16];
            var response = new ZonioAssemblyRequestResponse
            {
                protocol = WorkshopProtocol.Version,
                requestId = reqId,
                idempotencyKey = idempotencyKey,
                runId = runId ?? "",
                operation = operation,
                status = "accepted",
                unitId = unitId ?? "",
                simInstanceId = "",
                errorCode = "",
                message = "",
                createdUtc = utc,
                updatedUtc = utc
            };

            var record = new ZonioAssemblyRequestRecord
            {
                requestHash = requestHash,
                operation = operation,
                unitId = unitId ?? "",
                simInstanceId = "",
                family = family ?? "",
                pendingRecovery = false,
                placement = placement != null ? ClonePlacement(placement) : new ZonioUnitPlacement(),
                response = response
            };

            _requests.Add(record);
            _requestsById[reqId] = record;
            _requestsByIdempotencyKey[idempotencyKey] = record;
            EnforceRetentionLocked();
            _requestsUpdatedUtc = utc;
            PersistRequestsLocked();
            return CloneResponse(response);
        }
    }

    public ZonioAssemblyRequestResponse? UpdateRequest(
        string requestId,
        Action<ZonioAssemblyRequestRecord> mutate,
        string utc)
    {
        lock (_gate)
        {
            if (!_requestsById.TryGetValue(requestId, out ZonioAssemblyRequestRecord? rec))
            {
                return null;
            }

            mutate(rec);
            rec.response.updatedUtc = utc;
            _requestsUpdatedUtc = utc;
            PersistRequestsLocked();
            return CloneResponse(rec.response);
        }
    }

    public List<ZonioAssemblyRequestRecord> GetPendingRecoveryRecords()
    {
        lock (_gate)
        {
            var list = new List<ZonioAssemblyRequestRecord>();
            for (int i = 0; i < _requests.Count; i++)
            {
                ZonioAssemblyRequestRecord rec = _requests[i];
                if (rec.pendingRecovery
                    && (string.Equals(rec.response.status, "accepted", StringComparison.Ordinal)
                        || string.Equals(rec.response.status, "pending", StringComparison.Ordinal)))
                {
                    list.Add(CloneRecord(rec));
                }
            }
            return list;
        }
    }

    public List<ZonioUnitDescriptor> GetPersistedUnits()
    {
        lock (_gate)
        {
            var list = new List<ZonioUnitDescriptor>(_units.Count);
            foreach (ZonioUnitDescriptor u in _units.Values)
            {
                list.Add(CloneUnit(u));
            }
            return list;
        }
    }

    public List<ZonioUnitLinkDef> GetPersistedLinks()
    {
        lock (_gate)
        {
            var list = new List<ZonioUnitLinkDef>(_links.Count);
            foreach (ZonioUnitLinkDef l in _links.Values)
            {
                list.Add(CloneLink(l));
            }
            return list;
        }
    }

    public ZonioUnitDescriptor? TryGetUnit(string unitId)
    {
        if (string.IsNullOrWhiteSpace(unitId))
        {
            return null;
        }

        lock (_gate)
        {
            return _units.TryGetValue(unitId, out ZonioUnitDescriptor? u) ? CloneUnit(u) : null;
        }
    }

    public bool HasActiveSlotCollision(string buildingId, int floorIndex, string slotId, string? excludeUnitId = null)
    {
        lock (_gate)
        {
            foreach (ZonioUnitDescriptor u in _units.Values)
            {
                if (string.Equals(u.lifecycleState, "removed", StringComparison.Ordinal))
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(excludeUnitId) && string.Equals(u.unitId, excludeUnitId, StringComparison.Ordinal))
                {
                    continue;
                }
                if (string.Equals(u.placement.buildingId, buildingId, StringComparison.Ordinal)
                    && u.placement.floorIndex == floorIndex
                    && string.Equals(u.placement.slotId, slotId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            for (int i = 0; i < _requests.Count; i++)
            {
                ZonioAssemblyRequestRecord r = _requests[i];
                if (!string.Equals(r.operation, "create-unit", StringComparison.Ordinal))
                {
                    continue;
                }
                if (!string.Equals(r.response.status, "accepted", StringComparison.Ordinal)
                    && !string.Equals(r.response.status, "pending", StringComparison.Ordinal))
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(excludeUnitId) && string.Equals(r.unitId, excludeUnitId, StringComparison.Ordinal))
                {
                    continue;
                }
                if (string.Equals(r.placement.buildingId, buildingId, StringComparison.Ordinal)
                    && r.placement.floorIndex == floorIndex
                    && string.Equals(r.placement.slotId, slotId, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }

    public void UpsertUnit(ZonioUnitDescriptor unit, string utc)
    {
        lock (_gate)
        {
            _units[unit.unitId] = CloneUnit(unit);
            _unitsUpdatedUtc = utc;
            PersistUnitsLocked();
        }
    }

    public void SaveUnitsAndLinks(IEnumerable<ZonioUnitDescriptor> units, IEnumerable<ZonioUnitLinkDef> links, string utc)
    {
        lock (_gate)
        {
            _units.Clear();
            foreach (ZonioUnitDescriptor u in units)
            {
                if (!string.IsNullOrWhiteSpace(u.unitId))
                {
                    _units[u.unitId] = CloneUnit(u);
                }
            }

            _links.Clear();
            foreach (ZonioUnitLinkDef l in links)
            {
                if (!string.IsNullOrWhiteSpace(l.linkId))
                {
                    _links[l.linkId] = CloneLink(l);
                }
            }

            _unitsUpdatedUtc = utc;
            PersistUnitsLocked();
        }
    }

    private void LoadIfPresent()
    {
        if (File.Exists(_unitsFilePath))
        {
            string json = File.ReadAllText(_unitsFilePath, Utf8NoBom);
            ZonioUnitsPersistenceState? loaded = JsonSerializer.Deserialize<ZonioUnitsPersistenceState>(json, WorkshopProtocol.JsonOptions);
            if (loaded != null)
            {
                _unitsUpdatedUtc = loaded.updatedUtc ?? "";
                if (loaded.units != null)
                {
                    foreach (ZonioUnitDescriptor u in loaded.units)
                    {
                        if (u != null && !string.IsNullOrWhiteSpace(u.unitId))
                        {
                            _units[u.unitId] = CloneUnit(u);
                        }
                    }
                }
                if (loaded.links != null)
                {
                    foreach (ZonioUnitLinkDef l in loaded.links)
                    {
                        if (l != null && !string.IsNullOrWhiteSpace(l.linkId))
                        {
                            _links[l.linkId] = CloneLink(l);
                        }
                    }
                }
            }
        }

        if (File.Exists(_requestsFilePath))
        {
            string json = File.ReadAllText(_requestsFilePath, Utf8NoBom);
            ZonioRequestsPersistenceState? loaded = JsonSerializer.Deserialize<ZonioRequestsPersistenceState>(json, WorkshopProtocol.JsonOptions);
            if (loaded != null)
            {
                _requestsUpdatedUtc = loaded.updatedUtc ?? "";
                if (loaded.records != null)
                {
                    foreach (ZonioAssemblyRequestRecord r in loaded.records)
                    {
                        if (r?.response == null || string.IsNullOrWhiteSpace(r.response.requestId))
                        {
                            continue;
                        }

                        ZonioAssemblyRequestRecord cloned = CloneRecord(r);
                        if (string.Equals(cloned.response.status, "accepted", StringComparison.Ordinal)
                            || string.Equals(cloned.response.status, "pending", StringComparison.Ordinal))
                        {
                            cloned.pendingRecovery = true;
                        }

                        _requests.Add(cloned);
                        _requestsById[cloned.response.requestId] = cloned;
                        if (!string.IsNullOrWhiteSpace(cloned.response.idempotencyKey))
                        {
                            _requestsByIdempotencyKey[cloned.response.idempotencyKey] = cloned;
                        }
                    }
                }
            }
        }
    }

    private void EnforceRetentionLocked()
    {
        while (_requests.Count > MaxRequestRecords)
        {
            int removeIdx = -1;
            for (int i = 0; i < _requests.Count; i++)
            {
                string st = _requests[i].response.status;
                if (string.Equals(st, "confirmed", StringComparison.Ordinal)
                    || string.Equals(st, "rejected", StringComparison.Ordinal))
                {
                    removeIdx = i;
                    break;
                }
            }
            if (removeIdx < 0)
            {
                removeIdx = 0;
            }

            ZonioAssemblyRequestRecord removed = _requests[removeIdx];
            _requests.RemoveAt(removeIdx);
            _requestsById.Remove(removed.response.requestId);
            if (!string.IsNullOrWhiteSpace(removed.response.idempotencyKey)
                && _requestsByIdempotencyKey.TryGetValue(removed.response.idempotencyKey, out ZonioAssemblyRequestRecord? mapped)
                && ReferenceEquals(mapped, removed))
            {
                _requestsByIdempotencyKey.Remove(removed.response.idempotencyKey);
            }
        }
    }

    private void PersistUnitsLocked()
    {
        var keys = new List<string>(_units.Keys);
        keys.Sort(StringComparer.Ordinal);
        var unitItems = new ZonioUnitDescriptor[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            unitItems[i] = CloneUnit(_units[keys[i]]);
        }

        var linkKeys = new List<string>(_links.Keys);
        linkKeys.Sort(StringComparer.Ordinal);
        var linkItems = new ZonioUnitLinkDef[linkKeys.Count];
        for (int i = 0; i < linkKeys.Count; i++)
        {
            linkItems[i] = CloneLink(_links[linkKeys[i]]);
        }

        var payload = new ZonioUnitsPersistenceState
        {
            protocol = WorkshopProtocol.Version,
            updatedUtc = _unitsUpdatedUtc,
            units = unitItems,
            links = linkItems
        };

        AtomicWriteJson(_unitsFilePath, payload);
    }

    private void PersistRequestsLocked()
    {
        var items = new ZonioAssemblyRequestRecord[_requests.Count];
        for (int i = 0; i < _requests.Count; i++)
        {
            items[i] = CloneRecord(_requests[i]);
        }

        var payload = new ZonioRequestsPersistenceState
        {
            protocol = WorkshopProtocol.Version,
            updatedUtc = _requestsUpdatedUtc,
            records = items
        };

        AtomicWriteJson(_requestsFilePath, payload);
    }

    private void AtomicWriteJson<T>(string targetPath, T payload)
    {
        Directory.CreateDirectory(_stateDir);
        string json = JsonSerializer.Serialize(payload, WorkshopProtocol.IndentedJsonOptions) + "\n";
        byte[] bytes = Utf8NoBom.GetBytes(json);

        string tmpPath = targetPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var fs = new FileStream(tmpPath, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }

            File.Move(tmpPath, targetPath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmpPath))
            {
                try
                {
                    File.Delete(tmpPath);
                }
                catch
                {
                }
            }
        }
    }

    private static void WriteCanonicalElement(Utf8JsonWriter writer, JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                var props = new List<JsonProperty>();
                foreach (JsonProperty p in element.EnumerateObject())
                {
                    props.Add(p);
                }
                props.Sort((a, b) => string.CompareOrdinal(a.Name, b.Name));
                for (int i = 0; i < props.Count; i++)
                {
                    writer.WritePropertyName(props[i].Name);
                    WriteCanonicalElement(writer, props[i].Value);
                }
                writer.WriteEndObject();
                break;
            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (JsonElement item in element.EnumerateArray())
                {
                    WriteCanonicalElement(writer, item);
                }
                writer.WriteEndArray();
                break;
            default:
                element.WriteTo(writer);
                break;
        }
    }

    internal static ZonioUnitPlacement ClonePlacement(ZonioUnitPlacement p) => new()
    {
        buildingId = p.buildingId ?? "",
        floorIndex = p.floorIndex,
        slotId = p.slotId ?? "",
        targetKind = string.IsNullOrWhiteSpace(p.targetKind) ? "slot" : p.targetKind,
        openingId = p.openingId ?? "",
        mountId = p.mountId ?? "",
        parentSpawnId = p.parentSpawnId ?? "",
        parentUnitId = p.parentUnitId ?? "",
        x = p.x,
        y = p.y,
        z = p.z,
        yawDeg = p.yawDeg
    };

    internal static ZonioUnitDescriptor CloneUnit(ZonioUnitDescriptor u) => new()
    {
        unitId = u.unitId ?? "",
        definitionId = u.definitionId ?? "",
        spawnId = u.spawnId ?? "",
        simInstanceId = u.simInstanceId ?? "",
        sessionId = string.IsNullOrWhiteSpace(u.sessionId) ? "default" : u.sessionId,
        generation = u.generation ?? "",
        chipId = u.chipId ?? "",
        revision = u.revision > 0 ? u.revision : 1,
        placementState = string.IsNullOrWhiteSpace(u.placementState) ? "placed" : u.placementState,
        heldBy = u.heldBy ?? "",
        family = u.family ?? "",
        displayLabel = u.displayLabel ?? "",
        provisionMode = u.provisionMode ?? "seeded",
        lifecycleState = u.lifecycleState ?? "mount_accepted",
        readinessReason = u.readinessReason ?? "",
        lastMqttUtc = u.lastMqttUtc ?? "",
        baseTopic = u.baseTopic ?? "",
        mac = u.mac ?? "",
        gatePort = u.gatePort,
        apCtrlPort = u.apCtrlPort,
        homeUnitId = u.homeUnitId ?? "",
        schemaError = u.schemaError ?? "",
        origin = u.origin ?? "sim",
        idempotencyKey = u.idempotencyKey ?? "",
        openingId = u.openingId ?? "",
        mountId = u.mountId ?? "",
        parentSpawnId = u.parentSpawnId ?? "",
        parentUnitId = u.parentUnitId ?? "",
        placement = ClonePlacement(u.placement ?? new ZonioUnitPlacement()),
        updatedUtc = u.updatedUtc ?? "",
        values = ZonioTelemetry.CloneMetrics(u.values),
        actuators = ZonioTelemetry.CloneActuators(u.actuators),
        telemetryQuality = string.IsNullOrEmpty(u.telemetryQuality) ? ZonioTelemetryQuality.Stale : u.telemetryQuality,
        lastTelemetryUtc = u.lastTelemetryUtc ?? ""
    };

    internal static ZonioUnitLinkDef CloneLink(ZonioUnitLinkDef l) => new()
    {
        linkId = l.linkId ?? "",
        kind = l.kind ?? "",
        sourceUnitId = l.sourceUnitId ?? "",
        targetUnitId = l.targetUnitId ?? "",
        trigger = l.trigger ?? "",
        targetSuffix = l.targetSuffix ?? "",
        configKey = l.configKey ?? "",
        state = l.state ?? "",
        reason = l.reason ?? "",
        matchPlain = l.matchPlain ?? "",
        outputPlain = l.outputPlain ?? ""
    };

    internal static ZonioAssemblyRequestResponse CloneResponse(ZonioAssemblyRequestResponse r) => new()
    {
        protocol = r.protocol ?? WorkshopProtocol.Version,
        requestId = r.requestId ?? "",
        idempotencyKey = r.idempotencyKey ?? "",
        runId = r.runId ?? "",
        operation = r.operation ?? "",
        status = r.status ?? "",
        unitId = r.unitId ?? "",
        spawnId = r.spawnId ?? "",
        definitionId = r.definitionId ?? "",
        sessionId = string.IsNullOrWhiteSpace(r.sessionId) ? "default" : r.sessionId,
        generation = r.generation ?? "",
        revision = r.revision,
        simInstanceId = r.simInstanceId ?? "",
        openingId = r.openingId ?? "",
        mountId = r.mountId ?? "",
        parentSpawnId = r.parentSpawnId ?? "",
        parentUnitId = r.parentUnitId ?? "",
        errorCode = r.errorCode ?? "",
        message = r.message ?? "",
        createdUtc = r.createdUtc ?? "",
        updatedUtc = r.updatedUtc ?? ""
    };

    private static ZonioAssemblyRequestRecord CloneRecord(ZonioAssemblyRequestRecord r) => new()
    {
        requestHash = r.requestHash ?? "",
        operation = r.operation ?? "",
        unitId = r.unitId ?? "",
        simInstanceId = r.simInstanceId ?? "",
        family = r.family ?? "",
        pendingRecovery = r.pendingRecovery,
        placement = ClonePlacement(r.placement ?? new ZonioUnitPlacement()),
        response = CloneResponse(r.response ?? new ZonioAssemblyRequestResponse())
    };
}
