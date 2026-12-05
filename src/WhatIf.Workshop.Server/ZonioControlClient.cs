using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WhatIf.Workshop.Server;

public interface IZonioUnitBridge : IAsyncDisposable
{
    ZonioUnitsResponse GetUnits();
    ZonioAssemblyRequestResponse? GetRequest(string requestId);
    Task<ZonioControlOutcome> CreateUnitAsync(string rawBody, string? hwTokenHeader, CancellationToken ct);
    Task<ZonioControlOutcome> RemoveUnitAsync(string unitId, string rawBody, string? hwTokenHeader, CancellationToken ct);
    Task<ZonioControlOutcome> MutatePlacementAsync(string unitId, string rawBody, string? hwTokenHeader, CancellationToken ct);
    Task<ZonioControlOutcome> LinkAsync(string rawBody, string? hwTokenHeader, CancellationToken ct);
    Task<ZonioControlOutcome> ControlUnitAsync(string unitId, string rawBody, string? hwTokenHeader, CancellationToken ct);
    Task OnPollObservedAsync(ZonioReadObserver.ZonioPollObservation obs, CancellationToken ct);
}

public sealed class ZonioControlOutcome
{
    public int StatusCode { get; init; }
    public ZonioAssemblyRequestResponse? Response { get; init; }
    public ZonioUnitControlResponse? ControlResponse { get; init; }
    public ErrorResponse? Error { get; init; }
}

public sealed class ZonioControlClient : IZonioUnitBridge
{
    public const string RoleName = "zonio-unit-bridge";
    public const string DefaultImplementation = "http-bridge-v1";
    public const string SimUnitMacPrefix = "AA:BB:CC:DD:EE:";
    public const int ProvisioningTimeoutMs = 45000; // navrh, nezmereno (contract §5.3)

    private static readonly Regex IdempotencyKeyRegex = new(@"^[A-Za-z0-9_.:-]{1,128}$", RegexOptions.Compiled);
    // fw.control commands seen in zonio_app graph_*.json "controls": "button press", "bme temp 25.5", "veml lux 50", "wifi down", "fault 1"
    private static readonly Regex ControlCommandRegex = new(@"^[A-Za-z0-9][A-Za-z0-9 ._:+-]{0,63}$", RegexOptions.Compiled);
    private const int MaxRememberedControls = 512; // navrh, nezmereno
    private readonly object _controlGate = new();
    private readonly object _idempotencyCreateGate = new();
    private readonly object _idempotencyPlacementGate = new();
    private readonly Dictionary<string, (string Hash, ZonioUnitControlResponse Response)> _controlByKey = new(StringComparer.Ordinal);
    private readonly Queue<string> _controlKeyOrder = new();

    private readonly ZonioObserverOptions _options;
    private readonly ZonioRequestStore _store;
    private readonly ZonioUnitRegistry _registry;
    private readonly WorkshopEventHub _eventHub;
    private readonly IReadOnlyDictionary<string, BuildingDef> _buildings;
    private readonly IClock _clock;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _cts = new();
    private int _disposed;

    public ZonioControlClient(
        ZonioObserverOptions options,
        ZonioRequestStore store,
        ZonioUnitRegistry registry,
        WorkshopEventHub eventHub,
        IReadOnlyDictionary<string, BuildingDef> buildings,
        IClock? clock = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _eventHub = eventHub ?? throw new ArgumentNullException(nameof(eventHub));
        _buildings = buildings ?? throw new ArgumentNullException(nameof(buildings));
        _clock = clock ?? new SystemUtcClock();

        int timeoutMs = Math.Max(500, _options.RequestTimeoutMs);
        _http = new HttpClient { Timeout = TimeSpan.FromMilliseconds(timeoutMs) };
        if (!string.IsNullOrWhiteSpace(_options.UpstreamBearerToken))
        {
            _http.DefaultRequestHeaders.Authorization =
                new AuthenticationHeaderValue("Bearer", _options.UpstreamBearerToken.Trim());
        }
    }

    public ZonioUnitsResponse GetUnits() => _registry.GetUnitsResponse();

    public WorkshopMountService MountService => _registry.MountService;

    public ZonioUnitDescriptor[] GetActiveUnitsSnapshot() => _registry.GetActiveUnitsSnapshot();

    public ZonioAssemblyRequestResponse? GetRequest(string requestId) => _store.GetRequestById(requestId);

    public Task OnPollObservedAsync(ZonioReadObserver.ZonioPollObservation obs, CancellationToken ct) =>
        _registry.OnPollObservedAsync(obs, ct);

