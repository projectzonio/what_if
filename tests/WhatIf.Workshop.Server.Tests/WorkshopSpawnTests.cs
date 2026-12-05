using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using WhatIf.Workshop;
using WhatIf.Workshop.Server;

internal static class WorkshopSpawnTests
{
    public static async Task RunAllAsync(string repoRoot, Action<string, bool, string> check)
    {
        await TestLegacyMigrationDeterminismAsync(repoRoot, check);
        await TestCreateHeldGrabPlaceMoveReleaseAndConcurrencyAsync(repoRoot, check);
        await TestReadinessStatesStaleRetainedReconnectAndGenerationAsync(repoRoot, check);
        await TestCreateRequestIdentityPersistsAcrossHttpWsAndReloadAsync(repoRoot, check);
        await TestOccupiedSlotRejectionIdempotentPlaceAndReloadAsync(repoRoot, check);
        await TestDelayedMountPollDoesNotDuplicateUnitAsync(repoRoot, check);
    }

    private static async Task TestLegacyMigrationDeterminismAsync(string repoRoot, Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi084-mig-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        try
        {
            var legacyState = new
            {
                protocol = WorkshopProtocol.Version,
                updatedUtc = "2026-12-01T00:00:00Z",
                units = new[]
                {
                    new
                    {
                        unitId = "u_legacy_01",
                        simInstanceId = "i1",
                        sessionId = "default",
                        family = "weather",
                        displayLabel = "weather:i1",
                        provisionMode = "seeded",
                        lifecycleState = "online",
                        baseTopic = "zonio/sim/fw_twin/weather/1",
                        origin = "unity",
                        placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s0", x = 0.0, y = 0.0, z = 0.0, yawDeg = 0.0 }
                    }
                },
                links = Array.Empty<object>()
            };
            File.WriteAllText(
                Path.Combine(tempStateDir, ZonioRequestStore.UnitsFileName),
                JsonSerializer.Serialize(legacyState, WorkshopProtocol.JsonOptions),
                new UTF8Encoding(false));

            var clock = new TestClock();
            var hub = new WorkshopEventHub(clock);
            var buildings = new Dictionary<string, BuildingDef>();

            var store1 = new ZonioRequestStore(tempStateDir);
            await using var reg1 = new ZonioUnitRegistry(new ZonioObserverOptions(), store1, hub, buildings);
            ZonioUnitDescriptor? u1 = reg1.FindUnit("u_legacy_01");

            // Second load / re-migration on the same persisted state must assign the exact same spawnId & revision.
            var store2 = new ZonioRequestStore(tempStateDir);
            await using var reg2 = new ZonioUnitRegistry(new ZonioObserverOptions(), store2, hub, buildings);
            ZonioUnitDescriptor? u2 = reg2.FindUnit("u_legacy_01");

            bool ok = u1 != null && u2 != null
                && !string.IsNullOrWhiteSpace(u1.spawnId)
                && string.Equals(u1.spawnId, u2.spawnId, StringComparison.Ordinal)
                && u1.definitionId == "weather"
                && u1.revision == 1 && u2.revision == 1
                && u1.placementState == "placed";
            check("WI-084 legacy unit migration assigns deterministic spawnId, definitionId, and revision=1 across reloads",
                ok,
                $"spawn1={u1?.spawnId}, spawn2={u2?.spawnId}, def={u1?.definitionId}, rev={u1?.revision}");
        }
        finally
        {
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestCreateHeldGrabPlaceMoveReleaseAndConcurrencyAsync(string repoRoot, Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi084-ops-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioSpawnUpstream(mockPort);
        mock.SetRun("run_ops_1");
        mock.Start();

        try
        {
            await using WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = tempStateDir,
                ModulesFilePath = Path.Combine(repoRoot, "data", "workshop", "modules.reality1.v0.json"),
                ZonioUpstreamUrl = mock.BaseUrl,
                ZonioPollIntervalMs = 40,
                SuppressConsoleLogging = true
            });
            await host.StartAsync();

            using var http = new HttpClient();
            string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);

            // Wait for initial capabilities probe
            ZonioUnitsResponse? ready = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.capabilities.canAssemble && u.runId == "run_ops_1",
                5000);
            if (ready == null)
            {
                check("WI-084 concurrent held create returns single unitId/spawnId with mount_accepted before placement", false, "WaitForAsync timed out waiting for run_ops_1 readiness");
                return;
            }

