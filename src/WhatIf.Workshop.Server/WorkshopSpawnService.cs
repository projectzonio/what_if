using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WhatIf.Workshop.Server;

[Serializable]
public sealed class WorkshopSpawnRecord
{
    public string unitId = "";
    public string spawnId = "";
    public string definitionId = "";
    public string sessionId = "default";
    public string generation = "";
    public string simInstanceId = "";
    public string chipId = "";
    public string baseTopic = "";
    public long revision = 1;
    public string placementState = "placed";
    public string heldBy = "";
    public string openingId = "";
    public string mountId = "";
    public string parentSpawnId = "";
    public string parentUnitId = "";
    public ZonioUnitPlacement lastPlacedPlacement = new();
    public string updatedUtc = "";
}

[Serializable]
public sealed class WorkshopSpawnPersistenceState
{
    public string protocol = WorkshopProtocol.Version;
    public string updatedUtc = "";
    public WorkshopSpawnRecord[] records = Array.Empty<WorkshopSpawnRecord>();
}

/// <summary>
/// Manages persistent spawn/occurrence identity (<c>spawnId</c>), type (<c>definitionId</c>),
/// logical unit (<c>unitId</c>), generation binding, monotonic revisions, hold/placement state,
/// and deterministic migration of legacy persisted units (WI-084).
/// </summary>
public sealed class WorkshopSpawnService
{
    public const string SpawnStateFileName = "zonio-spawn-state.v0.json";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly object _gate = new();
    private readonly string _stateFilePath;
    private readonly Dictionary<string, WorkshopSpawnRecord> _recordsByUnitId = new(StringComparer.Ordinal);
    private string _updatedUtc = "";

    public string StateFilePath => _stateFilePath;

    public WorkshopSpawnService(string stateDir)
    {
        if (string.IsNullOrWhiteSpace(stateDir))
        {
            throw new ArgumentException("State directory path must not be empty.", nameof(stateDir));
        }

        _stateFilePath = Path.Combine(Path.GetFullPath(stateDir), SpawnStateFileName);
        LoadIfPresent();
    }

    /// <summary>
    /// Deterministic <c>spawnId</c> for migrating legacy units that lack an occurrence ID.
    /// Repeated migration of the same stored slot/unit always produces the same <c>spawnId</c>.
    /// </summary>
    public static string ComputeDeterministicLegacySpawnId(ZonioUnitDescriptor unit)
    {
        string buildingId = unit.placement?.buildingId ?? "";
        int floorIndex = unit.placement?.floorIndex ?? 0;
        string slotId = unit.placement?.slotId ?? "";
        string seed = $"{unit.unitId}|{unit.family}|{buildingId}|{floorIndex}|{slotId}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(seed));
        return "spn_m_" + Convert.ToHexString(hash).ToLowerInvariant()[..12];
    }

    public static string NewSpawnId() => "spn_" + Guid.NewGuid().ToString("N")[..12];

    public void EnsureMigratedOrRegistered(ZonioUnitDescriptor unit, string currentRunId, string utc)
    {
        if (unit == null || string.IsNullOrWhiteSpace(unit.unitId))
        {
            return;
        }

        lock (_gate)
        {
            if (!_recordsByUnitId.TryGetValue(unit.unitId, out WorkshopSpawnRecord? rec))
            {
                string defId = !string.IsNullOrWhiteSpace(unit.definitionId) ? unit.definitionId : (unit.family ?? "");
                string spawnId = !string.IsNullOrWhiteSpace(unit.spawnId) ? unit.spawnId : ComputeDeterministicLegacySpawnId(unit);
                string placementState = !string.IsNullOrWhiteSpace(unit.placementState)
                    ? unit.placementState
                    : (string.IsNullOrWhiteSpace(unit.placement?.slotId) ? "held" : "placed");
                rec = new WorkshopSpawnRecord
                {
                    unitId = unit.unitId,
                    spawnId = spawnId,
                    definitionId = defId,
                    sessionId = "default",
                    generation = !string.IsNullOrWhiteSpace(unit.generation) ? unit.generation : (currentRunId ?? ""),
                    simInstanceId = unit.simInstanceId ?? "",
                    chipId = unit.chipId ?? "",
                    baseTopic = unit.baseTopic ?? "",
                    revision = unit.revision > 0 ? unit.revision : 1,
                    placementState = placementState,
                    heldBy = unit.heldBy ?? "",
                    openingId = unit.openingId ?? unit.placement?.openingId ?? "",
                    mountId = unit.mountId ?? unit.placement?.mountId ?? "",
                    parentSpawnId = unit.parentSpawnId ?? unit.placement?.parentSpawnId ?? "",
                    parentUnitId = unit.parentUnitId ?? unit.placement?.parentUnitId ?? "",
                    lastPlacedPlacement = ClonePlacement(unit.placement),
                    updatedUtc = utc
                };
                _recordsByUnitId[unit.unitId] = rec;
                _updatedUtc = utc;
                PersistLocked();
            }
            else
            {
                bool changed = false;
                if (!string.IsNullOrWhiteSpace(unit.simInstanceId) && !string.Equals(rec.simInstanceId, unit.simInstanceId, StringComparison.Ordinal))
                {
                    rec.simInstanceId = unit.simInstanceId;
                    changed = true;
                }
                if (!string.IsNullOrWhiteSpace(unit.baseTopic) && !string.Equals(rec.baseTopic, unit.baseTopic, StringComparison.Ordinal))
                {
                    rec.baseTopic = unit.baseTopic;
                    changed = true;
                }
                if (!string.IsNullOrWhiteSpace(unit.chipId) && !string.Equals(rec.chipId, unit.chipId, StringComparison.Ordinal))
                {
                    rec.chipId = unit.chipId;
                    changed = true;
                }
                if (string.IsNullOrWhiteSpace(rec.generation) && !string.IsNullOrWhiteSpace(currentRunId))
                {
                    rec.generation = currentRunId;
                    changed = true;
                }
                if (changed)
                {
                    rec.updatedUtc = utc;
                    _updatedUtc = utc;
                    PersistLocked();
                }
            }

            ApplyRecordToUnitLocked(rec, unit);
        }
    }