    public Task<ZonioControlOutcome> CreateUnitAsync(string rawBody, string? hwTokenHeader, CancellationToken ct)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                return Task.FromResult(Fail(400, "invalid-json", "Request body must be a JSON object."));
            }
        }
        catch (JsonException ex)
        {
            return Task.FromResult(Fail(400, "invalid-json", ex.Message));
        }

        using (doc)
        {
            ZonioControlOutcome? secErr = ValidateSecurity(doc.RootElement, hwTokenHeader);
            if (secErr != null)
            {
                return Task.FromResult(secErr);
            }

            ZonioCapabilities caps = _registry.GetCapabilities();
            if (!caps.canAssemble)
            {
                return Task.FromResult(Fail(501, "write-upstream-readonly", "Zonio upstream is read-only or offline (capabilities.canAssemble == false)."));
            }

            ZonioCreateUnitRequest? req;
            try
            {
                req = JsonSerializer.Deserialize<ZonioCreateUnitRequest>(rawBody, WorkshopProtocol.JsonOptions);
            }
            catch (JsonException ex)
            {
                return Task.FromResult(Fail(400, "invalid-json", ex.Message));
            }

            if (req == null || string.IsNullOrWhiteSpace(req.idempotencyKey) || !IdempotencyKeyRegex.IsMatch(req.idempotencyKey))
            {
                return Task.FromResult(Fail(400, "invalid-idempotency-key", "idempotencyKey must match ^[A-Za-z0-9_.:-]{1,128}$."));
            }

            string reqHash = ZonioRequestStore.ComputeCanonicalSha256(rawBody);
            lock (_idempotencyCreateGate)
            {
                if (_store.TryGetByIdempotencyKey(req.idempotencyKey, reqHash, out ZonioAssemblyRequestResponse? replay, out bool hashMismatch))
                {
                    if (hashMismatch)
                    {
                        return Task.FromResult(Fail(409, "idempotency-key-mismatch", $"idempotencyKey '{req.idempotencyKey}' was already used with a different payload."));
                    }
                    if (replay != null && _registry.SpawnService.TryGetRecord(replay.unitId, out WorkshopSpawnRecord? rec) && rec != null)
                    {
                        replay.spawnId = rec.spawnId;
                        replay.definitionId = rec.definitionId;
                        replay.sessionId = rec.sessionId;
                        replay.generation = rec.generation;
                        replay.revision = rec.revision;
                        replay.openingId = rec.openingId;
                        replay.mountId = rec.mountId;
                        replay.parentSpawnId = rec.parentSpawnId;
                        replay.parentUnitId = rec.parentUnitId;
                    }
                    return Task.FromResult(new ZonioControlOutcome { StatusCode = 200, Response = replay });
                }

                string currentRunId = _registry.GetCurrentRunId();
                if (!string.IsNullOrWhiteSpace(req.expectedRunId) && !string.Equals(req.expectedRunId, currentRunId, StringComparison.Ordinal))
                {
                    return Task.FromResult(Fail(409, "run-mismatch", $"expectedRunId '{req.expectedRunId}' does not match current runId '{currentRunId}'."));
                }

                if (string.IsNullOrWhiteSpace(req.family))
                {
                    return Task.FromResult(Fail(422, "missing-family", "family must not be empty."));
                }

                ZonioUnitFamilyDef? familyDef = _registry.FindFamily(req.family);
                if (_registry.HasAnyFamiliesCatalog() && familyDef == null)
                {
                    return Task.FromResult(Fail(422, "unknown-family", $"Unknown Zonio unit family '{req.family}'."));
                }

                ZonioUnitPlacement placement = req.placement ?? new ZonioUnitPlacement();
                if (!req.held || !string.IsNullOrWhiteSpace(placement.slotId) || !string.IsNullOrWhiteSpace(placement.mountId))
                {
                    if (string.Equals(placement.targetKind, "anchor", StringComparison.OrdinalIgnoreCase)
                        || !string.IsNullOrWhiteSpace(placement.mountId)
                        || string.Equals(placement.targetKind, "opening", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!_registry.MountService.TryValidateUnitAnchorMount(
                            req.family,
                            placement,
                            "",
                            _registry.GetActiveUnitsSnapshot(),
                            out ZonioUnitPlacement resolvedAnchorPlacement,
                            out int errStatus,
                            out string errCode,
                            out string errMsg))
                        {
                            return Task.FromResult(Fail(errStatus, errCode, errMsg));
                        }
                        placement = resolvedAnchorPlacement;
                    }
                    else
                    {
                        if (string.IsNullOrWhiteSpace(placement.buildingId) || !_buildings.TryGetValue(placement.buildingId, out BuildingDef? building))
                        {
                            return Task.FromResult(Fail(404, "building-not-found", $"Unknown buildingId '{placement.buildingId}'."));
                        }

                        if (placement.floorIndex < 0 || placement.floorIndex >= building.floors.Length)
                        {
                            return Task.FromResult(Fail(404, "floor-not-found", $"Floor index {placement.floorIndex} is out of range for '{placement.buildingId}'."));
                        }

                        if (string.IsNullOrWhiteSpace(placement.slotId))
                        {
                            return Task.FromResult(Fail(422, "missing-slot", "placement.slotId must not be empty."));
                        }

                        FloorDef floor = building.floors[placement.floorIndex];
                        bool slotExists = false;
                        if (floor.slots != null)
                        {
                            for (int i = 0; i < floor.slots.Length; i++)
                            {
                                if (string.Equals(floor.slots[i].id, placement.slotId, StringComparison.Ordinal))
                                {
                                    slotExists = true;
                                    break;
                                }
                            }
                        }
                        if (!slotExists)
                        {
                            return Task.FromResult(Fail(422, "slot-not-found", $"Unknown slotId '{placement.slotId}' on floor {placement.floorIndex}."));
                        }

                        if (_registry.HasActiveSlotCollision(placement.buildingId, placement.floorIndex, placement.slotId))
                        {
                            return Task.FromResult(Fail(409, "slot-occupied", $"Slot '{placement.slotId}' on floor {placement.floorIndex} is already occupied."));
                        }
                    }
                }

                string effectiveDefinitionId = string.IsNullOrWhiteSpace(req.definitionId) ? req.family : req.definitionId.Trim();
                string effectiveSpawnId = string.IsNullOrWhiteSpace(req.spawnId) ? WorkshopSpawnService.NewSpawnId() : req.spawnId.Trim();
                if (_registry.HasActiveSpawnId(effectiveSpawnId))
                {
                    return Task.FromResult(Fail(409, "spawn-already-exists", $"Active unit with spawnId '{effectiveSpawnId}' already exists."));
                }

                bool effectiveProvision = req.provision || (familyDef?.requiresGateProvisioning ?? false);
                string unitId = "u_" + Guid.NewGuid().ToString("N")[..12];
                string baseTopic = ExtractBaseTopic(doc.RootElement, req);
                string nowUtc = WorkshopProtocol.FormatUtc(_clock.UtcNow);

                ZonioAssemblyRequestResponse accepted = _store.CreateAcceptedRequest(
                    reqHash,
                    "create-unit",
                    unitId,
                    currentRunId,
                    req.idempotencyKey,
                    req.family,
                    placement,
                    nowUtc);
                _registry.SpawnService.RegisterCreatedUnit(
                    unitId,
                    effectiveSpawnId,
                    effectiveDefinitionId,
                    currentRunId,
                    "",
                    "",
                    baseTopic,
                    req.held,
                    req.heldBy,
                    placement,
                    nowUtc);
                accepted.spawnId = effectiveSpawnId;
                accepted.definitionId = effectiveDefinitionId;
                accepted.sessionId = "default";
                accepted.generation = currentRunId;
                accepted.revision = 1;
                accepted.openingId = req.held ? "" : (placement.openingId ?? "");
                accepted.mountId = req.held ? "" : (placement.mountId ?? "");
                accepted.parentSpawnId = req.held ? "" : (placement.parentSpawnId ?? "");
                accepted.parentUnitId = req.held ? "" : (placement.parentUnitId ?? "");

                _ = Task.Run(() => ExecuteCreateUnitAsync(
                    accepted.requestId,
                    unitId,
                    effectiveDefinitionId,
                    effectiveSpawnId,
                    req.family,
                    effectiveProvision,
                    req.autoGateConfig,
                    req.held,
                    req.heldBy,
                    placement,
                    baseTopic,
                    req.idempotencyKey,
                    rawBody));

                return Task.FromResult(new ZonioControlOutcome { StatusCode = 202, Response = accepted });
            }
        }
    }

    public Task<ZonioControlOutcome> RemoveUnitAsync(string unitId, string rawBody, string? hwTokenHeader, CancellationToken ct)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawBody) ? "{}" : rawBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                return Task.FromResult(Fail(400, "invalid-json", "Request body must be a JSON object."));
            }
        }
        catch (JsonException ex)
        {
            return Task.FromResult(Fail(400, "invalid-json", ex.Message));
        }

        using (doc)
        {
            ZonioControlOutcome? secErr = ValidateSecurity(doc.RootElement, hwTokenHeader);
            if (secErr != null)
            {
                return Task.FromResult(secErr);
            }

            ZonioCapabilities caps = _registry.GetCapabilities();
            if (!caps.canAssemble)
            {
                return Task.FromResult(Fail(501, "write-upstream-readonly", "Zonio upstream is read-only or offline (capabilities.canAssemble == false)."));
            }

            ZonioRemoveUnitRequest? req;
            try
            {
                req = JsonSerializer.Deserialize<ZonioRemoveUnitRequest>(string.IsNullOrWhiteSpace(rawBody) ? "{}" : rawBody, WorkshopProtocol.JsonOptions);
            }
            catch (JsonException ex)
            {
                return Task.FromResult(Fail(400, "invalid-json", ex.Message));
            }

            if (req == null || string.IsNullOrWhiteSpace(req.idempotencyKey) || !IdempotencyKeyRegex.IsMatch(req.idempotencyKey))
            {
                return Task.FromResult(Fail(400, "invalid-idempotency-key", "idempotencyKey must match ^[A-Za-z0-9_.:-]{1,128}$."));
            }

            string reqHash = ZonioRequestStore.ComputeCanonicalSha256(
                JsonSerializer.Serialize(new { unitId, body = doc.RootElement }, WorkshopProtocol.JsonOptions));

            if (_store.TryGetByIdempotencyKey(req.idempotencyKey, reqHash, out ZonioAssemblyRequestResponse? replay, out bool hashMismatch))
            {
                if (hashMismatch)
                {
                    return Task.FromResult(Fail(409, "idempotency-key-mismatch", $"idempotencyKey '{req.idempotencyKey}' was already used with a different payload."));
                }
                return Task.FromResult(new ZonioControlOutcome { StatusCode = 200, Response = replay });
            }

            string currentRunId = _registry.GetCurrentRunId();
            if (!string.IsNullOrWhiteSpace(req.expectedRunId) && !string.Equals(req.expectedRunId, currentRunId, StringComparison.Ordinal))
            {
                return Task.FromResult(Fail(409, "run-mismatch", $"expectedRunId '{req.expectedRunId}' does not match current runId '{currentRunId}'."));
            }

            ZonioUnitDescriptor? unit = _registry.FindUnit(unitId);
            if (unit == null || string.Equals(unit.lifecycleState, "removed", StringComparison.Ordinal))
            {
                return Task.FromResult(Fail(404, "unit-not-found", $"Active unit '{unitId}' was not found."));
            }
            if (!string.IsNullOrWhiteSpace(unit.generation)
                && !string.IsNullOrWhiteSpace(currentRunId)
                && !string.Equals(unit.generation, currentRunId, StringComparison.Ordinal))
            {
                return Task.FromResult(Fail(409, "stale-generation", $"Unit '{unitId}' belongs to generation '{unit.generation}' (current '{currentRunId}')."));
            }

            string nowUtc = WorkshopProtocol.FormatUtc(_clock.UtcNow);
            ZonioAssemblyRequestResponse accepted = _store.CreateAcceptedRequest(
                reqHash,
                "remove-unit",
                unitId,
                currentRunId,
                req.idempotencyKey,
                unit.family,
                unit.placement,
                nowUtc);

            _ = Task.Run(() => ExecuteRemoveUnitAsync(accepted.requestId, unit));
            return Task.FromResult(new ZonioControlOutcome { StatusCode = 202, Response = accepted });
        }
    }

    public Task<ZonioControlOutcome> MutatePlacementAsync(string unitId, string rawBody, string? hwTokenHeader, CancellationToken ct)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawBody) ? "{}" : rawBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                return Task.FromResult(Fail(400, "invalid-json", "Request body must be a JSON object."));
            }
        }
        catch (JsonException ex)
        {
            return Task.FromResult(Fail(400, "invalid-json", ex.Message));
        }

        using (doc)
        {
            ZonioControlOutcome? secErr = ValidateSecurity(doc.RootElement, hwTokenHeader);
            if (secErr != null)
            {
                return Task.FromResult(secErr);
            }

            if (!_registry.GetCapabilities().canAssemble)
            {
                return Task.FromResult(Fail(501, "write-upstream-readonly", "Zonio upstream is read-only or offline (capabilities.canAssemble == false)."));
            }

            ZonioUnitPlacementMutationRequest? req;
            try
            {
                req = JsonSerializer.Deserialize<ZonioUnitPlacementMutationRequest>(rawBody, WorkshopProtocol.JsonOptions);
            }
            catch (JsonException ex)
            {
                return Task.FromResult(Fail(400, "invalid-json", ex.Message));
            }

            if (req == null || string.IsNullOrWhiteSpace(req.idempotencyKey) || !IdempotencyKeyRegex.IsMatch(req.idempotencyKey))
            {
                return Task.FromResult(Fail(400, "invalid-idempotency-key", "idempotencyKey must match ^[A-Za-z0-9_.:-]{1,128}$."));
            }

            string reqHash = ZonioRequestStore.ComputeCanonicalSha256(
                JsonSerializer.Serialize(new { unitId, body = doc.RootElement }, WorkshopProtocol.JsonOptions));

            lock (_idempotencyPlacementGate)
            {
                if (_store.TryGetByIdempotencyKey(req.idempotencyKey, reqHash, out ZonioAssemblyRequestResponse? replay, out bool hashMismatch))
                {
                    if (hashMismatch)
                    {
                        return Task.FromResult(Fail(409, "idempotency-key-mismatch", $"idempotencyKey '{req.idempotencyKey}' was already used with a different payload."));
                    }
                    return Task.FromResult(new ZonioControlOutcome { StatusCode = 200, Response = replay });
                }

                string currentRunId = _registry.GetCurrentRunId();
                if (!string.IsNullOrWhiteSpace(req.expectedRunId) && !string.Equals(req.expectedRunId, currentRunId, StringComparison.Ordinal))
                {
                    return Task.FromResult(Fail(409, "run-mismatch", $"expectedRunId '{req.expectedRunId}' does not match current runId '{currentRunId}'."));
                }

                ZonioUnitDescriptor? unit = _registry.FindUnit(unitId);
                if (unit == null || string.Equals(unit.lifecycleState, "removed", StringComparison.Ordinal))
                {
                    return Task.FromResult(Fail(404, "unit-not-found", $"Active unit '{unitId}' was not found."));
                }

                if (!string.IsNullOrWhiteSpace(unit.generation)
                    && !string.IsNullOrWhiteSpace(currentRunId)
                    && !string.Equals(unit.generation, currentRunId, StringComparison.Ordinal))
                {
                    return Task.FromResult(Fail(409, "stale-generation", $"Unit '{unitId}' belongs to generation '{unit.generation}' (current '{currentRunId}')."));
                }

                if (!string.IsNullOrWhiteSpace(req.expectedGeneration)
                    && !string.Equals(req.expectedGeneration, unit.generation, StringComparison.Ordinal))
                {
                    return Task.FromResult(Fail(409, "generation-mismatch", $"expectedGeneration '{req.expectedGeneration}' does not match unit generation '{unit.generation}'."));
                }

                if (req.expectedRevision > 0 && req.expectedRevision != unit.revision)
                {
                    return Task.FromResult(Fail(409, "revision-mismatch", $"expectedRevision {req.expectedRevision} does not match unit revision {unit.revision}."));
                }

                string op = (req.operation ?? "").Trim().ToLowerInvariant();
                ZonioUnitPlacement? effectivePlacement = req.placement;
                bool isAnchorOrOpeningTarget = req.placement != null && (
                    string.Equals(req.placement.targetKind, "anchor", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(req.placement.targetKind, "opening", StringComparison.OrdinalIgnoreCase)
                    || !string.IsNullOrWhiteSpace(req.placement.mountId)
                    || !string.IsNullOrWhiteSpace(req.placement.openingId));
                bool isHeldBlindToSlot = string.Equals(unit.family, "blind", StringComparison.OrdinalIgnoreCase)
                    && (string.Equals(op, "place", StringComparison.Ordinal) || string.Equals(op, "move", StringComparison.Ordinal));
                bool hasReleaseRestorePlacement = string.Equals(op, "release-hold", StringComparison.Ordinal)
                    && req.placement != null
                    && (!string.IsNullOrWhiteSpace(req.placement.slotId) || !string.IsNullOrWhiteSpace(req.placement.mountId));

                if (string.Equals(op, "place", StringComparison.Ordinal)
                    || string.Equals(op, "move", StringComparison.Ordinal)
                    || hasReleaseRestorePlacement)
                {
                    ZonioUnitPlacement placement = req.placement ?? new ZonioUnitPlacement();
                    if (isAnchorOrOpeningTarget || isHeldBlindToSlot)
                    {
                        if (!_registry.MountService.TryValidateUnitAnchorMount(
                            unit.family,
                            placement,
                            unitId,
                            _registry.GetActiveUnitsSnapshot(),
                            out ZonioUnitPlacement resolvedAnchorPlacement,
                            out int aStatus,
                            out string aCode,
                            out string aMsg))
                        {
                            return Task.FromResult(Fail(aStatus, aCode, aMsg));
                        }
                        effectivePlacement = resolvedAnchorPlacement;
                    }
                    else
                    {
                        if (string.IsNullOrWhiteSpace(placement.buildingId) || !_buildings.TryGetValue(placement.buildingId, out BuildingDef? building))
                        {
                            return Task.FromResult(Fail(404, "building-not-found", $"Unknown buildingId '{placement.buildingId}'."));
                        }
                        if (placement.floorIndex < 0 || placement.floorIndex >= building.floors.Length)
                        {
                            return Task.FromResult(Fail(404, "floor-not-found", $"Floor index {placement.floorIndex} is out of range for '{placement.buildingId}'."));
                        }
                        if (string.IsNullOrWhiteSpace(placement.slotId))
                        {
                            return Task.FromResult(Fail(422, "missing-slot", "placement.slotId must not be empty."));
                        }
                        FloorDef floor = building.floors[placement.floorIndex];
                        bool slotExists = floor.slots != null && Array.Exists(floor.slots, s => string.Equals(s.id, placement.slotId, StringComparison.Ordinal));
                        if (!slotExists)
                        {
                            return Task.FromResult(Fail(422, "slot-not-found", $"Unknown slotId '{placement.slotId}' on floor {placement.floorIndex}."));
                        }
                        if (_registry.HasActiveSlotCollision(placement.buildingId, placement.floorIndex, placement.slotId, excludeUnitId: unitId))
                        {
                            return Task.FromResult(Fail(409, "slot-occupied", $"Slot '{placement.slotId}' on floor {placement.floorIndex} is already occupied."));
                        }
                    }
                }

                string nowUtc = WorkshopProtocol.FormatUtc(_clock.UtcNow);
                if (!_registry.TryMutatePlacement(unitId, op, effectivePlacement, req.heldBy, nowUtc, out ZonioUnitDescriptor? updated, out int errStatus, out string errCode, out string errMsg))
                {
                    return Task.FromResult(Fail(errStatus, errCode, errMsg));
                }

                ZonioUnitDescriptor effectiveUnit = updated ?? unit;
                ZonioAssemblyRequestResponse resp = _store.CreateAcceptedRequest(
                    reqHash,
                    "placement-" + op,
                    unitId,
                    currentRunId,
                    req.idempotencyKey,
                    unit.family,
                    effectiveUnit.placement,
                    nowUtc);
                ZonioAssemblyRequestResponse? confirmed = _store.UpdateRequest(resp.requestId, r =>
                {
                    r.simInstanceId = effectiveUnit.simInstanceId ?? "";
                    ApplyPlacementIdentity(r.response, effectiveUnit);
                }, nowUtc);
                if (confirmed == null)
                {
                    ApplyPlacementIdentity(resp, effectiveUnit);
                    confirmed = resp;
                }
                return Task.FromResult(new ZonioControlOutcome { StatusCode = 200, Response = confirmed });
            }
        }
    }

    private static void ApplyPlacementIdentity(ZonioAssemblyRequestResponse target, ZonioUnitDescriptor unit)
    {
        target.status = "confirmed";
        target.simInstanceId = unit.simInstanceId ?? "";
        target.spawnId = unit.spawnId ?? "";
        target.definitionId = unit.definitionId ?? "";
        target.sessionId = string.IsNullOrWhiteSpace(unit.sessionId) ? "default" : unit.sessionId;
        target.generation = unit.generation ?? "";
        target.revision = unit.revision;
        target.openingId = unit.openingId ?? "";
        target.mountId = unit.mountId ?? "";
        target.parentSpawnId = unit.parentSpawnId ?? "";
        target.parentUnitId = unit.parentUnitId ?? "";
    }

    // POST /v0/zonio/units/{unitId}/control {idempotencyKey, command} -> upstream /ai/v1/control {action:"fw.control", instanceId, command} (WI-064).
    // Synchronous: 200 means the upstream accepted the command; the physical effect is observed in the unit's telemetry, not in this answer.
    public async Task<ZonioControlOutcome> ControlUnitAsync(string unitId, string rawBody, string? hwTokenHeader, CancellationToken ct)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(rawBody) ? "{}" : rawBody);
        }
        catch (JsonException ex)
        {
            return Fail(400, "invalid-json", ex.Message);
        }

        using (doc)
        {
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return Fail(400, "invalid-json", "Request body must be a JSON object.");
            }
            ZonioControlOutcome? secErr = ValidateSecurity(doc.RootElement, hwTokenHeader);
            if (secErr != null)
            {
                return secErr;
            }
            if (!_registry.GetCapabilities().canAssemble)
            {
                return Fail(501, "write-upstream-readonly", "Zonio upstream is read-only or offline (capabilities.canAssemble == false).");
            }

            ZonioUnitControlRequest? req;
            try
            {
                req = JsonSerializer.Deserialize<ZonioUnitControlRequest>(doc.RootElement.GetRawText(), WorkshopProtocol.JsonOptions);
            }
            catch (JsonException ex)
            {
                return Fail(400, "invalid-json", ex.Message);
            }
            if (req == null || string.IsNullOrWhiteSpace(req.idempotencyKey) || !IdempotencyKeyRegex.IsMatch(req.idempotencyKey))
            {
                return Fail(400, "invalid-idempotency-key", "idempotencyKey must match ^[A-Za-z0-9_.:-]{1,128}$.");
            }
            string command = (req.command ?? "").Trim();
            if (!ControlCommandRegex.IsMatch(command))
            {
                return Fail(400, "invalid-command", "command must match ^[A-Za-z0-9][A-Za-z0-9 ._:+-]{0,63}$ (e.g. \"button press\", \"bme temp 25.5\").");
            }

            string reqHash = ZonioRequestStore.ComputeCanonicalSha256(
                JsonSerializer.Serialize(new { unitId, command }, WorkshopProtocol.JsonOptions));
            lock (_controlGate)
            {
                if (_controlByKey.TryGetValue(req.idempotencyKey, out var prev))
                {
                    if (!string.Equals(prev.Hash, reqHash, StringComparison.Ordinal))
                    {
                        return Fail(409, "idempotency-key-mismatch", $"idempotencyKey '{req.idempotencyKey}' was already used with a different payload.");
                    }
                    ZonioUnitControlResponse replay = CloneControlResponse(prev.Response);
                    replay.replayed = true;
                    return new ZonioControlOutcome { StatusCode = 200, ControlResponse = replay };
                }
            }

            string currentRunId = _registry.GetCurrentRunId();
            if (!string.IsNullOrWhiteSpace(req.expectedRunId) && !string.Equals(req.expectedRunId, currentRunId, StringComparison.Ordinal))
            {
                return Fail(409, "run-mismatch", $"expectedRunId '{req.expectedRunId}' does not match current runId '{currentRunId}'.");
            }
            ZonioUnitDescriptor? unit = _registry.FindUnit(unitId);
            if (unit == null || string.Equals(unit.lifecycleState, "removed", StringComparison.Ordinal))
            {
                return Fail(404, "unit-not-found", $"Active unit '{unitId}' was not found.");
            }
            if (string.IsNullOrWhiteSpace(unit.simInstanceId))
            {
                return Fail(409, "unit-not-bound", $"Unit '{unitId}' has no simInstanceId yet (still reserved).");
            }
            if (!string.IsNullOrWhiteSpace(unit.generation)
                && !string.IsNullOrWhiteSpace(currentRunId)
                && !string.Equals(unit.generation, currentRunId, StringComparison.Ordinal))
            {
                return Fail(409, "stale-generation", $"Unit '{unitId}' belongs to generation '{unit.generation}' (current '{currentRunId}').");
            }

            int status;
            try
            {
                (status, JsonDocument? upstreamDoc) = await PostControlAsync(
                    GetApiBase(),
                    new { action = "fw.control", instanceId = unit.simInstanceId, command, idempotencyKey = req.idempotencyKey },
                    ct);
                upstreamDoc?.Dispose();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
            {
                return Fail(502, "upstream-unreachable", "fw.control could not reach the Zonio upstream: " + ex.Message);
            }
            if (status < 200 || status >= 300)
            {
                return Fail(status == 404 ? 404 : 502, "fw-control-failed", $"Upstream fw.control for instance '{unit.simInstanceId}' failed (HTTP {status}).");
            }

            var response = new ZonioUnitControlResponse
            {
                protocol = WorkshopProtocol.Version,
                runId = currentRunId,
                unitId = unit.unitId,
                simInstanceId = unit.simInstanceId,
                command = command,
                idempotencyKey = req.idempotencyKey,
                status = "sent",
                replayed = false,
                sentUtc = WorkshopProtocol.FormatUtc(_clock.UtcNow)
            };
            lock (_controlGate)
            {
                _controlByKey[req.idempotencyKey] = (reqHash, response);
                _controlKeyOrder.Enqueue(req.idempotencyKey);
                while (_controlKeyOrder.Count > MaxRememberedControls)
                {
                    _controlByKey.Remove(_controlKeyOrder.Dequeue());
                }
            }
            return new ZonioControlOutcome { StatusCode = 200, ControlResponse = CloneControlResponse(response) };
        }
    }

    private static ZonioUnitControlResponse CloneControlResponse(ZonioUnitControlResponse r) => new()
    {
        protocol = r.protocol,
        runId = r.runId,
        unitId = r.unitId,
        simInstanceId = r.simInstanceId,
        command = r.command,
        idempotencyKey = r.idempotencyKey,
        status = r.status,
        replayed = r.replayed,
        sentUtc = r.sentUtc
    };

    public Task<ZonioControlOutcome> LinkAsync(string rawBody, string? hwTokenHeader, CancellationToken ct)
    {
        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                doc.Dispose();
                return Task.FromResult(Fail(400, "invalid-json", "Request body must be a JSON object."));
            }
        }
        catch (JsonException ex)
        {
            return Task.FromResult(Fail(400, "invalid-json", ex.Message));
        }

        using (doc)
        {
            ZonioControlOutcome? secErr = ValidateSecurity(doc.RootElement, hwTokenHeader);
            if (secErr != null)
            {
                return Task.FromResult(secErr);
            }

            ZonioCapabilities caps = _registry.GetCapabilities();
            if (!caps.canAssemble)
            {
                return Task.FromResult(Fail(501, "write-upstream-readonly", "Zonio upstream is read-only or offline (capabilities.canAssemble == false)."));
            }

            ZonioLinkRequest? req;
            try
            {
                req = JsonSerializer.Deserialize<ZonioLinkRequest>(rawBody, WorkshopProtocol.JsonOptions);
            }
            catch (JsonException ex)
            {
                return Task.FromResult(Fail(400, "invalid-json", ex.Message));
            }

            if (req == null || string.IsNullOrWhiteSpace(req.idempotencyKey) || !IdempotencyKeyRegex.IsMatch(req.idempotencyKey))
            {
                return Task.FromResult(Fail(400, "invalid-idempotency-key", "idempotencyKey must match ^[A-Za-z0-9_.:-]{1,128}$."));
            }

            string reqHash = ZonioRequestStore.ComputeCanonicalSha256(rawBody);
            if (_store.TryGetByIdempotencyKey(req.idempotencyKey, reqHash, out ZonioAssemblyRequestResponse? replay, out bool hashMismatch))
            {
                if (hashMismatch)
                {
                    return Task.FromResult(Fail(409, "idempotency-key-mismatch", $"idempotencyKey '{req.idempotencyKey}' was already used with a different payload."));
                }
                return Task.FromResult(new ZonioControlOutcome { StatusCode = 200, Response = replay });
            }

            string currentRunId = _registry.GetCurrentRunId();
            if (!string.IsNullOrWhiteSpace(req.expectedRunId) && !string.Equals(req.expectedRunId, currentRunId, StringComparison.Ordinal))
            {
                return Task.FromResult(Fail(409, "run-mismatch", $"expectedRunId '{req.expectedRunId}' does not match current runId '{currentRunId}'."));
            }

            string operation = string.IsNullOrWhiteSpace(req.operation) ? "create" : req.operation;
            if (!string.Equals(operation, "create", StringComparison.Ordinal)
                && !string.Equals(operation, "remove", StringComparison.Ordinal))
            {
                return Task.FromResult(Fail(422, "unsupported-link-operation", $"Unsupported link operation '{operation}'."));
            }

            ZonioUnitLinkDef? existingLink = null;
            if (string.Equals(operation, "remove", StringComparison.Ordinal))
            {
                if (!caps.canLinkHttp)
                {
                    return Task.FromResult(Fail(501, "link-http-unsupported", "Direct HTTP LinkBridge actions are not supported by upstream (capabilities.canLinkHttp == false)."));
                }
                existingLink = string.IsNullOrWhiteSpace(req.linkId) ? null : _registry.FindLink(req.linkId);
                if (existingLink == null)
                {
                    return Task.FromResult(Fail(404, "link-not-found", $"Unknown linkId '{req.linkId}'."));
                }
                bool explicitWrongKind = doc.RootElement.TryGetProperty("kind", out _)
                    && !string.Equals(req.kind, "link_bridge", StringComparison.Ordinal);
                if (explicitWrongKind || !string.Equals(existingLink.kind, "link_bridge", StringComparison.Ordinal))
                {
                    return Task.FromResult(Fail(422, "unsupported-link-kind", $"Only link_bridge supports link removal (got request kind '{req.kind}', link kind '{existingLink.kind}')."));
                }
            }
            else
            {
                if (!string.IsNullOrEmpty(req.outputPlain) && req.outputPlain.Length > 96)
                {
                    return Task.FromResult(Fail(400, "invalid-output-plain", "outputPlain must be at most 96 characters."));
                }

                if (string.Equals(req.kind, "link_bridge", StringComparison.Ordinal))
                {
                    if (!caps.canLinkHttp)
                    {
                        return Task.FromResult(Fail(501, "link-http-unsupported", "Direct HTTP LinkBridge actions are not supported by upstream (capabilities.canLinkHttp == false)."));
                    }
                    if (string.IsNullOrWhiteSpace(req.sourceUnitId) || _registry.FindUnit(req.sourceUnitId) == null)
                    {
                        return Task.FromResult(Fail(404, "unit-not-found", $"Unknown sourceUnitId '{req.sourceUnitId}'."));
                    }
                    if (string.IsNullOrWhiteSpace(req.targetUnitId) || _registry.FindUnit(req.targetUnitId) == null)
                    {
                        return Task.FromResult(Fail(404, "unit-not-found", $"Unknown targetUnitId '{req.targetUnitId}'."));
                    }
                }
                else if (string.Equals(req.kind, "home_binding", StringComparison.Ordinal))
                {
                    if (!caps.canLinkHome)
                    {
                        return Task.FromResult(Fail(501, "link-home-unsupported", "HomeBridge is not configured on upstream (capabilities.canLinkHome == false)."));
                    }
                    if (string.IsNullOrWhiteSpace(req.sourceUnitId) || _registry.FindUnit(req.sourceUnitId) == null)
                    {
                        return Task.FromResult(Fail(404, "unit-not-found", $"Unknown sourceUnitId '{req.sourceUnitId}'."));
                    }
                }
                else
                {
                    return Task.FromResult(Fail(422, "unsupported-link-kind", $"Unsupported link kind '{req.kind}'."));
                }
            }

            string nowUtc = WorkshopProtocol.FormatUtc(_clock.UtcNow);
            string acceptedOp = string.Equals(operation, "remove", StringComparison.Ordinal) ? "unlink" : "link";
            string acceptedUnitId = string.Equals(operation, "remove", StringComparison.Ordinal)
                ? (existingLink?.sourceUnitId ?? "")
                : (req.sourceUnitId ?? "");
            string acceptedFamily = string.Equals(operation, "remove", StringComparison.Ordinal)
                ? "link_bridge"
                : req.kind;
            ZonioAssemblyRequestResponse accepted = _store.CreateAcceptedRequest(
                reqHash,
                acceptedOp,
                acceptedUnitId,
                currentRunId,
                req.idempotencyKey,
                acceptedFamily,
                null,
                nowUtc);

            _ = Task.Run(() => ExecuteLinkAsync(accepted.requestId, req, operation));
            return Task.FromResult(new ZonioControlOutcome { StatusCode = 202, Response = accepted });
        }
    }

    private async Task ExecuteCreateUnitAsync(
        string requestId,
        string unitId,
        string definitionId,
        string spawnId,
        string family,
        bool provision,
        bool autoGateConfig,
        bool held,
        string heldBy,
        ZonioUnitPlacement placement,
        string baseTopic,
        string idempotencyKey,
        string rawBody)
    {
        CancellationToken ct = _cts.Token;
        string apiBase = GetApiBase();

        try
        {
            await UpdateAndBroadcastStatusAsync(requestId, r => r.response.status = "pending", ct);

            if (provision && !string.Equals(family, "configgate", StringComparison.Ordinal))
            {
                bool hasConfigGate = false;
                using (JsonDocument? snap = await TryGetJsonAsync($"{apiBase}/snapshot", ct))
                {
                    if (snap != null && HasRunningConfigGate(snap.RootElement))
                    {
                        hasConfigGate = true;
                    }
                }

                if (!hasConfigGate)
                {
                    (int gateStatus, JsonDocument? gateMountDoc) = await PostControlAsync(apiBase, new { action = "fw.mount", family = "configgate", provision = true }, ct);
                    using (gateMountDoc)
                    {
                        if (gateStatus < 200 || gateStatus >= 300 || gateMountDoc == null)
                        {
                            await RejectRequestAsync(requestId, "configgate-mount-failed", $"Failed to mount configgate (HTTP {gateStatus}).", ct);
                            return;
                        }
                        string gateInstId = GetString(gateMountDoc.RootElement, "instanceId");
                        int scStatus = await PostGateSelfConfigWithRetryAsync(apiBase, gateInstId, ct);
                        if (scStatus < 200 || scStatus >= 300)
                        {
                            await RejectRequestAsync(requestId, "configgate-selfconfig-failed", $"gate.selfconfig failed (HTTP {scStatus}).", ct);
                            return;
                        }
                        await WaitForConfigGateMqttReadyAsync(gateInstId, ct);
                    }
                }
            }

            string simInstanceId = "";
            bool mountReserved = false;
            try
            {
                _registry.BeginMountReservation(requestId, family);
                mountReserved = true;

                (int mountStatus, JsonDocument? mountDoc) = await PostControlAsync(apiBase, new { action = "fw.mount", family, provision }, ct);
                using (mountDoc)
                {
                    if (mountStatus < 200 || mountStatus >= 300 || mountDoc == null)
                    {
                        string err = mountDoc != null ? GetString(mountDoc.RootElement, "error") : "";
                        await RejectRequestAsync(requestId, "fw-mount-failed", string.IsNullOrWhiteSpace(err) ? $"fw.mount failed (HTTP {mountStatus})." : err, ct);
                        return;
                    }
                    simInstanceId = GetString(mountDoc.RootElement, "instanceId");
                }

                _registry.BindMountInstanceReservation(requestId, simInstanceId);

                await UpdateAndBroadcastStatusAsync(requestId, r =>
                {
                    r.simInstanceId = simInstanceId;
                    r.response.simInstanceId = simInstanceId;
                }, ct);

                if (provision && autoGateConfig && !string.Equals(family, "configgate", StringComparison.Ordinal))
                {
                    string effectiveBaseTopic = !string.IsNullOrWhiteSpace(baseTopic)
                        ? baseTopic
                        : $"zonio/sim/fw_twin/workshop/{unitId}";

                    string? foundMac = await WaitForPendingGateMacAsync(apiBase, ct);
                    if (string.IsNullOrWhiteSpace(foundMac))
                    {
                        await RejectRequestAsync(requestId, "gate-pending-timeout", "Timed out waiting for unit in /gate/pending.", ct);
                        return;
                    }

                    if (!foundMac.StartsWith(SimUnitMacPrefix, StringComparison.OrdinalIgnoreCase))
                    {
                        await RejectRequestAsync(requestId, "real-hardware-forbidden", $"Refused non-sandbox MAC '{foundMac}'.", ct);
                        return;
                    }

                    object configPayload = BuildGateConfigPayload(rawBody, effectiveBaseTopic);
                    (int cfgStatus, JsonDocument? cfgDoc) = await PostControlAsync(apiBase, new
                    {
                        action = "gate.configcmd",
                        mac = foundMac,
                        config = configPayload
                    }, ct);
                    cfgDoc?.Dispose();
                    if (cfgStatus < 200 || cfgStatus >= 300)
                    {
                        await RejectRequestAsync(requestId, "gate-configcmd-failed", $"gate.configcmd failed (HTTP {cfgStatus}).", ct);
                        return;
                    }

                    bool provisioned = await WaitForProvisionedConfirmAsync(apiBase, foundMac, simInstanceId, effectiveBaseTopic, ct);
                    if (!provisioned)
                    {
                        await RejectRequestAsync(requestId, "gate-config-timeout", "Timed out waiting for Gate config success.", ct);
                        return;
                    }
                }
                else
                {
                    bool appeared = await WaitForInstanceInSnapshotAsync(apiBase, simInstanceId, ct);
                    if (!appeared)
                    {
                        await RejectRequestAsync(requestId, "snapshot-confirm-timeout", "Timed out waiting for instance in snapshot.", ct);
                        return;
                    }
                }

                string nowUtc = WorkshopProtocol.FormatUtc(_clock.UtcNow);
                _registry.RegisterUnityUnitReservation(
                    unitId,
                    simInstanceId,
                    family,
                    provision,
                    baseTopic,
                    placement,
                    idempotencyKey,
                    nowUtc,
                    definitionId,
                    spawnId,
                    held,
                    heldBy);
                ZonioUnitDescriptor? createdUnit = _registry.FindUnit(unitId);
                await UpdateAndBroadcastStatusAsync(requestId, r =>
                {
                    r.simInstanceId = simInstanceId;
                    r.response.simInstanceId = simInstanceId;
                    r.response.spawnId = createdUnit?.spawnId ?? spawnId;
                    r.response.definitionId = createdUnit?.definitionId ?? definitionId;
                    r.response.sessionId = "default";
                    r.response.generation = createdUnit?.generation ?? _registry.GetCurrentRunId();
                    r.response.revision = createdUnit?.revision ?? 1;
                    r.response.openingId = createdUnit?.openingId ?? "";
                    r.response.mountId = createdUnit?.mountId ?? "";
                    r.response.parentSpawnId = createdUnit?.parentSpawnId ?? "";
                    r.response.parentUnitId = createdUnit?.parentUnitId ?? "";
                    r.response.status = "confirmed";
                }, ct);
            }
            finally
            {
                if (mountReserved)
                {
                    _registry.ReleaseMountReservation(requestId, simInstanceId);
                }
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            await RejectRequestAsync(requestId, "control-error", ex.Message, ct);
        }
    }

    private async Task ExecuteRemoveUnitAsync(string requestId, ZonioUnitDescriptor unit)
    {
        CancellationToken ct = _cts.Token;
        string apiBase = GetApiBase();

        try
        {
            await UpdateAndBroadcastStatusAsync(requestId, r =>
            {
                r.simInstanceId = unit.simInstanceId;
                r.response.simInstanceId = unit.simInstanceId;
                r.response.status = "pending";
            }, ct);

            if (!string.IsNullOrWhiteSpace(unit.simInstanceId))
            {
                (int status, JsonDocument? doc) = await PostControlAsync(apiBase, new { action = "fw.stop", instanceId = unit.simInstanceId }, ct);
                doc?.Dispose();
                if (status < 200 || status >= 300)
                {
                    await RejectRequestAsync(requestId, "fw-stop-failed", $"fw.stop failed (HTTP {status}).", ct);
                    return;
                }
            }

            _registry.MarkUnitRemovedLocally(unit.unitId, WorkshopProtocol.FormatUtc(_clock.UtcNow));
            await UpdateAndBroadcastStatusAsync(requestId, r => r.response.status = "confirmed", ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            await RejectRequestAsync(requestId, "control-error", ex.Message, ct);
        }
    }

    private async Task ExecuteLinkAsync(string requestId, ZonioLinkRequest req, string operation)
    {
        CancellationToken ct = _cts.Token;
        string apiBase = GetApiBase();

        try
        {
            await UpdateAndBroadcastStatusAsync(requestId, r => r.response.status = "pending", ct);

            if (string.Equals(operation, "remove", StringComparison.Ordinal))
            {
                (int removeStatus, JsonDocument? removeDoc) = await PostControlAsync(apiBase, new
                {
                    action = "link.remove",
                    linkId = req.linkId
                }, ct);
                removeDoc?.Dispose();
                if (removeStatus < 200 || removeStatus >= 300)
                {
                    await RejectRequestAsync(requestId, "link-remove-failed", $"link.remove failed (HTTP {removeStatus}).", ct);
                    return;
                }

                _registry.RemoveLink(req.linkId, WorkshopProtocol.FormatUtc(_clock.UtcNow));
                await UpdateAndBroadcastStatusAsync(requestId, r => r.response.status = "confirmed", ct);
                return;
            }

            ZonioUnitDescriptor? src = _registry.FindUnit(req.sourceUnitId);
            if (src == null)
            {
                await RejectRequestAsync(requestId, "unit-not-found", $"Unknown sourceUnitId '{req.sourceUnitId}'.", ct);
                return;
            }

            if (string.Equals(req.kind, "link_bridge", StringComparison.Ordinal))
            {
                ZonioUnitDescriptor? dst = _registry.FindUnit(req.targetUnitId);
                if (dst == null)
                {
                    await RejectRequestAsync(requestId, "unit-not-found", $"Unknown targetUnitId '{req.targetUnitId}'.", ct);
                    return;
                }
                if (string.IsNullOrWhiteSpace(src.simInstanceId) || string.IsNullOrWhiteSpace(dst.simInstanceId))
                {
                    await RejectRequestAsync(requestId, "unit-not-ready", "Both source and target units must have a non-empty simInstanceId for link_bridge.", ct);
                    return;
                }

                string trigger = string.IsNullOrWhiteSpace(req.trigger) ? "presence" : req.trigger;
                string targetSuffix = string.IsNullOrWhiteSpace(req.targetSuffix) ? trigger : req.targetSuffix;
                string? matchPlain = string.IsNullOrEmpty(req.matchPlain) ? null : req.matchPlain;
                string? outputPlain = string.IsNullOrEmpty(req.outputPlain) ? null : req.outputPlain;
                (int linkStatus, JsonDocument? linkDoc) = await PostControlAsync(apiBase, new
                {
                    action = "link.create",
                    sourceInstanceId = src.simInstanceId,
                    targetInstanceId = dst.simInstanceId,
                    trigger,
                    targetSuffix,
                    matchPlain,
                    outputPlain,
                    idempotencyKey = req.idempotencyKey
                }, ct);

                string linkId = "";
                using (linkDoc)
                {
                    if (linkDoc != null)
                    {
                        if (linkDoc.RootElement.TryGetProperty("link", out JsonElement linkEl) && linkEl.ValueKind == JsonValueKind.Object)
                        {
                            linkId = GetString(linkEl, "linkId");
                        }
                        if (string.IsNullOrWhiteSpace(linkId))
                        {
                            linkId = GetString(linkDoc.RootElement, "linkId");
                        }
                    }
                }

                if (linkStatus < 200 || linkStatus >= 300 || string.IsNullOrWhiteSpace(linkId))
                {
                    await RejectRequestAsync(requestId, "link-create-failed", $"link.create failed (HTTP {linkStatus}).", ct);
                    return;
                }

                _registry.RegisterLink(new ZonioUnitLinkDef
                {
                    linkId = linkId,
                    kind = "link_bridge",
                    sourceUnitId = src.unitId,
                    targetUnitId = dst.unitId,
                    trigger = trigger,
                    targetSuffix = targetSuffix,
                    configKey = req.configKey ?? "",
                    state = "active",
                    reason = "",
                    matchPlain = req.matchPlain ?? "",
                    outputPlain = req.outputPlain ?? ""
                }, WorkshopProtocol.FormatUtc(_clock.UtcNow));
            }
            else if (string.Equals(req.kind, "home_binding", StringComparison.Ordinal))
            {
                string homeUnitId = string.IsNullOrWhiteSpace(req.homeUnitId) ? src.homeUnitId : req.homeUnitId;
                (int bindStatus, JsonDocument? bindDoc) = await PostControlAsync(apiBase, new
                {
                    action = "home.bind",
                    unitId = homeUnitId,
                    instanceId = src.simInstanceId
                }, ct);
                bindDoc?.Dispose();
                if (bindStatus < 200 || bindStatus >= 300)
                {
                    await RejectRequestAsync(requestId, "home-bind-failed", $"home.bind failed (HTTP {bindStatus}).", ct);
                    return;
                }

                (int syncStatus, JsonDocument? syncDoc) = await PostControlAsync(apiBase, new { action = "home.links.sync" }, ct);
                syncDoc?.Dispose();
                if (syncStatus < 200 || syncStatus >= 300)
                {
                    await RejectRequestAsync(requestId, "home-links-sync-failed", $"home.links.sync failed (HTTP {syncStatus}).", ct);
                    return;
                }
            }

            await UpdateAndBroadcastStatusAsync(requestId, r => r.response.status = "confirmed", ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            await RejectRequestAsync(requestId, "control-error", ex.Message, ct);
        }
    }

    private async Task<int> PostGateSelfConfigWithRetryAsync(string apiBase, string gateInstId, CancellationToken ct)
    {
        int timeoutMs = Math.Min(10000, ProvisioningTimeoutMs);
        const int retryDelayMs = 200;
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        int lastStatus = 0;

        while (!ct.IsCancellationRequested)
        {
            (int scStatus, JsonDocument? scDoc) = await PostControlAsync(apiBase, new { action = "gate.selfconfig", instance = gateInstId }, ct);
            scDoc?.Dispose();
            lastStatus = scStatus;

            if ((scStatus >= 200 && scStatus < 300) || scStatus == 401 || scStatus == 403)
            {
                return scStatus;
            }
            if (DateTime.UtcNow >= deadline)
            {
                break;
            }
            await Task.Delay(retryDelayMs, ct);
        }

        return lastStatus;
    }

    private async Task WaitForConfigGateMqttReadyAsync(string gateInstId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(gateInstId))
        {
            return;
        }

        DateTime start = DateTime.UtcNow;
        DateTime mockGraceDeadline = start.AddMilliseconds(500);
        DateTime deadline = start.AddMilliseconds(Math.Min(10000, ProvisioningTimeoutMs));

        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            if (_registry.IsConfigGateMqttReady(gateInstId))
            {
                return;
            }
            if (DateTime.UtcNow >= mockGraceDeadline && !_registry.HasConsoleEvents(gateInstId))
            {
                return;
            }
            await Task.Delay(100, ct);
        }
    }

    private async Task<string?> WaitForPendingGateMacAsync(string apiBase, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(ProvisioningTimeoutMs);
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            using JsonDocument? doc = await TryGetJsonAsync($"{apiBase}/gate/pending", ct);
            if (doc != null && doc.RootElement.TryGetProperty("devices", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement dev in arr.EnumerateArray())
                {
                    string mac = GetString(dev, "mac");
                    bool hasSchema = dev.TryGetProperty("schema", out JsonElement sch)
                        && (sch.ValueKind == JsonValueKind.True || sch.ValueKind == JsonValueKind.Object);
                    if (!string.IsNullOrWhiteSpace(mac) && hasSchema)
                    {
                        return mac;
                    }
                }
            }
            await Task.Delay(50, ct);
        }
        return null;
    }

    private async Task<bool> WaitForProvisionedConfirmAsync(
        string apiBase,
        string mac,
        string simInstanceId,
        string baseTopic,
        CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(ProvisioningTimeoutMs);
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            using (JsonDocument? pend = await TryGetJsonAsync($"{apiBase}/gate/pending", ct))
            {
                if (pend != null && pend.RootElement.TryGetProperty("devices", out JsonElement arr) && arr.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement dev in arr.EnumerateArray())
                    {
                        if (string.Equals(GetString(dev, "mac"), mac, StringComparison.OrdinalIgnoreCase))
                        {
                            string st = "";
                            if (dev.TryGetProperty("configStatus", out JsonElement cs))
                            {
                                st = cs.ValueKind == JsonValueKind.String ? (cs.GetString() ?? "") : GetString(cs, "status");
                            }
                            if (string.Equals(st, "success", StringComparison.OrdinalIgnoreCase))
                            {
                                return true;
                            }
                        }
                    }
                }
            }

            using (JsonDocument? snap = await TryGetJsonAsync($"{apiBase}/snapshot", ct))
            {
                if (snap != null && HasInstanceWithGateSuccess(snap.RootElement, mac, simInstanceId, baseTopic))
                {
                    return true;
                }
            }

            await Task.Delay(50, ct);
        }
        return false;
    }

    private async Task<bool> WaitForInstanceInSnapshotAsync(string apiBase, string simInstanceId, CancellationToken ct)
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(ProvisioningTimeoutMs);
        while (DateTime.UtcNow < deadline && !ct.IsCancellationRequested)
        {
            using JsonDocument? snap = await TryGetJsonAsync($"{apiBase}/snapshot", ct);
            if (snap != null && HasRunningInstance(snap.RootElement, simInstanceId))
            {
                return true;
            }
            await Task.Delay(50, ct);
        }
        return false;
    }

    private static bool HasRunningConfigGate(JsonElement snapRoot)
    {
        JsonElement snap = UnwrapSnapshot(snapRoot);
        if (!snap.TryGetProperty("instances", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return false;
        }
        foreach (JsonElement inst in arr.EnumerateArray())
        {
            bool exited = inst.TryGetProperty("exited", out JsonElement ex) && ex.ValueKind == JsonValueKind.True;
            if (!exited && string.Equals(GetString(inst, "family"), "configgate", StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasRunningInstance(JsonElement snapRoot, string simInstanceId)
    {
        JsonElement snap = UnwrapSnapshot(snapRoot);
        if (!snap.TryGetProperty("instances", out JsonElement arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return false;
        }
        foreach (JsonElement inst in arr.EnumerateArray())
        {
            bool exited = inst.TryGetProperty("exited", out JsonElement ex) && ex.ValueKind == JsonValueKind.True;
            if (!exited && string.Equals(GetString(inst, "instanceId"), simInstanceId, StringComparison.Ordinal))
            {
                return true;
            }
        }
        return false;
    }

    private static bool HasInstanceWithGateSuccess(JsonElement snapRoot, string mac, string simInstanceId, string baseTopic)
    {
        JsonElement snap = UnwrapSnapshot(snapRoot);
        if (snap.TryGetProperty("gate", out JsonElement gate)
            && gate.ValueKind == JsonValueKind.Object
            && gate.TryGetProperty("pending", out JsonElement pend)
            && pend.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement p in pend.EnumerateArray())
            {
                if (string.Equals(GetString(p, "mac"), mac, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(GetString(p, "configStatus"), "success", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        return false;
    }

    private static JsonElement UnwrapSnapshot(JsonElement root)
    {
        if (root.TryGetProperty("snapshot", out JsonElement inner) && inner.ValueKind == JsonValueKind.Object)
        {
            return inner;
        }
        return root;
    }

    private static object BuildGateConfigPayload(string rawBody, string effectiveBaseTopic)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.TryGetProperty("config", out JsonElement cfg) && cfg.ValueKind == JsonValueKind.Object)
            {
                var dict = JsonSerializer.Deserialize<Dictionary<string, object>>(cfg.GetRawText()) ?? new Dictionary<string, object>();
                dict["mqtt"] = new Dictionary<string, object> { ["base_topic"] = effectiveBaseTopic };
                return dict;
            }
        }
        catch
        {
        }
        return new { mqtt = new { base_topic = effectiveBaseTopic } };
    }

    private async Task UpdateAndBroadcastStatusAsync(string requestId, Action<ZonioAssemblyRequestRecord> mutate, CancellationToken ct)
    {
        string nowUtc = WorkshopProtocol.FormatUtc(_clock.UtcNow);
        ZonioAssemblyRequestResponse? updated = _store.UpdateRequest(requestId, mutate, nowUtc);
        if (updated != null)
        {
            await _eventHub.BroadcastZonioRequestStatusAsync(new ZonioRequestStatusEventMessage
            {
                protocol = WorkshopProtocol.Version,
                type = "zonio-request-status",
                request = updated
            }, ct);
        }
    }

    private Task RejectRequestAsync(string requestId, string errorCode, string message, CancellationToken ct) =>
        UpdateAndBroadcastStatusAsync(requestId, r =>
        {
            r.response.status = "rejected";
            r.response.errorCode = errorCode;
            r.response.message = message;
        }, ct);

    private async Task<(int Status, JsonDocument? Doc)> PostControlAsync(string apiBase, object payload, CancellationToken ct)
    {
        string json = JsonSerializer.Serialize(payload, WorkshopProtocol.JsonOptions);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using HttpResponseMessage resp = await _http.PostAsync($"{apiBase}/control", content, ct);
        string body = await resp.Content.ReadAsStringAsync(ct);
        JsonDocument? doc = null;
        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                doc = JsonDocument.Parse(body);
            }
            catch
            {
            }
        }
        return ((int)resp.StatusCode, doc);
    }

    private async Task<JsonDocument?> TryGetJsonAsync(string url, CancellationToken ct)
    {
        try
        {
            using HttpResponseMessage resp = await _http.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode)
            {
                return null;
            }
            string json = await resp.Content.ReadAsStringAsync(ct);
            return JsonDocument.Parse(json);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }

    private string GetApiBase()
    {
        string baseUrl = (_options.UpstreamUrl ?? ZonioObserverOptions.DefaultUpstreamUrl).TrimEnd('/');
        string prefix = ZonioReadObserver.NormalizePathPrefix(_options.UpstreamPathPrefix);
        return baseUrl + prefix;
    }

    private static ZonioControlOutcome? ValidateSecurity(JsonElement root, string? hwTokenHeader)
    {
        if (!string.IsNullOrWhiteSpace(hwTokenHeader))
        {
            return Fail(403, "real-hardware-forbidden", "Real-hardware token header is forbidden in Workshop.");
        }

        return ValidateElementRecursive(root);
    }

    private static ZonioControlOutcome? ValidateElementRecursive(JsonElement el)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (JsonProperty prop in el.EnumerateObject())
                {
                    if (string.Equals(prop.Name, "action", StringComparison.OrdinalIgnoreCase)
                        && prop.Value.ValueKind == JsonValueKind.String
                        && string.Equals(prop.Value.GetString(), "gate.configcmd.real", StringComparison.OrdinalIgnoreCase))
                    {
                        return Fail(403, "real-hardware-forbidden", "Action 'gate.configcmd.real' is forbidden in Workshop.");
                    }

                    if (string.Equals(prop.Name, "x-fwtwin-hw-token", StringComparison.OrdinalIgnoreCase)
                        && prop.Value.ValueKind == JsonValueKind.String
                        && !string.IsNullOrWhiteSpace(prop.Value.GetString()))
                    {
                        return Fail(403, "real-hardware-forbidden", "Real-hardware token is forbidden in Workshop.");
                    }

                    if (string.Equals(prop.Name, "mac", StringComparison.OrdinalIgnoreCase)
                        && prop.Value.ValueKind == JsonValueKind.String)
                    {
                        string mac = (prop.Value.GetString() ?? "").Trim();
                        if (!string.IsNullOrEmpty(mac) && !mac.StartsWith(SimUnitMacPrefix, StringComparison.OrdinalIgnoreCase))
                        {
                            return Fail(403, "real-hardware-forbidden", $"MAC '{mac}' is outside sandbox prefix '{SimUnitMacPrefix}'.");
                        }
                    }

                    if ((string.Equals(prop.Name, "base_topic", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(prop.Name, "baseTopic", StringComparison.OrdinalIgnoreCase))
                        && prop.Value.ValueKind == JsonValueKind.String)
                    {
                        string topic = (prop.Value.GetString() ?? "").Trim();
                        if (!string.IsNullOrEmpty(topic) && !IsValidSandboxBaseTopic(topic))
                        {
                            return Fail(403, "sandbox-prefix-required", $"base_topic '{topic}' must start with 'zonio/sim/' and be <= 63 UTF-8 bytes.");
                        }
                    }

                    ZonioControlOutcome? nested = ValidateElementRecursive(prop.Value);
                    if (nested != null)
                    {
                        return nested;
                    }
                }
                return null;

            case JsonValueKind.Array:
                foreach (JsonElement item in el.EnumerateArray())
                {
                    ZonioControlOutcome? nested = ValidateElementRecursive(item);
                    if (nested != null)
                    {
                        return nested;
                    }
                }
                return null;

            default:
                return null;
        }
    }

    private static bool IsValidSandboxBaseTopic(string topic)
    {
        if (!topic.StartsWith("zonio/sim/", StringComparison.Ordinal))
        {
            return false;
        }
        if (topic.Length <= "zonio/sim/".Length)
        {
            return false;
        }
        if (topic.Contains("..", StringComparison.Ordinal) || topic.Contains('#') || topic.Contains('+'))
        {
            return false;
        }
        return Encoding.UTF8.GetByteCount(topic) <= 63;
    }

    private static string ExtractBaseTopic(JsonElement root, ZonioCreateUnitRequest req)
    {
        if (!string.IsNullOrWhiteSpace(req.config?.mqtt?.base_topic))
        {
            return req.config.mqtt.base_topic.Trim();
        }
        if (root.TryGetProperty("config", out JsonElement cfg)
            && cfg.ValueKind == JsonValueKind.Object
            && cfg.TryGetProperty("mqtt", out JsonElement mqtt)
            && mqtt.ValueKind == JsonValueKind.Object)
        {
            string bt = GetString(mqtt, "base_topic");
            if (!string.IsNullOrWhiteSpace(bt))
            {
                return bt.Trim();
            }
        }
        return "";
    }

    private static ZonioControlOutcome Fail(int statusCode, string error, string message) => new()
    {
        StatusCode = statusCode,
        Error = new ErrorResponse
        {
            protocol = WorkshopProtocol.Version,
            error = error,
            message = message
        }
    };

    private static string GetString(JsonElement el, string prop)
    {
        if (el.ValueKind == JsonValueKind.Object && el.TryGetProperty(prop, out JsonElement val) && val.ValueKind == JsonValueKind.String)
        {
            return val.GetString() ?? "";
        }
        return "";
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }
        _cts.Cancel();
        await _registry.DisposeAsync();
        _http.Dispose();
        _cts.Dispose();
    }

    private sealed class SystemUtcClock : IClock
    {
        public string Source => "pc";
        public DateTime UtcNow => DateTime.UtcNow;
    }
}