            // 1) Concurrent create with identical idempotencyKey + held=true (no slotId required while held)
            string createKey = "wi084-held-concurrent-1";
            string createPayload = JsonSerializer.Serialize(new
            {
                idempotencyKey = createKey,
                expectedRunId = "run_ops_1",
                family = "light",
                definitionId = "light",
                held = true,
                heldBy = "player",
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "" }
            });

            Task<(HttpStatusCode, ZonioAssemblyRequestResponse?)> c1 = PostJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + "/v0/zonio/units", createPayload);
            Task<(HttpStatusCode, ZonioAssemblyRequestResponse?)> c2 = PostJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + "/v0/zonio/units", createPayload);
            await Task.WhenAll(c1, c2);

            ZonioAssemblyRequestResponse? r1 = c1.Result.Item2;
            ZonioAssemblyRequestResponse? r2 = c2.Result.Item2;
            bool sameIds = r1 != null && r2 != null
                && !string.IsNullOrWhiteSpace(r1.unitId)
                && r1.unitId == r2.unitId
                && r1.spawnId == r2.spawnId;

            ZonioAssemblyRequestResponse? confirmed = await WaitForAsync(
                () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/requests/{r1!.requestId}"),
                r => r.status == "confirmed",
                5000);

            ZonioUnitsResponse? afterHeld = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");
            ZonioUnitDescriptor? heldUnit = afterHeld?.units.FirstOrDefault(u => u.unitId == r1!.unitId);

            check("WI-084 concurrent held create returns single unitId/spawnId with mount_accepted before placement",
                sameIds && confirmed?.status == "confirmed" && heldUnit != null
                && heldUnit.placementState == "held" && heldUnit.revision == 1
                && heldUnit.lifecycleState == "mount_accepted",
                $"same={sameIds}, state={heldUnit?.lifecycleState}, plc={heldUnit?.placementState}, rev={heldUnit?.revision}");

            string unitId = r1!.unitId;

            // 2) Place held unit into f0-s0 -> rev 2
            var (pCode, pResp) = await PostJsonAsync<ZonioAssemblyRequestResponse>(
                http,
                $"{baseUrl}/v0/zonio/units/{unitId}/placement",
                JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi084-place-1",
                    expectedRunId = "run_ops_1",
                    expectedRevision = 1,
                    operation = "place",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s0" }
                }));

            // 3) Stale expectedRevision=1 must fail 409 revision-mismatch
            var (staleRevCode, _) = await PostJsonAsync<ErrorResponse>(
                http,
                $"{baseUrl}/v0/zonio/units/{unitId}/placement",
                JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi084-stale-rev",
                    expectedRunId = "run_ops_1",
                    expectedRevision = 1,
                    operation = "grab"
                }));

            // 4) Grab (rev 3) -> Release hold (restores f0-s0, rev 4) -> Move to f0-s1 (rev 5)
            var (gCode, gResp) = await PostJsonAsync<ZonioAssemblyRequestResponse>(
                http,
                $"{baseUrl}/v0/zonio/units/{unitId}/placement",
                JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi084-grab-1",
                    expectedRunId = "run_ops_1",
                    expectedRevision = 2,
                    operation = "grab",
                    heldBy = "player"
                }));
            var (relCode, relResp) = await PostJsonAsync<ZonioAssemblyRequestResponse>(
                http,
                $"{baseUrl}/v0/zonio/units/{unitId}/placement",
                JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi084-rel-1",
                    expectedRunId = "run_ops_1",
                    expectedRevision = 3,
                    operation = "release-hold"
                }));
            var (mvCode, mvResp) = await PostJsonAsync<ZonioAssemblyRequestResponse>(
                http,
                $"{baseUrl}/v0/zonio/units/{unitId}/placement",
                JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi084-mv-1",
                    expectedRunId = "run_ops_1",
                    expectedRevision = 4,
                    operation = "move",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s1" }
                }));

            ZonioUnitsResponse? afterMove = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");
            ZonioUnitDescriptor? movedUnit = afterMove?.units.FirstOrDefault(u => u.unitId == unitId);

            check("WI-084 place/grab/release-hold/move increment revision monotonically and reject stale revision",
                pCode == HttpStatusCode.OK && pResp?.revision == 2
                && staleRevCode == HttpStatusCode.Conflict
                && gCode == HttpStatusCode.OK && gResp?.revision == 3
                && relCode == HttpStatusCode.OK && relResp?.revision == 4
                && mvCode == HttpStatusCode.OK && mvResp?.revision == 5
                && movedUnit?.placement.slotId == "f0-s1" && movedUnit.placementState == "placed",
                $"p={pResp?.revision}, stale={staleRevCode}, g={gResp?.revision}, rel={relResp?.revision}, mv={mvResp?.revision}, slot={movedUnit?.placement.slotId}");

            await host.StopAsync();
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestReadinessStatesStaleRetainedReconnectAndGenerationAsync(string repoRoot, Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi084-ready-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioSpawnUpstream(mockPort);
        mock.SetRun("run_ready_1");
        mock.AddSimInstance("i1", "light", "zonio/sim/fw_twin/light/1");
        mock.AddSimInstance("i2", "light", "zonio/sim/fw_twin/light/2");
        // Stale retained message from before the run started -> must NOT mark online!
        mock.SetEvents(new
        {
            eventId = "evt_1",
            tsWall = "2020-01-01T00:00:00Z",
            severity = "info",
            kind = "mqtt.publish",
            data = new { topic = "zonio/sim/fw_twin/light/1/state", plain = "{\"relay\":\"ON\"}", retained = true }
        });
        mock.Start();

        try
        {
            await using WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = tempStateDir,
                ModulesFilePath = Path.Combine(repoRoot, "data", "workshop", "modules.reality1.v0.json"),
                ZonioUpstreamUrl = mock.BaseUrl,
                ZonioPollIntervalMs = 40,
                SuppressConsoleLogging = true
            });
            await host.StartAsync();

            using var http = new HttpClient();
            string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);

            ZonioUnitsResponse? initial = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.units.Length == 2,
                5000);
            ZonioUnitDescriptor? u1 = initial?.units.FirstOrDefault(u => u.simInstanceId == "i1");
            ZonioUnitDescriptor? u2 = initial?.units.FirstOrDefault(u => u.simInstanceId == "i2");

            check("WI-084 mounted units with missing or stale-retained MQTT stay mount_accepted (not online)",
                u1 != null && u2 != null
                && u1.lifecycleState == "mount_accepted" && u2.lifecycleState == "mount_accepted"
                && !string.IsNullOrWhiteSpace(u1.readinessReason),
                $"u1={u1?.lifecycleState} ({u1?.readinessReason}), u2={u2?.lifecycleState}");

            // Unreadable MQTT on i1 -> mqtt_ready (not online!)
            mock.SetEvents(new
            {
                eventId = "evt_2",
                tsWall = DateTime.UtcNow.ToString("O"),
                severity = "info",
                kind = "mqtt.publish",
                data = new { topic = "zonio/sim/fw_twin/light/1/state", plain = (string?)null }
            });
            ZonioUnitsResponse? unreadable = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.units.Any(x => x.simInstanceId == "i1" && x.lifecycleState == "mqtt_ready"),
                5000);
            check("WI-084 unreadable MQTT publication transitions to mqtt_ready with reason (not online)",
                unreadable != null && unreadable.units.First(x => x.simInstanceId == "i2").lifecycleState == "mount_accepted",
                $"u1={unreadable?.units.First(x => x.simInstanceId == "i1").lifecycleState}");

            // Valid readable MQTT on both i1 and i2 -> independent online!
            string nowIso = DateTime.UtcNow.ToString("O");
            mock.SetEvents(
                new { eventId = "evt_3", tsWall = nowIso, severity = "info", kind = "mqtt.publish", data = new { topic = "zonio/sim/fw_twin/light/1/state", plain = "ON" } },
                new { eventId = "evt_4", tsWall = nowIso, severity = "info", kind = "mqtt.publish", data = new { topic = "zonio/sim/fw_twin/light/2/state", plain = "OFF" } }
            );
            ZonioUnitsResponse? bothOnline = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.units.Count(x => x.lifecycleState == "online") == 2,
                5000);
            check("WI-084 two units of same family reach online independently on valid MQTT",
                bothOnline != null && bothOnline.units[0].spawnId != bothOnline.units[1].spawnId,
                $"onlineCount={bothOnline?.units.Count(x => x.lifecycleState == "online")}");

            // Upstream offline -> units become offline; reconnect -> return to online!
            mock.SetOffline(true);
            ZonioUnitsResponse? offlineRes = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.units.All(x => x.lifecycleState == "offline"),
                5000);
            mock.SetOffline(false);
            ZonioUnitsResponse? reconnected = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.units.All(x => x.lifecycleState == "online"),
                5000);
            check("WI-084 upstream offline sets units offline and reconnect restores online",
                offlineRes != null && reconnected != null,
                $"offline={offlineRes != null}, reconnected={reconnected != null}");

            // Lab restart (new generation) -> action referencing old generation is rejected with 409
            mock.SetRun("run_ready_2");
            ZonioUnitsResponse? run2 = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.runId == "run_ready_2",
                5000);
            if (run2 == null)
            {
                check("WI-084 action for old generation after lab restart is rejected (409)", false, "WaitForAsync timed out waiting for run_ready_2");
                return;
            }

            var (oldGenCode, _) = await PostJsonAsync<ErrorResponse>(
                http,
                $"{baseUrl}/v0/zonio/units/sim:i1/control",
                JsonSerializer.Serialize(new { idempotencyKey = "wi084-old-gen", expectedRunId = "run_ready_1", command = "button press" }));
            check("WI-084 action for old generation after lab restart is rejected (409)",
                oldGenCode == HttpStatusCode.Conflict,
                $"status={oldGenCode}");

            await host.StopAsync();
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestCreateRequestIdentityPersistsAcrossHttpWsAndReloadAsync(string repoRoot, Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi084-req-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioSpawnUpstream(mockPort);
        mock.SetRun("run_req_1");
        mock.Start();

        try
        {
            string requestId = "";
            ZonioAssemblyRequestResponse? wsConfirmed = null;
            ZonioAssemblyRequestResponse? httpConfirmed = null;

            await using (WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = tempStateDir,
                ModulesFilePath = Path.Combine(repoRoot, "data", "workshop", "modules.reality1.v0.json"),
                ZonioUpstreamUrl = mock.BaseUrl,
                ZonioPollIntervalMs = 40,
                SuppressConsoleLogging = true
            }))
            {
                await host.StartAsync();

                using var http = new HttpClient();
                string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);

                ZonioUnitsResponse? ready = await WaitForAsync(
                    () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                    u => u.capabilities.canAssemble && u.runId == "run_req_1",
                    5000);
                if (ready == null)
                {
                    check("WI-084 confirmed create-unit request preserves spawnId and revision>=1 across WS, GET, and store reload", false, "WaitForAsync timed out waiting for run_req_1 readiness");
                    return;
                }

                using var ws = new ClientWebSocket();
                using var wsCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
                await ws.ConnectAsync(new Uri(baseUrl.Replace("http://", "ws://", StringComparison.Ordinal) + "/v0/events"), wsCts.Token);

                string payload = JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi084-req-identity-1",
                    expectedRunId = "run_req_1",
                    family = "light",
                    definitionId = "light",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s0" }
                });
                var (postCode, accepted) = await PostJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + "/v0/zonio/units", payload);
                requestId = accepted?.requestId ?? "";

                if (postCode == HttpStatusCode.Accepted && !string.IsNullOrWhiteSpace(requestId))
                {
                    wsConfirmed = await WaitForWsRequestStatusAsync(ws, requestId, "confirmed", wsCts.Token);
                    httpConfirmed = await WaitForAsync(
                        () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/requests/{requestId}"),
                        r => r.status == "confirmed",
                        5000);
                }

                await host.StopAsync();
            }

            var reloadedStore = new ZonioRequestStore(tempStateDir);
            ZonioAssemblyRequestResponse? reloadedReq = !string.IsNullOrWhiteSpace(requestId)
                ? reloadedStore.GetRequestById(requestId)
                : null;

            bool ok = wsConfirmed != null && httpConfirmed != null && reloadedReq != null
                && !string.IsNullOrWhiteSpace(wsConfirmed.spawnId)
                && wsConfirmed.revision >= 1
                && string.Equals(httpConfirmed.spawnId, wsConfirmed.spawnId, StringComparison.Ordinal)
                && httpConfirmed.revision == wsConfirmed.revision
                && httpConfirmed.definitionId == "light"
                && httpConfirmed.sessionId == "default"
                && httpConfirmed.generation == "run_req_1"
                && string.Equals(reloadedReq.spawnId, wsConfirmed.spawnId, StringComparison.Ordinal)
                && reloadedReq.revision == wsConfirmed.revision
                && reloadedReq.definitionId == "light"
                && reloadedReq.sessionId == "default"
                && reloadedReq.generation == "run_req_1";

            check("WI-084 confirmed create-unit request preserves spawnId and revision>=1 across WS, GET, and store reload",
                ok,
                $"ws={wsConfirmed?.spawnId}:{wsConfirmed?.revision}, http={httpConfirmed?.spawnId}:{httpConfirmed?.revision}, reload={reloadedReq?.spawnId}:{reloadedReq?.revision}");
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task<ZonioAssemblyRequestResponse?> WaitForWsRequestStatusAsync(
        ClientWebSocket ws,
        string requestId,
        string status,
        CancellationToken ct)
    {
        byte[] buffer = new byte[16384];
        for (int i = 0; i < 64; i++)
        {
            using var ms = new MemoryStream();
            while (true)
            {
                WebSocketReceiveResult res = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (res.MessageType == WebSocketMessageType.Close) return null;
                ms.Write(buffer, 0, res.Count);
                if (res.EndOfMessage) break;
            }
            string text = Encoding.UTF8.GetString(ms.ToArray());
            using JsonDocument doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("type", out JsonElement t) && t.GetString() == "zonio-request-status")
            {
                ZonioRequestStatusEventMessage? msg = JsonSerializer.Deserialize<ZonioRequestStatusEventMessage>(text, WorkshopProtocol.JsonOptions);
                if (msg?.request != null
                    && string.Equals(msg.request.requestId, requestId, StringComparison.Ordinal)
                    && string.Equals(msg.request.status, status, StringComparison.Ordinal))
                {
                    return msg.request;
                }
            }
        }
        return null;
    }

    private static async Task TestOccupiedSlotRejectionIdempotentPlaceAndReloadAsync(string repoRoot, Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi086-occ-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioSpawnUpstream(mockPort);
        mock.SetRun("run_occ_1");
        mock.Start();

        string unit1Id = "";
        string unit2Id = "";
        string spawn2Id = "";

        try
        {
            await using (WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = tempStateDir,
                ModulesFilePath = Path.Combine(repoRoot, "data", "workshop", "modules.reality1.v0.json"),
                ZonioUpstreamUrl = mock.BaseUrl,
                ZonioPollIntervalMs = 40,
                SuppressConsoleLogging = true
            }))
            {
                await host.StartAsync();
                using var http = new HttpClient();
                string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);

                ZonioUnitsResponse? ready = await WaitForAsync(
                    () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                    u => u.capabilities.canAssemble && u.runId == "run_occ_1",
                    5000);
                if (ready == null)
                {
                    check("WI-086 occupied slot rejected (409), idempotent place replayed, grab+move preserved spawnId", false, "WaitForAsync timed out waiting for run_occ_1 readiness");
                    return;
                }

                // 1) Create unit 1 placed in f0-s0
                var (c1Code, c1) = await PostJsonAsync<ZonioAssemblyRequestResponse>(
                    http,
                    baseUrl + "/v0/zonio/units",
                    JsonSerializer.Serialize(new
                    {
                        idempotencyKey = "wi086-u1-create",
                        expectedRunId = "run_occ_1",
                        family = "light",
                        definitionId = "light",
                        placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s0" }
                    }));
                if (c1Code != HttpStatusCode.Accepted || c1 == null || string.IsNullOrWhiteSpace(c1.requestId))
                {
                    check("WI-086 occupied slot rejected (409), idempotent place replayed, grab+move preserved spawnId", false, $"u1 create failed: http={c1Code}");
                    return;
                }
                ZonioAssemblyRequestResponse? c1Confirmed = await WaitForAsync(
                    () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/requests/{c1.requestId}"),
                    r => r.status == "confirmed" || r.status == "rejected",
                    5000);
                if (c1Confirmed == null || c1Confirmed.status != "confirmed")
                {
                    check("WI-086 occupied slot rejected (409), idempotent place replayed, grab+move preserved spawnId", false, $"u1 confirm failed/timeout: status={c1Confirmed?.status ?? "timeout"} err={c1Confirmed?.errorCode}");
                    return;
                }
                unit1Id = c1.unitId;

                // 2) Create unit 2 held
                var (c2Code, c2) = await PostJsonAsync<ZonioAssemblyRequestResponse>(
                    http,
                    baseUrl + "/v0/zonio/units",
                    JsonSerializer.Serialize(new
                    {
                        idempotencyKey = "wi086-u2-held",
                        expectedRunId = "run_occ_1",
                        family = "light",
                        definitionId = "light",
                        held = true,
                        heldBy = "player",
                        placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "" }
                    }));
                if (c2Code != HttpStatusCode.Accepted || c2 == null || string.IsNullOrWhiteSpace(c2.requestId))
                {
                    check("WI-086 occupied slot rejected (409), idempotent place replayed, grab+move preserved spawnId", false, $"u2 create failed: http={c2Code}");
                    return;
                }
                ZonioAssemblyRequestResponse? c2Confirmed = await WaitForAsync(
                    () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/requests/{c2.requestId}"),
                    r => r.status == "confirmed" || r.status == "rejected",
                    5000);
                if (c2Confirmed == null || c2Confirmed.status != "confirmed")
                {
                    check("WI-086 occupied slot rejected (409), idempotent place replayed, grab+move preserved spawnId", false, $"u2 confirm failed/timeout: status={c2Confirmed?.status ?? "timeout"} err={c2Confirmed?.errorCode}");
                    return;
                }
                unit2Id = c2.unitId;
                spawn2Id = c2Confirmed.spawnId;

                // 3) Attempt to place unit 2 into occupied f0-s0 -> 409 slot-occupied, unit 2 remains held with rev=1 & same spawnId
                var (occCode, occErr) = await PostJsonAsync<ErrorResponse>(
                    http,
                    $"{baseUrl}/v0/zonio/units/{unit2Id}/placement",
                    JsonSerializer.Serialize(new
                    {
                        idempotencyKey = "wi086-u2-place-occ",
                        expectedRunId = "run_occ_1",
                        expectedRevision = 1,
                        operation = "place",
                        placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s0" }
                    }));

                // 4) Place unit 2 into free f0-s1 (rev=2), replay same idempotencyKey -> 200 rev=2 + spawnId, GET /requests/{id} matches
                string placeKey = "wi086-u2-place-s1";
                string placePayload = JsonSerializer.Serialize(new
                {
                    idempotencyKey = placeKey,
                    expectedRunId = "run_occ_1",
                    expectedRevision = 1,
                    operation = "place",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s1" }
                });
                var (pCode, pResp) = await PostJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/units/{unit2Id}/placement", placePayload);
                var (repCode, repResp) = await PostJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/units/{unit2Id}/placement", placePayload);
                ZonioAssemblyRequestResponse? getPlaceResp = pResp != null && !string.IsNullOrWhiteSpace(pResp.requestId)
                    ? await GetJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/requests/{pResp.requestId}")
                    : null;

                // 5) Grab (rev=3) and place at f0-s2 (rev=4)
                var (gCode, gResp) = await PostJsonAsync<ZonioAssemblyRequestResponse>(
                    http,
                    $"{baseUrl}/v0/zonio/units/{unit2Id}/placement",
                    JsonSerializer.Serialize(new { idempotencyKey = "wi086-u2-grab", expectedRunId = "run_occ_1", expectedRevision = 2, operation = "grab", heldBy = "player" }));
                var (p2Code, p2Resp) = await PostJsonAsync<ZonioAssemblyRequestResponse>(
                    http,
                    $"{baseUrl}/v0/zonio/units/{unit2Id}/placement",
                    JsonSerializer.Serialize(new
                    {
                        idempotencyKey = "wi086-u2-place-s2",
                        expectedRunId = "run_occ_1",
                        expectedRevision = 3,
                        operation = "place",
                        placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s2" }
                    }));

                ZonioUnitsResponse? beforeReload = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");
                ZonioUnitDescriptor? u1After = beforeReload?.units.FirstOrDefault(u => u.unitId == unit1Id);
                ZonioUnitDescriptor? u2After = beforeReload?.units.FirstOrDefault(u => u.unitId == unit2Id);

                bool stepOk = occCode == HttpStatusCode.Conflict && occErr?.error == "slot-occupied"
                    && pCode == HttpStatusCode.OK && pResp?.revision == 2 && pResp.spawnId == spawn2Id
                    && repCode == HttpStatusCode.OK && repResp?.status == "confirmed" && repResp.revision == 2
                    && repResp.spawnId == spawn2Id && repResp.definitionId == "light" && repResp.generation == "run_occ_1"
                    && getPlaceResp != null && getPlaceResp.status == "confirmed" && getPlaceResp.revision == 2
                    && getPlaceResp.spawnId == spawn2Id && getPlaceResp.definitionId == "light" && getPlaceResp.generation == "run_occ_1"
                    && gCode == HttpStatusCode.OK && gResp?.revision == 3
                    && p2Code == HttpStatusCode.OK && p2Resp?.revision == 4
                    && u1After?.placement.slotId == "f0-s0"
                    && u2After?.placement.slotId == "f0-s2" && u2After.spawnId == spawn2Id && u2After.revision == 4;
                check("WI-086 occupied slot rejected (409), idempotent place replayed, grab+move preserved spawnId",
                    stepOk,
                    $"occ={occCode}/{occErr?.error}, p={pCode}/{pResp?.revision}/{pResp?.spawnId}, rep={repCode}/{repResp?.status}/{repResp?.revision}/{repResp?.spawnId}, get={getPlaceResp?.status}/{getPlaceResp?.revision}/{getPlaceResp?.spawnId}, g={gCode}/{gResp?.revision}, p2={p2Code}/{p2Resp?.revision}, u1Slot={u1After?.placement.slotId}, u2Slot={u2After?.placement.slotId}");

                await host.StopAsync();
            }

            // 6) Reload store and verify spawnId, revision=4, and slotId=f0-s2 persist
            var spawnReload = new WorkshopSpawnService(tempStateDir);
            bool hasRec = spawnReload.TryGetRecord(unit2Id, out WorkshopSpawnRecord? rec);
            check("WI-086 reload preserves spawnId, revision=4, and placed slot",
                hasRec && rec != null && rec.spawnId == spawn2Id && rec.revision == 4 && rec.placementState == "placed" && rec.lastPlacedPlacement.slotId == "f0-s2",
                $"hasRec={hasRec}, spawn={rec?.spawnId}, rev={rec?.revision}, plc={rec?.placementState}, slot={rec?.lastPlacedPlacement.slotId}");
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestDelayedMountPollDoesNotDuplicateUnitAsync(string repoRoot, Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi086-delay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioSpawnUpstream(mockPort);
        mock.SetRun("run_delay_1");
        mock.Start();

        try
        {
            await using WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = tempStateDir,
                ModulesFilePath = Path.Combine(repoRoot, "data", "workshop", "modules.reality1.v0.json"),
                ZonioUpstreamUrl = mock.BaseUrl,
                ZonioPollIntervalMs = 20,
                SuppressConsoleLogging = true
            });
            await host.StartAsync();

            using var http = new HttpClient();
            string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);

            ZonioUnitsResponse? ready = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.capabilities.canAssemble && u.runId == "run_delay_1",
                5000);
            if (ready == null)
            {
                check("WI-086 delayed mount with forced polls creates single unit without sim:i1 duplicate", false, "WaitForAsync timed out waiting for run_delay_1 readiness");
                return;
            }

            var mountReleaseGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var snapshotConfirmGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            mock.SetMountResponseGate(mountReleaseGate);
            mock.SetSnapshotConfirmGate(snapshotConfirmGate);

            var (cCode, accepted) = await PostJsonAsync<ZonioAssemblyRequestResponse>(
                http,
                baseUrl + "/v0/zonio/units",
                JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi086-delayed-mount-1",
                    expectedRunId = "run_delay_1",
                    family = "light",
                    definitionId = "light",
                    held = true,
                    heldBy = "player",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "" }
                }));
            if (cCode != HttpStatusCode.Accepted || accepted == null || string.IsNullOrWhiteSpace(accepted.requestId))
            {
                mountReleaseGate.TrySetResult();
                snapshotConfirmGate.TrySetResult();
                check("WI-086 delayed mount with forced polls creates single unit without sim:i1 duplicate", false, $"create failed: http={cCode}");
                return;
            }

            bool enteredMount = await mock.WaitForMountEnteredAsync(5000);
            if (!enteredMount)
            {
                mountReleaseGate.TrySetResult();
                snapshotConfirmGate.TrySetResult();
                check("WI-086 delayed mount with forced polls creates single unit without sim:i1 duplicate", false, "timed out waiting for fw.mount to enter mock");
                return;
            }

            // Phase 1: fw.mount added i1 to snapshot, response still delayed -> poll must NOT adopt sim:i1
            int pollsBeforeMountDelay = mock.ObserverSnapshotPollCount;
            bool polledDuringMount = await mock.WaitForObserverPollsAsync(pollsBeforeMountDelay + 3, 5000);
            ZonioUnitsResponse? duringMountUnits = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");

            // Phase 2: fw.mount returned simInstanceId=i1, WaitForInstanceInSnapshotAsync held -> poll must NOT adopt sim:i1
            mountReleaseGate.TrySetResult();
            int pollsBeforeConfirmDelay = mock.ObserverSnapshotPollCount;
            bool polledDuringConfirm = await mock.WaitForObserverPollsAsync(pollsBeforeConfirmDelay + 3, 5000);
            ZonioUnitsResponse? duringConfirmUnits = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");

            snapshotConfirmGate.TrySetResult();
            ZonioAssemblyRequestResponse? confirmed = await WaitForAsync(
                () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/requests/{accepted.requestId}"),
                r => r.status == "confirmed" || r.status == "rejected",
                5000);
            if (confirmed == null || confirmed.status != "confirmed")
            {
                check("WI-086 delayed mount with forced polls creates single unit without sim:i1 duplicate", false, $"confirm failed/timeout: status={confirmed?.status ?? "timeout"} err={confirmed?.errorCode}");
                return;
            }

            ZonioUnitsResponse? afterUnits = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");
            bool ok = polledDuringMount && polledDuringConfirm
                && duringMountUnits != null && duringMountUnits.units.Length == 0
                && duringConfirmUnits != null && duringConfirmUnits.units.Length == 0
                && afterUnits != null && afterUnits.units.Length == 1
                && afterUnits.units[0].unitId == accepted.unitId
                && afterUnits.units[0].simInstanceId == "i1"
                && afterUnits.units[0].spawnId == confirmed.spawnId
                && afterUnits.units[0].placementState == "held"
                && afterUnits.units[0].revision == 1;
            check("WI-086 delayed mount with forced polls creates single unit without sim:i1 duplicate",
                ok,
                $"polledMount={polledDuringMount}({duringMountUnits?.units.Length}), polledConfirm={polledDuringConfirm}({duringConfirmUnits?.units.Length}), after={afterUnits?.units.Length}:{afterUnits?.units.FirstOrDefault()?.unitId}:{afterUnits?.units.FirstOrDefault()?.simInstanceId}");

            await host.StopAsync();
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task<T?> WaitForAsync<T>(Func<Task<T?>> fetch, Func<T, bool> predicate, int timeoutMs) where T : class
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            T? item = await fetch();
            if (item != null && predicate(item)) return item;
            await Task.Delay(50);
        }
        return null;
    }

    private static async Task<T?> GetJsonAsync<T>(HttpClient http, string url)
    {
        using HttpResponseMessage resp = await http.GetAsync(url);
        if (!resp.IsSuccessStatusCode) return default;
        string json = await resp.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(json, WorkshopProtocol.JsonOptions);
    }

    private static async Task<(HttpStatusCode, T?)> PostJsonAsync<T>(HttpClient http, string url, string jsonBody)
    {
        using var content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        using HttpResponseMessage resp = await http.PostAsync(url, content);
        string raw = await resp.Content.ReadAsStringAsync();
        T? parsed = JsonSerializer.Deserialize<T>(raw, WorkshopProtocol.JsonOptions);
        return (resp.StatusCode, parsed);
    }

    private static int GetFreeTcpPort()
    {
        var listener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void TryDeleteDir(string path)
    {
        try { if (Directory.Exists(path)) Directory.Delete(path, recursive: true); } catch { }
    }

    private sealed class TestClock : IClock
    {
        public DateTime UtcNow => DateTime.UtcNow;
        public string Source => "test";
    }

    private sealed class MockZonioSpawnUpstream : IAsyncDisposable
    {
        private HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly object _gate = new();
        private string _runId = "run_1";
        private bool _offline;
        private readonly List<(string Id, string Family, string BaseTopic)> _instances = new();
        private object[] _unused = Array.Empty<object>();
        private Task? _loop;
        private TaskCompletionSource? _mountResponseGate;
        private TaskCompletionSource? _snapshotConfirmGate;
        private readonly TaskCompletionSource _mountEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _observerSnapshotPollCount;
        private int _etagSeq;

        public string BaseUrl { get; private set; }
        public int ObserverSnapshotPollCount => Volatile.Read(ref _observerSnapshotPollCount);

        public MockZonioSpawnUpstream(int port)
        {
            BaseUrl = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(BaseUrl + "/");
        }

        public void SetRun(string runId) { lock (_gate) { _runId = runId; _instances.Clear(); _events.Clear(); } }
        public void SetOffline(bool offline) { lock (_gate) { _offline = offline; } }
        public void AddSimInstance(string id, string family, string baseTopic) { lock (_gate) { _instances.Add((id, family, baseTopic)); } }
        public void SetEvents(params object[] events) { lock (_gate) { _events.Clear(); _events.AddRange(events); } }
        public void SetMountResponseGate(TaskCompletionSource? gate) { lock (_gate) { _mountResponseGate = gate; } }
        public void SetSnapshotConfirmGate(TaskCompletionSource? gate) { lock (_gate) { _snapshotConfirmGate = gate; } }
        public async Task<bool> WaitForMountEnteredAsync(int timeoutMs)
        {
            Task completed = await Task.WhenAny(_mountEntered.Task, Task.Delay(timeoutMs));
            return completed == _mountEntered.Task;
        }
        public async Task<bool> WaitForObserverPollsAsync(int targetCount, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (Volatile.Read(ref _observerSnapshotPollCount) >= targetCount) return true;
                await Task.Delay(15);
            }
            return false;
        }
        private readonly List<object> _events = new();

        public void Start()
        {
            for (int attempt = 0; ; attempt++)
            {
                try
                {
                    _listener.Start();
                    break;
                }
                catch (HttpListenerException) when (attempt < 8)
                {
                    try { _listener.Close(); } catch { }
                    _listener = new HttpListener();
                    int retryPort = GetFreeTcpPort();
                    BaseUrl = $"http://127.0.0.1:{retryPort}";
                    _listener.Prefixes.Add(BaseUrl + "/");
                }
            }
            _loop = Task.Run(async () =>
            {
                while (!_cts.IsCancellationRequested)
                {
                    HttpListenerContext ctx;
                    try { ctx = await _listener.GetContextAsync(); }
                    catch { break; }
                    _ = HandleAsync(ctx);
                }
            });
        }

        private async Task HandleAsync(HttpListenerContext ctx)
        {
            string path = ctx.Request.Url?.AbsolutePath ?? "/";
            bool isOffline;
            lock (_gate) isOffline = _offline;
            if (isOffline)
            {
                ctx.Response.StatusCode = 503;
                ctx.Response.Close();
                return;
            }

            string json = "{}";
            if (path == "/ai/v1/health")
            {
                lock (_gate)
                {
                    json = JsonSerializer.Serialize(new { ok = true, mode = "standalone-lab", runId = _runId });
                }
            }
            else if (path == "/api/families" || path == "/ai/v1/families")
            {
                json = JsonSerializer.Serialize(new
                {
                    families = new[]
                    {
                        new { id = "light", label = "light", mode = "seeded", requiresGateProvisioning = false },
                        new { id = "weather", label = "weather", mode = "seeded", requiresGateProvisioning = false }
                    }
                });
            }
            else if (path == "/ai/v1/summary")
            {
                lock (_gate)
                {
                    json = JsonSerializer.Serialize(new { runId = _runId, total = 0, counts = new { bySeverity = new { warn = 0, error = 0 } } });
                }
            }
            else if (path == "/ai/v1/snapshot")
            {
                string query = ctx.Request.Url?.Query ?? "";
                bool hasEtag = query.Contains("etag=", StringComparison.Ordinal);
                TaskCompletionSource? snapGate;
                lock (_gate) snapGate = hasEtag ? null : _snapshotConfirmGate;
                if (snapGate != null)
                {
                    await snapGate.Task.WaitAsync(_cts.Token);
                }
                lock (_gate)
                {
                    var snapObj = new
                    {
                        run = new { runId = _runId },
                        instances = _instances.Select(i => new { instanceId = i.Id, family = i.Family, mode = "seeded", provision = false, @base = i.BaseTopic, exited = false, exitCode = 0 }).ToArray(),
                        gate = new { connected = false, pending = Array.Empty<object>() }
                    };
                    if (hasEtag)
                    {
                        Interlocked.Increment(ref _observerSnapshotPollCount);
                        string etag = "e" + (++_etagSeq);
                        json = JsonSerializer.Serialize(new { changed = true, etag, snapshot = snapObj });
                    }
                    else
                    {
                        json = JsonSerializer.Serialize(snapObj);
                    }
                }
            }
            else if (path == "/ai/v1/events")
            {
                lock (_gate)
                {
                    json = JsonSerializer.Serialize(new { runId = _runId, events = _events.ToArray() });
                    _events.Clear();
                }
            }
            else if (path == "/ai/v1/control" && ctx.Request.HttpMethod == "POST")
            {
                using var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                string body = await sr.ReadToEndAsync();
                using JsonDocument doc = JsonDocument.Parse(body);
                string action = doc.RootElement.TryGetProperty("action", out JsonElement a) ? a.GetString() ?? "" : "";
                if (action == "fw.mount")
                {
                    string fam = doc.RootElement.GetProperty("family").GetString() ?? "light";
                    TaskCompletionSource? mountGate;
                    lock (_gate)
                    {
                        string instId = "i" + (_instances.Count + 1);
                        _instances.Add((instId, fam, $"zonio/sim/fw_twin/{fam}/{_instances.Count + 1}"));
                        json = JsonSerializer.Serialize(new { ok = true, instanceId = instId });
                        mountGate = _mountResponseGate;
                    }
                    _mountEntered.TrySetResult();
                    if (mountGate != null)
                    {
                        await mountGate.Task.WaitAsync(_cts.Token);
                    }
                }
                else
                {
                    json = JsonSerializer.Serialize(new { ok = true });
                }
            }

            byte[] bytes = Encoding.UTF8.GetBytes(json);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _cts.Cancel();
            try { _listener.Stop(); _listener.Close(); } catch { }
            if (_loop != null) { try { await _loop; } catch { } }
            _cts.Dispose();
        }
        private int _disposed;
    }
}