    public void RegisterCreatedUnit(
        string unitId,
        string spawnId,
        string definitionId,
        string generation,
        string simInstanceId,
        string chipId,
        string baseTopic,
        bool held,
        string heldBy,
        ZonioUnitPlacement? placement,
        string utc)
    {
        lock (_gate)
        {
            if (!_recordsByUnitId.TryGetValue(unitId, out WorkshopSpawnRecord? rec))
            {
                rec = new WorkshopSpawnRecord
                {
                    unitId = unitId,
                    spawnId = string.IsNullOrWhiteSpace(spawnId) ? NewSpawnId() : spawnId,
                    definitionId = definitionId ?? "",
                    sessionId = "default",
                    generation = generation ?? "",
                    simInstanceId = simInstanceId ?? "",
                    chipId = chipId ?? "",
                    baseTopic = baseTopic ?? "",
                    revision = 1,
                    placementState = held ? "held" : "placed",
                    heldBy = held ? (string.IsNullOrWhiteSpace(heldBy) ? "player" : heldBy) : "",
                    openingId = held ? "" : (placement?.openingId ?? ""),
                    mountId = held ? "" : (placement?.mountId ?? ""),
                    parentSpawnId = held ? "" : (placement?.parentSpawnId ?? ""),
                    parentUnitId = held ? "" : (placement?.parentUnitId ?? ""),
                    lastPlacedPlacement = held ? new ZonioUnitPlacement() : ClonePlacement(placement),
                    updatedUtc = utc
                };
                _recordsByUnitId[unitId] = rec;
            }
            else
            {
                rec.simInstanceId = string.IsNullOrWhiteSpace(simInstanceId) ? rec.simInstanceId : simInstanceId;
                rec.chipId = string.IsNullOrWhiteSpace(chipId) ? rec.chipId : chipId;
                rec.baseTopic = string.IsNullOrWhiteSpace(baseTopic) ? rec.baseTopic : baseTopic;
                if (!string.IsNullOrWhiteSpace(generation))
                {
                    rec.generation = generation;
                }
                rec.updatedUtc = utc;
            }

            _updatedUtc = utc;
            PersistLocked();
        }
    }

    public bool TryGetRecord(string unitId, out WorkshopSpawnRecord? record)
    {
        lock (_gate)
        {
            if (_recordsByUnitId.TryGetValue(unitId, out WorkshopSpawnRecord? rec))
            {
                record = CloneRecord(rec);
                return true;
            }
            record = null;
            return false;
        }
    }

    public bool HasActiveSpawnId(string spawnId, IEnumerable<ZonioUnitDescriptor> activeUnits)
    {
        if (string.IsNullOrWhiteSpace(spawnId))
        {
            return false;
        }

        lock (_gate)
        {
            foreach (ZonioUnitDescriptor u in activeUnits)
            {
                if (!string.Equals(u.lifecycleState, "removed", StringComparison.Ordinal)
                    && _recordsByUnitId.TryGetValue(u.unitId, out WorkshopSpawnRecord? rec)
                    && string.Equals(rec.spawnId, spawnId, StringComparison.Ordinal))
                {
                    return true;
                }
            }
            return false;
        }
    }

