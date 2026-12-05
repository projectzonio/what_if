using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WhatIf.Workshop.Server;

[Serializable]
public sealed class WorkshopFixturePersistenceState
{
    public string protocol = WorkshopProtocol.Version;
    public string updatedUtc = "";
    public WorkshopFixtureDescriptor[] fixtures = Array.Empty<WorkshopFixtureDescriptor>();
}

/// <summary>
/// Authoritative registry and persistence for WI-087 semantic facade openings,
/// spawnable fixtures (windows, luminaires, wall touch anchors), mounting anchors,
/// terminal definitions, dependency checks (<c>has-dependents</c>), and collision rules.
/// </summary>
public sealed class WorkshopMountService
{
    public const string FixturesStateFileName = "zonio-fixtures.v0.json";
    public const double LuminaireCollisionRadiusM = 1.2;   // návrh, nezměřeno
    public const double WallAnchorCollisionRadiusM = 0.6;  // návrh, nezměřeno

    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly object _gate = new();
    private readonly string _stateFilePath;
    private readonly IReadOnlyDictionary<string, BuildingDef> _buildings;
    private readonly IClock _clock;
    private readonly Dictionary<string, WorkshopFixtureDescriptor> _fixturesBySpawnId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Hash, WorkshopFixtureResponse Response)> _idempotency = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<WorkshopOpeningDef>> _openingsCache = new(StringComparer.Ordinal);
    private long _catalogRevision = 1;
    private string _updatedUtc = "";

    public WorkshopMountService(
        string stateDir,
        IReadOnlyDictionary<string, BuildingDef> buildings,
        IClock? clock = null)
    {
        if (string.IsNullOrWhiteSpace(stateDir))
        {
            throw new ArgumentException("State directory path must not be empty.", nameof(stateDir));
        }

        _stateFilePath = Path.Combine(Path.GetFullPath(stateDir), FixturesStateFileName);
        _buildings = buildings ?? throw new ArgumentNullException(nameof(buildings));
        _clock = clock ?? new SystemUtcClock();
        LoadIfPresent();
    }

    public string StateFilePath => _stateFilePath;

    public static WorkshopCatalogItemDef[] GetCatalogDefinitions() => new[]
    {
        new WorkshopCatalogItemDef
        {
            definitionId = "window.facade.v0",
            label = "Okno fasádní",
            itemKind = "fixture",
            family = "",
            targetKind = "opening",
            acceptedAnchorKind = "",
            notes = "Osazuje se do sémantického otvoru fasády; vystavuje kotvu window_blind."
        },
        new WorkshopCatalogItemDef
        {
            definitionId = "luminaire.ceiling.v0",
            label = "Svítidlo stropní (s kotvou relé)",
            itemKind = "fixture",
            family = "",
            targetKind = "ceiling",
            acceptedAnchorKind = "",
            notes = "Stropní svítidlo se svorkami L_IN/L_SW/N/PE a kotvou luminaire_relay."
        },
        new WorkshopCatalogItemDef
        {
            definitionId = "touch_anchor.wall.v0",
            label = "Nástěnná kotva dotykové jednotky",
            itemKind = "fixture",
            family = "",
            targetKind = "wall",
            acceptedAnchorKind = "",
            notes = "Procedurální placeholder nástěnné kotvy wall_touch pro navazující dotykovou jednotku."
        },
        new WorkshopCatalogItemDef
        {
            definitionId = "blind",
            label = "Žaluzie s jednotkou blind",
            itemKind = "unit",
            family = "blind",
            targetKind = "anchor",
            acceptedAnchorKind = "window_blind",
            notes = "Montáž na kotvu okna (window_blind); poloha 0-100 % dle potvrzené telemetrie."
        },
        new WorkshopCatalogItemDef
        {
            definitionId = "light",
            label = "Relé světla (ESP8266 light)",
            itemKind = "unit",
            family = "light",
            targetKind = "anchor",
            acceptedAnchorKind = "luminaire_relay",
            notes = "Montáž do kotvy svítidla (luminaire_relay) nebo do slotu na podlaze."
        }
    };

    public static bool TryResolveCatalogKind(string? definitionKey, out string canonicalDefinitionId, out string fixtureKind)
    {
        canonicalDefinitionId = "";
        fixtureKind = "";
        if (string.IsNullOrWhiteSpace(definitionKey))
        {
            return false;
        }

        string k = definitionKey.Trim().ToLowerInvariant();
        switch (k)
        {
            case "window":
            case "window.facade.v0":
                canonicalDefinitionId = "window.facade.v0";
                fixtureKind = "window";
                return true;
            case "luminaire":
            case "luminaire.ceiling.v0":
            case "fixture.luminaire.v0":
                canonicalDefinitionId = "luminaire.ceiling.v0";
                fixtureKind = "luminaire";
                return true;
            case "touch_anchor":
            case "touch_anchor.wall.v0":
            case "wall_touch":
                canonicalDefinitionId = "touch_anchor.wall.v0";
                fixtureKind = "touch_anchor";
                return true;
            default:
                return false;
        }
    }

    public WorkshopOpeningDef[] GetOpeningsForFloor(string buildingId, int floorIndex)
    {
        if (string.IsNullOrWhiteSpace(buildingId) || !_buildings.TryGetValue(buildingId, out BuildingDef? building))
        {
            return Array.Empty<WorkshopOpeningDef>();
        }
        if (building.floors == null || floorIndex < 0 || floorIndex >= building.floors.Length)
        {
            return Array.Empty<WorkshopOpeningDef>();
        }

        string cacheKey = $"{buildingId}#{floorIndex}";
        lock (_gate)
        {
            if (_openingsCache.TryGetValue(cacheKey, out List<WorkshopOpeningDef>? cached))
            {
                return CloneOpenings(cached);
            }

            List<WorkshopOpeningDef> generated = GenerateOpenings(building, building.floors[floorIndex]);
            _openingsCache[cacheKey] = generated;
            return CloneOpenings(generated);
        }
    }

    public bool TryFindOpening(string openingId, out WorkshopOpeningDef? opening)
    {
        opening = null;
        if (string.IsNullOrWhiteSpace(openingId))
        {
            return false;
        }

        foreach (KeyValuePair<string, BuildingDef> kv in _buildings)
        {
            BuildingDef b = kv.Value;
            if (b.floors == null)
            {
                continue;
            }
            for (int f = 0; f < b.floors.Length; f++)
            {
                WorkshopOpeningDef[] list = GetOpeningsForFloor(b.id, f);
                for (int i = 0; i < list.Length; i++)
                {
                    if (string.Equals(list[i].openingId, openingId, StringComparison.Ordinal))
                    {
                        opening = list[i];
                        return true;
                    }
                }
            }
        }
        return false;
    }

    public WorkshopMountsResponse GetMountsResponse(
        string buildingId,
        int floorIndex,
        IReadOnlyList<ZonioUnitDescriptor> activeUnits)
    {
        string effectiveBuilding = string.IsNullOrWhiteSpace(buildingId) ? "building.skyscraper.v0" : buildingId;
        WorkshopOpeningDef[] openings = GetOpeningsForFloor(effectiveBuilding, floorIndex);

        lock (_gate)
        {
            var occupancyByAnchor = BuildAnchorOccupancyMap(activeUnits);
            var fixturesList = new List<WorkshopFixtureDescriptor>();
            var anchorsList = new List<WorkshopAnchorDef>();

            var keys = new List<string>(_fixturesBySpawnId.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
            {
                WorkshopFixtureDescriptor f = _fixturesBySpawnId[keys[i]];
                if (!string.Equals(f.buildingId, effectiveBuilding, StringComparison.Ordinal) || f.floorIndex != floorIndex)
                {
                    continue;
                }
                WorkshopFixtureDescriptor cloned = CloneFixture(f, occupancyByAnchor);
                fixturesList.Add(cloned);
                if (string.Equals(cloned.placementState, "placed", StringComparison.Ordinal))
                {
                    for (int a = 0; a < cloned.anchors.Length; a++)
                    {
                        anchorsList.Add(CloneAnchor(cloned.anchors[a]));
                    }
                }
            }

            var unitMounts = new List<WorkshopUnitMountLink>();
            for (int i = 0; i < activeUnits.Count; i++)
            {
                ZonioUnitDescriptor u = activeUnits[i];
                if (u == null || string.Equals(u.lifecycleState, "removed", StringComparison.Ordinal))
                {
                    continue;
                }
                if (string.IsNullOrWhiteSpace(u.mountId) && string.IsNullOrWhiteSpace(u.openingId) && string.IsNullOrWhiteSpace(u.parentSpawnId))
                {
                    continue;
                }
                unitMounts.Add(new WorkshopUnitMountLink
                {
                    unitId = u.unitId ?? "",
                    spawnId = u.spawnId ?? "",
                    family = u.family ?? "",
                    targetKind = u.placement?.targetKind ?? "slot",
                    openingId = u.openingId ?? "",
                    mountId = u.mountId ?? "",
                    parentSpawnId = u.parentSpawnId ?? "",
                    parentUnitId = u.parentUnitId ?? ""
                });
            }

            return new WorkshopMountsResponse
            {
                protocol = WorkshopProtocol.Version,
                buildingId = effectiveBuilding,
                floorIndex = floorIndex,
                catalogRevision = _catalogRevision,
                catalog = GetCatalogDefinitions(),
                openings = openings,
                fixtures = fixturesList.ToArray(),
                anchors = anchorsList.ToArray(),
                unitMounts = unitMounts.ToArray()
            };
        }
    }

    public (int StatusCode, WorkshopFixtureResponse? Response, ErrorResponse? Error) CreateFixture(
        string rawBody,
        IReadOnlyList<ZonioUnitDescriptor> activeUnits)
    {
        WorkshopCreateFixtureRequest? req;
        string canonicalHash;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawBody) ? "{}" : rawBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Error(400, "invalid-json", "Request body must be a JSON object.");
            }
            canonicalHash = ZonioRequestStore.ComputeCanonicalSha256(rawBody);
            req = JsonSerializer.Deserialize<WorkshopCreateFixtureRequest>(rawBody, WorkshopProtocol.JsonOptions);
        }
        catch (JsonException ex)
        {
            return Error(400, "invalid-json", ex.Message);
        }

        if (req == null || string.IsNullOrWhiteSpace(req.idempotencyKey))
        {
            return Error(400, "invalid-idempotency-key", "idempotencyKey must not be empty.");
        }
        if (!TryResolveCatalogKind(req.definitionId, out string canonicalDefId, out string kind))
        {
            return Error(422, "unknown-definition", $"Unknown fixture definitionId '{req.definitionId}'.");
        }

        lock (_gate)
        {
            if (_idempotency.TryGetValue(req.idempotencyKey, out var prev))
            {
                if (!string.Equals(prev.Hash, canonicalHash, StringComparison.Ordinal))
                {
                    return Error(409, "idempotency-key-mismatch", $"idempotencyKey '{req.idempotencyKey}' was already used with a different payload.");
                }
                return (200, CloneResponse(prev.Response), null);
            }

            string effectiveBuilding = string.IsNullOrWhiteSpace(req.buildingId) ? "building.skyscraper.v0" : req.buildingId.Trim();
            if (!_buildings.TryGetValue(effectiveBuilding, out BuildingDef? building))
            {
                return Error(404, "building-not-found", $"Unknown buildingId '{effectiveBuilding}'.");
            }
            if (req.floorIndex < 0 || req.floorIndex >= building.floors.Length)
            {
                return Error(404, "floor-not-found", $"Floor index {req.floorIndex} is out of range for '{effectiveBuilding}'.");
            }

            string spawnId = string.IsNullOrWhiteSpace(req.spawnId) ? WorkshopSpawnService.NewSpawnId() : req.spawnId.Trim();
            if (_fixturesBySpawnId.ContainsKey(spawnId))
            {
                return Error(409, "spawn-already-exists", $"Fixture with spawnId '{spawnId}' already exists.");
            }

            string nowUtc = WorkshopProtocol.FormatUtc(_clock.UtcNow);
            var fixture = new WorkshopFixtureDescriptor
            {
                spawnId = spawnId,
                definitionId = canonicalDefId,
                kind = kind,
                buildingId = effectiveBuilding,
                floorIndex = req.floorIndex,
                placementState = req.held ? "held" : "placed",
                heldBy = req.held ? (string.IsNullOrWhiteSpace(req.heldBy) ? "player" : req.heldBy.Trim()) : "",
                revision = 1,
                targetKind = DefaultTargetKindForFixture(kind),
                openingId = "",
                slotId = "",
                surface = DefaultSurfaceForFixture(kind),
                x = req.x,
                y = req.y,
                z = req.z,
                yawDeg = req.yawDeg,
                updatedUtc = nowUtc
            };

            if (!req.held)
            {
                if (!ValidateAndApplyPlacementLocked(
                    fixture,
                    building,
                    req.floorIndex,
                    req.targetKind,
                    req.openingId,
                    req.slotId,
                    req.x,
                    req.y,
                    req.z,
                    req.yawDeg,
                    out int errStatus,
                    out string errCode,
                    out string errMsg))
                {
                    return Error(errStatus, errCode, errMsg);
                }
            }

            RebuildFixtureAttachments(fixture);
            _fixturesBySpawnId[spawnId] = fixture;
            _catalogRevision++;
            _updatedUtc = nowUtc;
            PersistLocked();

            var occupancy = BuildAnchorOccupancyMap(activeUnits);
            var resp = new WorkshopFixtureResponse
            {
                protocol = WorkshopProtocol.Version,
                requestId = "fxr_" + Guid.NewGuid().ToString("N")[..12],
                idempotencyKey = req.idempotencyKey,
                operation = "create-fixture",
                status = "confirmed",
                spawnId = fixture.spawnId,
                definitionId = fixture.definitionId,
                revision = fixture.revision,
                fixture = CloneFixture(fixture, occupancy),
                updatedUtc = nowUtc
            };
            _idempotency[req.idempotencyKey] = (canonicalHash, CloneResponse(resp));
            return (200, resp, null);
        }
    }

    public (int StatusCode, WorkshopFixtureResponse? Response, ErrorResponse? Error) MutateFixturePlacement(
        string spawnId,
        string rawBody,
        IReadOnlyList<ZonioUnitDescriptor> activeUnits)
    {
        WorkshopMutateFixtureRequest? req;
        string canonicalHash;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawBody) ? "{}" : rawBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Error(400, "invalid-json", "Request body must be a JSON object.");
            }
            canonicalHash = ZonioRequestStore.ComputeCanonicalSha256(
                JsonSerializer.Serialize(new { spawnId, body = doc.RootElement }, WorkshopProtocol.JsonOptions));
            req = JsonSerializer.Deserialize<WorkshopMutateFixtureRequest>(rawBody, WorkshopProtocol.JsonOptions);
        }
        catch (JsonException ex)
        {
            return Error(400, "invalid-json", ex.Message);
        }

        if (req == null || string.IsNullOrWhiteSpace(req.idempotencyKey))
        {
            return Error(400, "invalid-idempotency-key", "idempotencyKey must not be empty.");
        }

        lock (_gate)
        {
            if (_idempotency.TryGetValue(req.idempotencyKey, out var prev))
            {
                if (!string.Equals(prev.Hash, canonicalHash, StringComparison.Ordinal))
                {
                    return Error(409, "idempotency-key-mismatch", $"idempotencyKey '{req.idempotencyKey}' was already used with a different payload.");
                }
                return (200, CloneResponse(prev.Response), null);
            }

            if (!_fixturesBySpawnId.TryGetValue(spawnId, out WorkshopFixtureDescriptor? fixture))
            {
                return Error(404, "fixture-not-found", $"Fixture '{spawnId}' was not found.");
            }

            if (req.expectedRevision > 0 && req.expectedRevision != fixture.revision)
            {
                return Error(409, "revision-mismatch", $"expectedRevision {req.expectedRevision} does not match fixture revision {fixture.revision}.");
            }

            string op = (req.operation ?? "").Trim().ToLowerInvariant();
            string nowUtc = WorkshopProtocol.FormatUtc(_clock.UtcNow);
            string heldBy = string.IsNullOrWhiteSpace(req.heldBy) ? "player" : req.heldBy.Trim();

            switch (op)
            {
                case "grab":
                    {
                        if (HasDependentUnits(fixture, activeUnits, out string depLabel))
                        {
                            return Error(409, "has-dependents", $"Prvek '{fixture.spawnId}' ({fixture.kind}) má závislý prvek ({depLabel}); nejprve jej odmontuj.");
                        }
                        if (!string.Equals(fixture.placementState, "held", StringComparison.Ordinal))
                        {
                            fixture.placementState = "held";
                            fixture.heldBy = heldBy;
                            fixture.openingId = "";
                            fixture.slotId = "";
                            fixture.revision++;
                            fixture.updatedUtc = nowUtc;
                        }
                        break;
                    }

                case "place":
                case "move":
                    {
                        if (string.Equals(op, "move", StringComparison.Ordinal) && HasDependentUnits(fixture, activeUnits, out string depLabel))
                        {
                            return Error(409, "has-dependents", $"Prvek '{fixture.spawnId}' ({fixture.kind}) má závislý prvek ({depLabel}); nejprve jej odmontuj.");
                        }

                        string targetBuilding = string.IsNullOrWhiteSpace(req.buildingId) ? fixture.buildingId : req.buildingId.Trim();
                        if (!_buildings.TryGetValue(targetBuilding, out BuildingDef? building))
                        {
                            return Error(404, "building-not-found", $"Unknown buildingId '{targetBuilding}'.");
                        }
                        int targetFloor = req.floorIndex >= 0 ? req.floorIndex : fixture.floorIndex;
                        if (targetFloor < 0 || targetFloor >= building.floors.Length)
                        {
                            return Error(404, "floor-not-found", $"Floor index {targetFloor} is out of range for '{targetBuilding}'.");
                        }

                        if (!ValidateAndApplyPlacementLocked(
                            fixture,
                            building,
                            targetFloor,
                            req.targetKind,
                            req.openingId,
                            req.slotId,
                            req.x,
                            req.y,
                            req.z,
                            req.yawDeg,
                            out int errStatus,
                            out string errCode,
                            out string errMsg))
                        {
                            return Error(errStatus, errCode, errMsg);
                        }

                        fixture.placementState = "placed";
                        fixture.heldBy = "";
                        fixture.revision++;
                        fixture.updatedUtc = nowUtc;
                        break;
                    }

                case "release-hold":
                    {
                        if (!string.Equals(fixture.placementState, "held", StringComparison.Ordinal))
                        {
                            break;
                        }
                        if (string.IsNullOrWhiteSpace(req.openingId) && string.IsNullOrWhiteSpace(req.slotId) && string.IsNullOrWhiteSpace(req.targetKind))
                        {
                            // Removing an unplaced held fixture if it has never been placed
                            _fixturesBySpawnId.Remove(spawnId);
                            _catalogRevision++;
                            _updatedUtc = nowUtc;
                            PersistLocked();
                            var removedResp = new WorkshopFixtureResponse
                            {
                                protocol = WorkshopProtocol.Version,
                                requestId = "fxr_" + Guid.NewGuid().ToString("N")[..12],
                                idempotencyKey = req.idempotencyKey,
                                operation = "fixture-release-hold",
                                status = "confirmed",
                                spawnId = spawnId,
                                definitionId = fixture.definitionId,
                                revision = fixture.revision,
                                updatedUtc = nowUtc
                            };
                            _idempotency[req.idempotencyKey] = (canonicalHash, CloneResponse(removedResp));
                            return (200, removedResp, null);
                        }
                        goto case "place";
                    }

                default:
                    return Error(422, "unsupported-placement-operation", $"Unsupported fixture placement operation '{op}'.");
            }

            RebuildFixtureAttachments(fixture);
            _catalogRevision++;
            _updatedUtc = nowUtc;
            PersistLocked();

            var occupancy = BuildAnchorOccupancyMap(activeUnits);
            var resp = new WorkshopFixtureResponse
            {
                protocol = WorkshopProtocol.Version,
                requestId = "fxr_" + Guid.NewGuid().ToString("N")[..12],
                idempotencyKey = req.idempotencyKey,
                operation = "fixture-" + op,
                status = "confirmed",
                spawnId = fixture.spawnId,
                definitionId = fixture.definitionId,
                revision = fixture.revision,
                fixture = CloneFixture(fixture, occupancy),
                updatedUtc = nowUtc
            };
            _idempotency[req.idempotencyKey] = (canonicalHash, CloneResponse(resp));
            return (200, resp, null);
        }
    }

    public (int StatusCode, WorkshopFixtureResponse? Response, ErrorResponse? Error) RemoveFixture(
        string spawnId,
        string rawBody,
        IReadOnlyList<ZonioUnitDescriptor> activeUnits)
    {
        WorkshopRemoveFixtureRequest? req;
        string canonicalHash;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawBody) ? "{}" : rawBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Error(400, "invalid-json", "Request body must be a JSON object.");
            }
            canonicalHash = ZonioRequestStore.ComputeCanonicalSha256(
                JsonSerializer.Serialize(new { spawnId, body = doc.RootElement }, WorkshopProtocol.JsonOptions));
            req = JsonSerializer.Deserialize<WorkshopRemoveFixtureRequest>(string.IsNullOrWhiteSpace(rawBody) ? "{}" : rawBody, WorkshopProtocol.JsonOptions);
        }
        catch (JsonException ex)
        {
            return Error(400, "invalid-json", ex.Message);
        }

        if (req == null || string.IsNullOrWhiteSpace(req.idempotencyKey))
        {
            return Error(400, "invalid-idempotency-key", "idempotencyKey must not be empty.");
        }

        lock (_gate)
        {
            if (_idempotency.TryGetValue(req.idempotencyKey, out var prev))
            {
                if (!string.Equals(prev.Hash, canonicalHash, StringComparison.Ordinal))
                {
                    return Error(409, "idempotency-key-mismatch", $"idempotencyKey '{req.idempotencyKey}' was already used with a different payload.");
                }
                return (200, CloneResponse(prev.Response), null);
            }

            if (!_fixturesBySpawnId.TryGetValue(spawnId, out WorkshopFixtureDescriptor? fixture))
            {
                return Error(404, "fixture-not-found", $"Fixture '{spawnId}' was not found.");
            }

            if (HasDependentUnits(fixture, activeUnits, out string depLabel))
            {
                return Error(409, "has-dependents", $"Prvek '{fixture.spawnId}' ({fixture.kind}) má závislý prvek ({depLabel}); nejprve jej odmontuj.");
            }

            string nowUtc = WorkshopProtocol.FormatUtc(_clock.UtcNow);
            _fixturesBySpawnId.Remove(spawnId);
            _catalogRevision++;
            _updatedUtc = nowUtc;
            PersistLocked();

            var resp = new WorkshopFixtureResponse
            {
                protocol = WorkshopProtocol.Version,
                requestId = "fxr_" + Guid.NewGuid().ToString("N")[..12],
                idempotencyKey = req.idempotencyKey,
                operation = "remove-fixture",
                status = "confirmed",
                spawnId = spawnId,
                definitionId = fixture.definitionId,
                revision = fixture.revision + 1,
                updatedUtc = nowUtc
            };
            _idempotency[req.idempotencyKey] = (canonicalHash, CloneResponse(resp));
            return (200, resp, null);
        }
    }

    public bool TryValidateUnitAnchorMount(
        string family,
        ZonioUnitPlacement requestedPlacement,
        string excludeUnitId,
        IReadOnlyList<ZonioUnitDescriptor> activeUnits,
        out ZonioUnitPlacement resolvedPlacement,
        out int errorStatus,
        out string errorCode,
        out string errorMessage)
    {
        resolvedPlacement = requestedPlacement;
        errorStatus = 200;
        errorCode = "";
        errorMessage = "";

        string targetKind = (requestedPlacement.targetKind ?? "").Trim().ToLowerInvariant();
        string mountId = (requestedPlacement.mountId ?? "").Trim();
        string openingId = (requestedPlacement.openingId ?? "").Trim();

        bool isBlind = string.Equals(family, "blind", StringComparison.OrdinalIgnoreCase);
        bool isLight = string.Equals(family, "light", StringComparison.OrdinalIgnoreCase);

        if (string.Equals(targetKind, "opening", StringComparison.Ordinal) || (!string.IsNullOrEmpty(openingId) && string.IsNullOrEmpty(mountId)))
        {
            errorStatus = 422;
            errorCode = "incompatible-target";
            errorMessage = $"Jednotka '{family}' nelze osadit přímo do otvoru '{openingId}'; nejprve osaď okno a použij jeho kotvu.";
            return false;
        }

        if (string.IsNullOrEmpty(mountId) && !string.Equals(targetKind, "anchor", StringComparison.Ordinal))
        {
            if (isBlind)
            {
                errorStatus = 422;
                errorCode = "incompatible-target";
                errorMessage = "Žaluzie 'blind' vyžaduje platnou kotvu okna (window_blind), nikoli podlahový slot.";
                return false;
            }
            return true;
        }

        if (string.IsNullOrEmpty(mountId))
        {
            errorStatus = 422;
            errorCode = "missing-anchor";
            errorMessage = "Target anchor mountId must not be empty.";
            return false;
        }

        lock (_gate)
        {
            if (!TryFindAnchorLocked(mountId, out WorkshopFixtureDescriptor? parent, out WorkshopAnchorDef? anchor)
                || parent == null || anchor == null)
            {
                errorStatus = 404;
                errorCode = "anchor-not-found";
                errorMessage = $"Montážní kotva '{mountId}' neexistuje.";
                return false;
            }

            if (!string.Equals(parent.placementState, "placed", StringComparison.Ordinal))
            {
                errorStatus = 409;
                errorCode = "parent-not-placed";
                errorMessage = $"Rodičovský prvek '{parent.spawnId}' není umístěn.";
                return false;
            }

            if (isBlind && !string.Equals(anchor.anchorKind, "window_blind", StringComparison.Ordinal))
            {
                errorStatus = 422;
                errorCode = "incompatible-target";
                errorMessage = $"Žaluzie 'blind' vyžaduje kotvu 'window_blind', ne '{anchor.anchorKind}'.";
                return false;
            }
            if (isLight && !string.Equals(anchor.anchorKind, "luminaire_relay", StringComparison.Ordinal))
            {
                errorStatus = 422;
                errorCode = "incompatible-target";
                errorMessage = $"Relé 'light' vyžaduje kotvu svítidla 'luminaire_relay', ne '{anchor.anchorKind}'.";
                return false;
            }
            if (!isBlind && !isLight)
            {
                errorStatus = 422;
                errorCode = "incompatible-target";
                errorMessage = $"Rodina '{family}' nepodporuje montáž na kotvu '{anchor.anchorKind}'.";
                return false;
            }

            for (int i = 0; i < activeUnits.Count; i++)
            {
                ZonioUnitDescriptor u = activeUnits[i];
                if (u == null || string.Equals(u.lifecycleState, "removed", StringComparison.Ordinal))
                {
                    continue;
                }
                if (!string.IsNullOrWhiteSpace(excludeUnitId) && string.Equals(u.unitId, excludeUnitId, StringComparison.Ordinal))
                {
                    continue;
                }
                if (string.Equals(u.placementState, "held", StringComparison.Ordinal))
                {
                    continue;
                }
                string existingMount = !string.IsNullOrWhiteSpace(u.mountId) ? u.mountId : (u.placement?.mountId ?? "");
                if (string.Equals(existingMount, anchor.anchorId, StringComparison.Ordinal))
                {
                    errorStatus = 409;
                    errorCode = "anchor-occupied";
                    errorMessage = $"Kotva '{anchor.anchorId}' je již obsazena jednotkou '{u.unitId}' ({u.spawnId}).";
                    return false;
                }
            }

            resolvedPlacement = new ZonioUnitPlacement
            {
                buildingId = anchor.buildingId,
                floorIndex = anchor.floorIndex,
                slotId = "",
                targetKind = "anchor",
                openingId = anchor.openingId ?? "",
                mountId = anchor.anchorId,
                parentSpawnId = parent.spawnId,
                parentUnitId = "",
                x = anchor.x,
                y = anchor.y,
                z = anchor.z,
                yawDeg = anchor.yawDeg
            };
            return true;
        }
    }

    public WorkshopFixtureDescriptor? FindHeldFixture(string heldBy = "player")
    {
        string who = string.IsNullOrWhiteSpace(heldBy) ? "player" : heldBy;
        lock (_gate)
        {
            foreach (WorkshopFixtureDescriptor f in _fixturesBySpawnId.Values)
            {
                if (string.Equals(f.placementState, "held", StringComparison.Ordinal)
                    && (string.IsNullOrEmpty(f.heldBy) || string.Equals(f.heldBy, who, StringComparison.OrdinalIgnoreCase)))
                {
                    return CloneFixture(f, null);
                }
            }
            return null;
        }
    }

    public WorkshopFixtureDescriptor? FindFixtureBySpawnId(string spawnId)
    {
        if (string.IsNullOrWhiteSpace(spawnId))
        {
            return null;
        }
        lock (_gate)
        {
            return _fixturesBySpawnId.TryGetValue(spawnId, out WorkshopFixtureDescriptor? f) ? CloneFixture(f, null) : null;
        }
    }

    private bool ValidateAndApplyPlacementLocked(
        WorkshopFixtureDescriptor fixture,
        BuildingDef building,
        int floorIndex,
        string requestedTargetKind,
        string requestedOpeningId,
        string requestedSlotId,
        double x,
        double y,
        double z,
        double yawDeg,
        out int errorStatus,
        out string errorCode,
        out string errorMessage)
    {
        errorStatus = 200;
        errorCode = "";
        errorMessage = "";

        FloorDef floor = building.floors[floorIndex];
        double slab = floor.slabThickness > 0 ? floor.slabThickness : building.slabThickness;
        double ceilingY = floor.elevation + floor.height - slab;
        string effTarget = string.IsNullOrWhiteSpace(requestedTargetKind) ? DefaultTargetKindForFixture(fixture.kind) : requestedTargetKind.Trim().ToLowerInvariant();

        if (string.Equals(fixture.kind, "window", StringComparison.Ordinal))
        {
            if (!string.Equals(effTarget, "opening", StringComparison.Ordinal) || string.IsNullOrWhiteSpace(requestedOpeningId))
            {
                errorStatus = 422;
                errorCode = "incompatible-target";
                errorMessage = "Okno lze osadit pouze do platného otvoru fasády (opening).";
                return false;
            }
            if (!TryFindOpeningInBuilding(building, floorIndex, requestedOpeningId, out WorkshopOpeningDef? opening) || opening == null)
            {
                errorStatus = 404;
                errorCode = "opening-not-found";
                errorMessage = $"Otvor '{requestedOpeningId}' na patře {floorIndex} nebyl nalezen.";
                return false;
            }

            foreach (WorkshopFixtureDescriptor other in _fixturesBySpawnId.Values)
            {
                if (string.Equals(other.spawnId, fixture.spawnId, StringComparison.Ordinal))
                {
                    continue;
                }
                if (string.Equals(other.placementState, "placed", StringComparison.Ordinal)
                    && string.Equals(other.openingId, opening.openingId, StringComparison.Ordinal))
                {
                    errorStatus = 409;
                    errorCode = "opening-occupied";
                    errorMessage = $"Otvor '{opening.openingId}' je již obsazen oknem '{other.spawnId}'.";
                    return false;
                }
            }

            fixture.buildingId = building.id;
            fixture.floorIndex = floorIndex;
            fixture.targetKind = "opening";
            fixture.openingId = opening.openingId;
            fixture.slotId = "";
            fixture.surface = "opening";
            fixture.x = opening.centerX;
            fixture.y = opening.y;
            fixture.z = opening.centerZ;
            fixture.yawDeg = opening.yawDeg;
            return true;
        }

        if (string.Equals(fixture.kind, "luminaire", StringComparison.Ordinal))
        {
            if (!string.Equals(effTarget, "ceiling", StringComparison.Ordinal) && !string.Equals(effTarget, "slot", StringComparison.Ordinal))
            {
                errorStatus = 422;
                errorCode = "incompatible-target";
                errorMessage = $"Svítidlo nelze osadit na cíl '{effTarget}' (vyžaduje strop 'ceiling' nebo 'slot').";
                return false;
            }
            if (x < 0.5 || x > building.width - 0.5 || z < 0.5 || z > building.depth - 0.5)
            {
                errorStatus = 422;
                errorCode = "out-of-bounds";
                errorMessage = "Pozice svítidla leží mimo půdorys patra.";
                return false;
            }
            if (building.core != null
                && x >= building.core.x && x <= building.core.x + building.core.width
                && z >= building.core.z && z <= building.core.z + building.core.depth)
            {
                errorStatus = 422;
                errorCode = "inside-core";
                errorMessage = "Svítidlo nelze umístit do jádra budovy.";
                return false;
            }

            foreach (WorkshopFixtureDescriptor other in _fixturesBySpawnId.Values)
            {
                if (string.Equals(other.spawnId, fixture.spawnId, StringComparison.Ordinal))
                {
                    continue;
                }
                if (!string.Equals(other.placementState, "placed", StringComparison.Ordinal)
                    || !string.Equals(other.kind, "luminaire", StringComparison.Ordinal)
                    || !string.Equals(other.buildingId, building.id, StringComparison.Ordinal)
                    || other.floorIndex != floorIndex)
                {
                    continue;
                }
                double dx = other.x - x;
                double dz = other.z - z;
                if (dx * dx + dz * dz < LuminaireCollisionRadiusM * LuminaireCollisionRadiusM)
                {
                    errorStatus = 409;
                    errorCode = "fixture-collision";
                    errorMessage = $"Kolize se stávajícím svítidlem '{other.spawnId}'.";
                    return false;
                }
            }

            fixture.buildingId = building.id;
            fixture.floorIndex = floorIndex;
            fixture.targetKind = effTarget;
            fixture.openingId = "";
            fixture.slotId = requestedSlotId ?? "";
            fixture.surface = effTarget == "ceiling" ? "ceiling" : "floor";
            fixture.x = x;
            fixture.y = effTarget == "ceiling" ? ceilingY : floor.elevation;
            fixture.z = z;
            fixture.yawDeg = yawDeg;
            return true;
        }

        if (string.Equals(fixture.kind, "touch_anchor", StringComparison.Ordinal))
        {
            if (!string.Equals(effTarget, "wall", StringComparison.Ordinal))
            {
                errorStatus = 422;
                errorCode = "incompatible-target";
                errorMessage = "Nástěnná kotva dotykové jednotky vyžaduje zeď (wall).";
                return false;
            }
            if (x < 0.0 || x > building.width || z < 0.0 || z > building.depth)
            {
                errorStatus = 422;
                errorCode = "out-of-bounds";
                errorMessage = "Pozice nástěnné kotvy leží mimo půdorys patra.";
                return false;
            }

            foreach (WorkshopFixtureDescriptor other in _fixturesBySpawnId.Values)
            {
                if (string.Equals(other.spawnId, fixture.spawnId, StringComparison.Ordinal))
                {
                    continue;
                }
                if (!string.Equals(other.placementState, "placed", StringComparison.Ordinal)
                    || !string.Equals(other.kind, "touch_anchor", StringComparison.Ordinal)
                    || !string.Equals(other.buildingId, building.id, StringComparison.Ordinal)
                    || other.floorIndex != floorIndex)
                {
                    continue;
                }
                double dx = other.x - x;
                double dy = other.y - y;
                double dz = other.z - z;
                if (dx * dx + dy * dy + dz * dz < WallAnchorCollisionRadiusM * WallAnchorCollisionRadiusM)
                {
                    errorStatus = 409;
                    errorCode = "fixture-collision";
                    errorMessage = $"Kolize se stávající nástěnnou kotvou '{other.spawnId}'.";
                    return false;
                }
            }

            fixture.buildingId = building.id;
            fixture.floorIndex = floorIndex;
            fixture.targetKind = "wall";
            fixture.openingId = "";
            fixture.slotId = "";
            fixture.surface = "wall";
            fixture.x = x;
            fixture.y = y > floor.elevation + 0.1 ? y : floor.elevation + 1.2;
            fixture.z = z;
            fixture.yawDeg = yawDeg;
            return true;
        }

        errorStatus = 422;
        errorCode = "unknown-fixture-kind";
        errorMessage = $"Unsupported fixture kind '{fixture.kind}'.";
        return false;
    }

    private bool TryFindOpeningInBuilding(BuildingDef building, int floorIndex, string openingId, out WorkshopOpeningDef? opening)
    {
        WorkshopOpeningDef[] openings = GetOpeningsForFloor(building.id, floorIndex);
        for (int i = 0; i < openings.Length; i++)
        {
            if (string.Equals(openings[i].openingId, openingId, StringComparison.Ordinal))
            {
                opening = openings[i];
                return true;
            }
        }
        opening = null;
        return false;
    }

    private bool TryFindAnchorLocked(string anchorId, out WorkshopFixtureDescriptor? parent, out WorkshopAnchorDef? anchor)
    {
        foreach (WorkshopFixtureDescriptor f in _fixturesBySpawnId.Values)
        {
            if (f.anchors == null)
            {
                continue;
            }
            for (int i = 0; i < f.anchors.Length; i++)
            {
                if (string.Equals(f.anchors[i].anchorId, anchorId, StringComparison.Ordinal))
                {
                    parent = f;
                    anchor = f.anchors[i];
                    return true;
                }
            }
        }
        parent = null;
        anchor = null;
        return false;
    }

    private static bool HasDependentUnits(
        WorkshopFixtureDescriptor fixture,
        IReadOnlyList<ZonioUnitDescriptor> activeUnits,
        out string dependentLabel)
    {
        dependentLabel = "";
        if (!string.Equals(fixture.placementState, "placed", StringComparison.Ordinal))
        {
            return false;
        }
        var anchorIds = new HashSet<string>(StringComparer.Ordinal);
        if (fixture.anchors != null)
        {
            for (int i = 0; i < fixture.anchors.Length; i++)
            {
                anchorIds.Add(fixture.anchors[i].anchorId);
            }
        }

        for (int i = 0; i < activeUnits.Count; i++)
        {
            ZonioUnitDescriptor u = activeUnits[i];
            if (u == null || string.Equals(u.lifecycleState, "removed", StringComparison.Ordinal))
            {
                continue;
            }
            if (string.Equals(u.placementState, "held", StringComparison.Ordinal))
            {
                continue;
            }
            string parentSpawn = !string.IsNullOrWhiteSpace(u.parentSpawnId) ? u.parentSpawnId : (u.placement?.parentSpawnId ?? "");
            string mountId = !string.IsNullOrWhiteSpace(u.mountId) ? u.mountId : (u.placement?.mountId ?? "");
            if (string.Equals(parentSpawn, fixture.spawnId, StringComparison.Ordinal)
                || (!string.IsNullOrWhiteSpace(mountId) && anchorIds.Contains(mountId)))
            {
                dependentLabel = string.IsNullOrWhiteSpace(u.spawnId) ? u.unitId : $"{u.unitId}/{u.spawnId}";
                return true;
            }
        }
        return false;
    }

    private void RebuildFixtureAttachments(WorkshopFixtureDescriptor f)
    {
        if (!string.Equals(f.placementState, "placed", StringComparison.Ordinal))
        {
            f.anchors = Array.Empty<WorkshopAnchorDef>();
            f.terminals = BuildTerminalsForFixture(f);
            return;
        }

        if (string.Equals(f.kind, "window", StringComparison.Ordinal) && TryFindOpening(f.openingId, out WorkshopOpeningDef? op) && op != null)
        {
            f.anchors = new[]
            {
                new WorkshopAnchorDef
                {
                    anchorId = f.spawnId + ":blind",
                    anchorKind = "window_blind",
                    ownerSpawnId = f.spawnId,
                    ownerKind = f.kind,
                    openingId = f.openingId,
                    surface = "opening",
                    buildingId = f.buildingId,
                    floorIndex = f.floorIndex,
                    x = op.centerX + op.inwardNormalX * 0.35,
                    y = op.y + op.height,
                    z = op.centerZ + op.inwardNormalZ * 0.35,
                    yawDeg = op.yawDeg
                }
            };
            f.terminals = Array.Empty<WorkshopTerminalDef>();
            return;
        }

        if (string.Equals(f.kind, "luminaire", StringComparison.Ordinal))
        {
            f.anchors = new[]
            {
                new WorkshopAnchorDef
                {
                    anchorId = f.spawnId + ":relay",
                    anchorKind = "luminaire_relay",
                    ownerSpawnId = f.spawnId,
                    ownerKind = f.kind,
                    openingId = "",
                    surface = "enclosure",
                    buildingId = f.buildingId,
                    floorIndex = f.floorIndex,
                    x = f.x,
                    y = f.y - 0.14,
                    z = f.z,
                    yawDeg = f.yawDeg
                }
            };
            f.terminals = BuildTerminalsForFixture(f);
            return;
        }

        if (string.Equals(f.kind, "touch_anchor", StringComparison.Ordinal))
        {
            f.anchors = new[]
            {
                new WorkshopAnchorDef
                {
                    anchorId = f.spawnId + ":touch",
                    anchorKind = "wall_touch",
                    ownerSpawnId = f.spawnId,
                    ownerKind = f.kind,
                    openingId = "",
                    surface = "wall",
                    buildingId = f.buildingId,
                    floorIndex = f.floorIndex,
                    x = f.x,
                    y = f.y,
                    z = f.z,
                    yawDeg = f.yawDeg
                }
            };
            f.terminals = Array.Empty<WorkshopTerminalDef>();
            return;
        }

        f.anchors = Array.Empty<WorkshopAnchorDef>();
        f.terminals = Array.Empty<WorkshopTerminalDef>();
    }

    private static WorkshopTerminalDef[] BuildTerminalsForFixture(WorkshopFixtureDescriptor f)
    {
        if (!string.Equals(f.kind, "luminaire", StringComparison.Ordinal))
        {
            return Array.Empty<WorkshopTerminalDef>();
        }
        return new[]
        {
            new WorkshopTerminalDef { terminalUid = $"{f.spawnId}:pin:L_IN", pinId = "L_IN", label = "L_IN", poleRole = "L", nominalVoltageV = 230.0, localX = -0.45f, localY = -0.04f, localZ = -0.10f },
            new WorkshopTerminalDef { terminalUid = $"{f.spawnId}:pin:L_SW", pinId = "L_SW", label = "L_SW", poleRole = "SW_L", nominalVoltageV = 230.0, localX = -0.35f, localY = -0.04f, localZ = -0.10f },
            new WorkshopTerminalDef { terminalUid = $"{f.spawnId}:pin:N", pinId = "N", label = "N", poleRole = "N", nominalVoltageV = 230.0, localX = -0.45f, localY = -0.04f, localZ = 0.10f },
            new WorkshopTerminalDef { terminalUid = $"{f.spawnId}:pin:PE", pinId = "PE", label = "PE", poleRole = "PE", nominalVoltageV = 0.0, localX = -0.35f, localY = -0.04f, localZ = 0.10f }
        };
    }

    private static List<WorkshopOpeningDef> GenerateOpenings(BuildingDef building, FloorDef floor)
    {
        const double FacadeT = 0.3;
        const double SillH = 1.0;
        const double HeadroomH = 1.0;

        double slab = floor.slabThickness > 0 ? floor.slabThickness : building.slabThickness;
        double sillY = floor.elevation + SillH;
        double topY = floor.elevation + floor.height - slab;
        double lintelY = Math.Max(sillY + 0.5, topY - HeadroomH);
        double opH = lintelY - sillY;

        var south = new List<ColumnDef>();
        var north = new List<ColumnDef>();
        var west = new List<ColumnDef>();
        var east = new List<ColumnDef>();

        if (floor.columns != null)
        {
            for (int i = 0; i < floor.columns.Length; i++)
            {
                ColumnDef c = floor.columns[i];
                if (!c.isPerimeter)
                {
                    continue;
                }
                if (Math.Abs(c.z) < 1e-4) south.Add(c);
                if (Math.Abs(c.z - building.depth) < 1e-4) north.Add(c);
                if (Math.Abs(c.x) < 1e-4) west.Add(c);
                if (Math.Abs(c.x - building.width) < 1e-4) east.Add(c);
            }
        }

        south.Sort((a, b) => a.x.CompareTo(b.x));
        north.Sort((a, b) => a.x.CompareTo(b.x));
        west.Sort((a, b) => a.z.CompareTo(b.z));
        east.Sort((a, b) => a.z.CompareTo(b.z));

        var result = new List<WorkshopOpeningDef>();
        AddWallOpeningsAlongX(result, building, floor.index, "south", south, 0.0, 0.0, FacadeT, 0.0, 1.0, 0.0, sillY, opH);
        AddWallOpeningsAlongX(result, building, floor.index, "north", north, building.depth - FacadeT, building.depth, FacadeT, 0.0, -1.0, 180.0, sillY, opH);
        AddWallOpeningsAlongZ(result, building, floor.index, "west", west, 0.0, 0.0, FacadeT, 1.0, 0.0, 90.0, sillY, opH);
        AddWallOpeningsAlongZ(result, building, floor.index, "east", east, building.width - FacadeT, building.width, FacadeT, -1.0, 0.0, 270.0, sillY, opH);
        return result;
    }

    private static void AddWallOpeningsAlongX(
        List<WorkshopOpeningDef> target,
        BuildingDef building,
        int floorIndex,
        string wallSide,
        List<ColumnDef> cols,
        double zMin,
        double centerZ,
        double depth,
        double normalX,
        double normalZ,
        double yawDeg,
        double sillY,
        double height)
    {
        for (int i = 0; i + 1 < cols.Count; i++)
        {
            double x0 = cols[i].x + cols[i].size * 0.5;
            double x1 = cols[i + 1].x - cols[i + 1].size * 0.5;
            double w = x1 - x0;
            if (w < 0.5)
            {
                continue;
            }
            double cx = (x0 + x1) * 0.5;
            target.Add(new WorkshopOpeningDef
            {
                openingId = FormatOpeningId(building.id, floorIndex, wallSide, cx, centerZ),
                buildingId = building.id,
                floorIndex = floorIndex,
                wallSide = wallSide,
                x = x0,
                y = sillY,
                z = zMin,
                width = w,
                height = height,
                depth = depth,
                centerX = cx,
                centerY = sillY + height * 0.5,
                centerZ = centerZ,
                inwardNormalX = normalX,
                inwardNormalZ = normalZ,
                yawDeg = yawDeg
            });
        }
    }

    private static void AddWallOpeningsAlongZ(
        List<WorkshopOpeningDef> target,
        BuildingDef building,
        int floorIndex,
        string wallSide,
        List<ColumnDef> cols,
        double xMin,
        double centerX,
        double width,
        double normalX,
        double normalZ,
        double yawDeg,
        double sillY,
        double height)
    {
        for (int i = 0; i + 1 < cols.Count; i++)
        {
            double z0 = cols[i].z + cols[i].size * 0.5;
            double z1 = cols[i + 1].z - cols[i + 1].size * 0.5;
            double d = z1 - z0;
            if (d < 0.5)
            {
                continue;
            }
            double cz = (z0 + z1) * 0.5;
            target.Add(new WorkshopOpeningDef
            {
                openingId = FormatOpeningId(building.id, floorIndex, wallSide, centerX, cz),
                buildingId = building.id,
                floorIndex = floorIndex,
                wallSide = wallSide,
                x = xMin,
                y = sillY,
                z = z0,
                width = width,
                height = height,
                depth = d,
                centerX = centerX,
                centerY = sillY + height * 0.5,
                centerZ = cz,
                inwardNormalX = normalX,
                inwardNormalZ = normalZ,
                yawDeg = yawDeg
            });
        }
    }

    /// <summary>
    /// Semantic opening key per <c>research/claude/wi098-konstrukce-model.md</c> §2.3 bod 1:
    /// <c>gen:&lt;buildingId&gt;:opening:f&lt;floor&gt;:&lt;wallSide&gt;:x&lt;cx&gt;:z&lt;cz&gt;</c>.
    /// </summary>
    public static string FormatOpeningId(string buildingId, int floorIndex, string wallSide, double centerX, double centerZ)
    {
        return $"gen:{buildingId}:opening:f{floorIndex}:{wallSide}:x{FormatCoord(centerX)}:z{FormatCoord(centerZ)}";
    }

    private static string FormatCoord(double v)
    {
        double rounded = Math.Round(v);
        if (Math.Abs(v - rounded) < 1e-4)
        {
            return ((long)rounded).ToString(CultureInfo.InvariantCulture);
        }
        return v.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private static string DefaultTargetKindForFixture(string kind) => kind switch
    {
        "window" => "opening",
        "luminaire" => "ceiling",
        "touch_anchor" => "wall",
        _ => "slot"
    };

    private static string DefaultSurfaceForFixture(string kind) => kind switch
    {
        "window" => "opening",
        "luminaire" => "ceiling",
        "touch_anchor" => "wall",
        _ => "floor"
    };

    private static Dictionary<string, (string SpawnId, string UnitId)> BuildAnchorOccupancyMap(IReadOnlyList<ZonioUnitDescriptor> activeUnits)
    {
        var map = new Dictionary<string, (string SpawnId, string UnitId)>(StringComparer.Ordinal);
        for (int i = 0; i < activeUnits.Count; i++)
        {
            ZonioUnitDescriptor u = activeUnits[i];
            if (u == null || string.Equals(u.lifecycleState, "removed", StringComparison.Ordinal) || string.Equals(u.placementState, "held", StringComparison.Ordinal))
            {
                continue;
            }
            string mountId = !string.IsNullOrWhiteSpace(u.mountId) ? u.mountId : (u.placement?.mountId ?? "");
            if (!string.IsNullOrWhiteSpace(mountId))
            {
                map[mountId] = (u.spawnId ?? "", u.unitId ?? "");
            }
        }
        return map;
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
            WorkshopFixturePersistenceState? loaded = JsonSerializer.Deserialize<WorkshopFixturePersistenceState>(json, WorkshopProtocol.JsonOptions);
            if (loaded?.fixtures != null)
            {
                for (int i = 0; i < loaded.fixtures.Length; i++)
                {
                    WorkshopFixtureDescriptor f = loaded.fixtures[i];
                    if (!string.IsNullOrWhiteSpace(f.spawnId))
                    {
                        WorkshopFixtureDescriptor copy = CloneFixture(f, null);
                        RebuildFixtureAttachments(copy);
                        _fixturesBySpawnId[copy.spawnId] = copy;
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

        var keys = new List<string>(_fixturesBySpawnId.Keys);
        keys.Sort(StringComparer.Ordinal);
        var items = new WorkshopFixtureDescriptor[keys.Count];
        for (int i = 0; i < keys.Count; i++)
        {
            items[i] = CloneFixture(_fixturesBySpawnId[keys[i]], null);
        }

        var state = new WorkshopFixturePersistenceState
        {
            protocol = WorkshopProtocol.Version,
            updatedUtc = _updatedUtc,
            fixtures = items
        };

        string json = JsonSerializer.Serialize(state, WorkshopProtocol.JsonOptions);
        string tmp = _stateFilePath + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] bytes = Utf8NoBom.GetBytes(json);
                fs.Write(bytes, 0, bytes.Length);
                fs.Flush(flushToDisk: true);
            }
            File.Move(tmp, _stateFilePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(tmp))
            {
                try { File.Delete(tmp); } catch { }
            }
        }
    }

    private static WorkshopOpeningDef[] CloneOpenings(List<WorkshopOpeningDef> list)
    {
        var arr = new WorkshopOpeningDef[list.Count];
        for (int i = 0; i < list.Count; i++)
        {
            WorkshopOpeningDef o = list[i];
            arr[i] = new WorkshopOpeningDef
            {
                openingId = o.openingId,
                buildingId = o.buildingId,
                floorIndex = o.floorIndex,
                wallSide = o.wallSide,
                x = o.x,
                y = o.y,
                z = o.z,
                width = o.width,
                height = o.height,
                depth = o.depth,
                centerX = o.centerX,
                centerY = o.centerY,
                centerZ = o.centerZ,
                inwardNormalX = o.inwardNormalX,
                inwardNormalZ = o.inwardNormalZ,
                yawDeg = o.yawDeg
            };
        }
        return arr;
    }

    private static WorkshopAnchorDef CloneAnchor(WorkshopAnchorDef a) => new()
    {
        anchorId = a.anchorId ?? "",
        anchorKind = a.anchorKind ?? "",
        ownerSpawnId = a.ownerSpawnId ?? "",
        ownerKind = a.ownerKind ?? "",
        openingId = a.openingId ?? "",
        surface = a.surface ?? "",
        buildingId = a.buildingId ?? "",
        floorIndex = a.floorIndex,
        x = a.x,
        y = a.y,
        z = a.z,
        yawDeg = a.yawDeg,
        occupiedBySpawnId = a.occupiedBySpawnId ?? "",
        occupiedByUnitId = a.occupiedByUnitId ?? ""
    };

    private static WorkshopFixtureDescriptor CloneFixture(
        WorkshopFixtureDescriptor f,
        Dictionary<string, (string SpawnId, string UnitId)>? occupancy)
    {
        WorkshopAnchorDef[] srcAnchors = f.anchors ?? Array.Empty<WorkshopAnchorDef>();
        var anchors = new WorkshopAnchorDef[srcAnchors.Length];
        for (int i = 0; i < anchors.Length; i++)
        {
            WorkshopAnchorDef copy = CloneAnchor(srcAnchors[i]);
            if (occupancy != null && occupancy.TryGetValue(copy.anchorId, out var occ))
            {
                copy.occupiedBySpawnId = occ.SpawnId;
                copy.occupiedByUnitId = occ.UnitId;
            }
            anchors[i] = copy;
        }

        WorkshopTerminalDef[] srcTerminals = f.terminals ?? Array.Empty<WorkshopTerminalDef>();
        var terminals = new WorkshopTerminalDef[srcTerminals.Length];
        for (int i = 0; i < terminals.Length; i++)
        {
            WorkshopTerminalDef t = srcTerminals[i];
            terminals[i] = new WorkshopTerminalDef
            {
                terminalUid = t.terminalUid ?? "",
                pinId = t.pinId ?? "",
                label = t.label ?? "",
                poleRole = t.poleRole ?? "L",
                nominalVoltageV = t.nominalVoltageV,
                localX = t.localX,
                localY = t.localY,
                localZ = t.localZ
            };
        }

        return new WorkshopFixtureDescriptor
        {
            spawnId = f.spawnId ?? "",
            definitionId = f.definitionId ?? "",
            kind = f.kind ?? "",
            buildingId = f.buildingId ?? "",
            floorIndex = f.floorIndex,
            placementState = string.IsNullOrWhiteSpace(f.placementState) ? "placed" : f.placementState,
            heldBy = f.heldBy ?? "",
            revision = f.revision > 0 ? f.revision : 1,
            targetKind = f.targetKind ?? "",
            openingId = f.openingId ?? "",
            slotId = f.slotId ?? "",
            surface = f.surface ?? "",
            x = f.x,
            y = f.y,
            z = f.z,
            yawDeg = f.yawDeg,
            anchors = anchors,
            terminals = terminals,
            updatedUtc = f.updatedUtc ?? ""
        };
    }

    private static WorkshopFixtureResponse CloneResponse(WorkshopFixtureResponse r) => new()
    {
        protocol = r.protocol ?? WorkshopProtocol.Version,
        requestId = r.requestId ?? "",
        idempotencyKey = r.idempotencyKey ?? "",
        operation = r.operation ?? "",
        status = r.status ?? "confirmed",
        spawnId = r.spawnId ?? "",
        definitionId = r.definitionId ?? "",
        revision = r.revision,
        fixture = r.fixture != null ? CloneFixture(r.fixture, null) : null,
        errorCode = r.errorCode ?? "",
        message = r.message ?? "",
        updatedUtc = r.updatedUtc ?? ""
    };

    private static (int, WorkshopFixtureResponse?, ErrorResponse?) Error(int status, string code, string message) =>
        (status, null, new ErrorResponse { protocol = WorkshopProtocol.Version, error = code, message = message });

    private sealed class SystemUtcClock : IClock
    {
        public string Source => "pc";
        public DateTime UtcNow => DateTime.UtcNow;
    }
}