    public bool MutatePlacement(
        ZonioUnitDescriptor unit,
        string operation,
        ZonioUnitPlacement? newPlacement,
        string heldBy,
        string utc,
        out int errorStatus,
        out string errorCode,
        out string errorMessage)
    {
        lock (_gate)
        {
            if (!_recordsByUnitId.TryGetValue(unit.unitId, out WorkshopSpawnRecord? rec))
            {
                errorStatus = 404;
                errorCode = "unit-not-found";
                errorMessage = $"Spawn record for unit '{unit.unitId}' was not found.";
                return false;
            }

            string effectiveHeldBy = string.IsNullOrWhiteSpace(heldBy) ? "player" : heldBy.Trim();

            switch (operation)
            {
                case "grab":
                    if (string.Equals(rec.placementState, "held", StringComparison.Ordinal))
                    {
                        if (!string.Equals(rec.heldBy, effectiveHeldBy, StringComparison.Ordinal))
                        {
                            errorStatus = 409;
                            errorCode = "unit-already-held";
                            errorMessage = $"Unit '{unit.unitId}' is already held by '{rec.heldBy}'.";
                            return false;
                        }
                        ApplyRecordToUnitLocked(rec, unit);
                        errorStatus = 200;
                        errorCode = "";
                        errorMessage = "";
                        return true;
                    }

                    if (!string.IsNullOrWhiteSpace(unit.placement?.slotId) || !string.IsNullOrWhiteSpace(unit.placement?.mountId))
                    {
                        rec.lastPlacedPlacement = ClonePlacement(unit.placement);
                    }
                    rec.placementState = "held";
                    rec.heldBy = effectiveHeldBy;
                    rec.openingId = "";
                    rec.mountId = "";
                    rec.parentSpawnId = "";
                    rec.parentUnitId = "";
                    rec.revision++;
                    rec.updatedUtc = utc;
                    unit.placement = new ZonioUnitPlacement
                    {
                        buildingId = unit.placement?.buildingId ?? "",
                        floorIndex = unit.placement?.floorIndex ?? 0,
                        slotId = "",
                        targetKind = unit.placement?.targetKind ?? "slot",
                        openingId = "",
                        mountId = "",
                        parentSpawnId = "",
                        parentUnitId = "",
                        x = unit.placement?.x ?? 0,
                        y = unit.placement?.y ?? 0,
                        z = unit.placement?.z ?? 0,
                        yawDeg = unit.placement?.yawDeg ?? 0
                    };
                    break;

                case "place":
                case "move":
                    if (newPlacement == null || (string.IsNullOrWhiteSpace(newPlacement.slotId) && string.IsNullOrWhiteSpace(newPlacement.mountId)))
                    {
                        errorStatus = 422;
                        errorCode = "missing-slot";
                        errorMessage = $"Operation '{operation}' requires placement.slotId or placement.mountId.";
                        return false;
                    }
                    rec.placementState = "placed";
                    rec.heldBy = "";
                    rec.openingId = newPlacement.openingId ?? "";
                    rec.mountId = newPlacement.mountId ?? "";
                    rec.parentSpawnId = newPlacement.parentSpawnId ?? "";
                    rec.parentUnitId = newPlacement.parentUnitId ?? "";
                    rec.lastPlacedPlacement = ClonePlacement(newPlacement);
                    rec.revision++;
                    rec.updatedUtc = utc;
                    unit.placement = ClonePlacement(newPlacement);
                    break;

                case "release-hold":
                    if (!string.Equals(rec.placementState, "held", StringComparison.Ordinal))
                    {
                        ApplyRecordToUnitLocked(rec, unit);
                        errorStatus = 200;
                        errorCode = "";
                        errorMessage = "";
                        return true;
                    }

                    ZonioUnitPlacement? restore = (newPlacement != null && (!string.IsNullOrWhiteSpace(newPlacement.slotId) || !string.IsNullOrWhiteSpace(newPlacement.mountId)))
                        ? newPlacement
                        : ((!string.IsNullOrWhiteSpace(rec.lastPlacedPlacement?.slotId) || !string.IsNullOrWhiteSpace(rec.lastPlacedPlacement?.mountId)) ? rec.lastPlacedPlacement : null);
                    if (restore == null)
                    {
                        errorStatus = 422;
                        errorCode = "missing-slot";
                        errorMessage = $"Unit '{unit.unitId}' has no previous slot or mount to restore on release-hold.";
                        return false;
                    }

                    rec.placementState = "placed";
                    rec.heldBy = "";
                    rec.openingId = restore.openingId ?? "";
                    rec.mountId = restore.mountId ?? "";
                    rec.parentSpawnId = restore.parentSpawnId ?? "";
                    rec.parentUnitId = restore.parentUnitId ?? "";
                    rec.lastPlacedPlacement = ClonePlacement(restore);
                    rec.revision++;
                    rec.updatedUtc = utc;
                    unit.placement = ClonePlacement(restore);
                    break;

                default:
                    errorStatus = 422;
                    errorCode = "unsupported-placement-operation";
                    errorMessage = $"Unsupported placement operation '{operation}'.";
                    return false;
            }

            _updatedUtc = utc;
            PersistLocked();
            ApplyRecordToUnitLocked(rec, unit);
            errorStatus = 200;
            errorCode = "";
            errorMessage = "";
            return true;
        }
    }

    public void Hydrate(ZonioUnitDescriptor unit)
    {
        if (unit == null || string.IsNullOrWhiteSpace(unit.unitId))
        {
            return;
        }

        lock (_gate)
        {
            if (_recordsByUnitId.TryGetValue(unit.unitId, out WorkshopSpawnRecord? rec))
            {
                ApplyRecordToUnitLocked(rec, unit);
            }
        }
    }

    private static void ApplyRecordToUnitLocked(WorkshopSpawnRecord rec, ZonioUnitDescriptor unit)
    {
        unit.spawnId = rec.spawnId;
        unit.definitionId = rec.definitionId;
        unit.sessionId = string.IsNullOrWhiteSpace(rec.sessionId) ? "default" : rec.sessionId;
        unit.generation = rec.generation;
        if (!string.IsNullOrWhiteSpace(rec.chipId))
        {
            unit.chipId = rec.chipId;
        }
        unit.revision = rec.revision;
        unit.placementState = rec.placementState;
        unit.heldBy = rec.heldBy;
        unit.openingId = rec.openingId ?? "";
        unit.mountId = rec.mountId ?? "";
        unit.parentSpawnId = rec.parentSpawnId ?? "";
        unit.parentUnitId = rec.parentUnitId ?? "";
        if (string.Equals(rec.placementState, "held", StringComparison.Ordinal) && unit.placement != null)
        {
            unit.placement.slotId = "";
            unit.placement.openingId = "";
            unit.placement.mountId = "";
            unit.placement.parentSpawnId = "";
            unit.placement.parentUnitId = "";
        }
    }

    private void LoadIfPresent()
    {
        if (!File.Exists(_stateFilePath))
        {
            return;
        }

        try
        {
            string json = File.ReadAllText(_stateFilePath, Utf8NoBom);
            WorkshopSpawnPersistenceState? loaded = JsonSerializer.Deserialize<WorkshopSpawnPersistenceState>(json, WorkshopProtocol.JsonOptions);
            if (loaded?.records != null)
            {
                for (int i = 0; i < loaded.records.Length; i++)
                {
                    WorkshopSpawnRecord rec = loaded.records[i];
                    if (!string.IsNullOrWhiteSpace(rec.unitId))
                    {
                        _recordsByUnitId[rec.unitId] = CloneRecord(rec);
                    }
                }
                _updatedUtc = loaded.updatedUtc ?? "";
            }
        }
        catch
        {
        }
    }

    private void PersistLocked()
    {
        string? dir = Path.GetDirectoryName(_stateFilePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var keys = new List<string>(_recordsByUnitId.Keys);
        keys.Sort(StringComparer.Ordinal);
        var items = new WorkshopSpawnRecord[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            items[i] = CloneRecord(_recordsByUnitId[keys[i]]);
        }

        var state = new WorkshopSpawnPersistenceState
        {
            protocol = WorkshopProtocol.Version,
            updatedUtc = _updatedUtc,
            records = items
        };

        string json = JsonSerializer.Serialize(state, WorkshopProtocol.JsonOptions);
        string tmp = _stateFilePath + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        File.WriteAllText(tmp, json, Utf8NoBom);
        File.Move(tmp, _stateFilePath, overwrite: true);
    }

    private static WorkshopSpawnRecord CloneRecord(WorkshopSpawnRecord r) => new()
    {
        unitId = r.unitId ?? "",
        spawnId = r.spawnId ?? "",
        definitionId = r.definitionId ?? "",
        sessionId = string.IsNullOrWhiteSpace(r.sessionId) ? "default" : r.sessionId,
        generation = r.generation ?? "",
        simInstanceId = r.simInstanceId ?? "",
        chipId = r.chipId ?? "",
        baseTopic = r.baseTopic ?? "",
        revision = r.revision > 0 ? r.revision : 1,
        placementState = string.IsNullOrWhiteSpace(r.placementState) ? "placed" : r.placementState,
        heldBy = r.heldBy ?? "",
        openingId = r.openingId ?? "",
        mountId = r.mountId ?? "",
        parentSpawnId = r.parentSpawnId ?? "",
        parentUnitId = r.parentUnitId ?? "",
        lastPlacedPlacement = ClonePlacement(r.lastPlacedPlacement),
        updatedUtc = r.updatedUtc ?? ""
    };

    private static ZonioUnitPlacement ClonePlacement(ZonioUnitPlacement? p) => p == null
        ? new ZonioUnitPlacement()
        : new ZonioUnitPlacement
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
}
