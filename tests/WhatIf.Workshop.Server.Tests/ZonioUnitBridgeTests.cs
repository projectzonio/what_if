using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using WhatIf.Workshop.Server;

internal static class ZonioUnitBridgeTests
{
    public static async Task RunAllAsync(string repoRoot, Action<string, bool, string> check)
    {
        await TestReality2DisablesAllZonioUnitEndpointsAsync(repoRoot, check);
        await TestReadOnlyUpstreamReturns501WhileReadsWorkAsync(repoRoot, check);
        await TestDirectionASimToUnityAndResyncAsync(repoRoot, check);
        await TestDirectionBCreateSeededProvisionRemoveIdempotencyAndConflictsAsync(repoRoot, check);
        await TestLinkBridgeCreateAndCapabilitiesAsync(repoRoot, check);
        await TestLinkBridgePlainAndRemoveAsync(repoRoot, check);
        await TestConfigGateSelfConfigRetryAsync(repoRoot, check);
        await TestSecurityRejections403Async(repoRoot, check);
        await TestKillRestartRecoveryAsync(repoRoot, check);
    }

    private static async Task TestReality2DisablesAllZonioUnitEndpointsAsync(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi038-r2-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);
        try
        {
            await using WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = tempStateDir,
                SuppressConsoleLogging = true
            });
            await host.StartAsync();

            using var http = new HttpClient();
            string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);

            var getPaths = new[] { "/v0/zonio/units", "/v0/zonio/requests/req_1" };
            foreach (string path in getPaths)
            {
                using HttpResponseMessage resp = await http.GetAsync(baseUrl + path);
                string body = await resp.Content.ReadAsStringAsync();
                bool ok = HasError(resp.StatusCode, body, HttpStatusCode.NotFound, "zonio-observer-disabled");
                check($"Reality 2 disables GET {path} (404 zonio-observer-disabled)", ok, $"{resp.StatusCode}: {body}");
            }

            var postPaths = new[] { "/v0/zonio/units", "/v0/zonio/units/u_1/remove", "/v0/zonio/links" };
            foreach (string path in postPaths)
            {
                using var content = new StringContent("{}", Encoding.UTF8, "application/json");
                using HttpResponseMessage resp = await http.PostAsync(baseUrl + path, content);
                string body = await resp.Content.ReadAsStringAsync();
                bool ok = HasError(resp.StatusCode, body, HttpStatusCode.NotFound, "zonio-observer-disabled");
                check($"Reality 2 disables POST {path} (404 zonio-observer-disabled)", ok, $"{resp.StatusCode}: {body}");
            }

            await host.StopAsync();
        }
        finally
        {
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestReadOnlyUpstreamReturns501WhileReadsWorkAsync(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi038-ro-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioAssemblyUpstream(mockPort, readOnly: true);
        mock.SetRun("run_ro_1");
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

            ZonioStateResponse? st = await WaitForAsync(
                () => GetJsonAsync<ZonioStateResponse>(http, baseUrl + "/v0/zonio/state"),
                s => s.runId == "run_ro_1",
                5000);
            ZonioUnitsResponse units = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");

            var createPayload = new
            {
                idempotencyKey = "k-ro-1",
                family = "grow_led",
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s0" }
            };
            (HttpStatusCode code, string body) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/units", createPayload);

            check("Read-only upstream keeps GET /v0/zonio/state working and returns 501 write-upstream-readonly on POST",
                st != null
                && st.connectionState == "live"
                && !units.capabilities.canAssemble
                && HasError(code, body, HttpStatusCode.NotImplemented, "write-upstream-readonly"),
                $"stateRun={st?.runId}, canAssemble={units.capabilities.canAssemble}, post={code}: {body}");

            await host.StopAsync();
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestDirectionASimToUnityAndResyncAsync(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi038-dira-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioAssemblyUpstream(mockPort, readOnly: false);
        mock.SetRun("run_a_1");
        mock.AddSimInstance("i1", "radar", provision: false, baseTopic: "zonio/sim/fw_twin/radar/1");
        mock.SetEvents(MakeTelemetryEvent("evt_1", 1.0));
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

            using var ws = new ClientWebSocket();
            using var wsCts = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await ws.ConnectAsync(new Uri(baseUrl.Replace("http://", "ws://", StringComparison.Ordinal) + "/v0/events"), wsCts.Token);

            ZonioUnitsResponse? u1 = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.runId == "run_a_1" && u.units.Any(x => x.simInstanceId == "i1"),
                5000);

            bool hasSimUnit = u1 != null
                && u1.units.Any(x => x.unitId == "sim:i1" && x.placement.floorIndex == 0 && !string.IsNullOrWhiteSpace(x.placement.slotId) && x.lifecycleState == "mount_accepted");
            check("Direction A projects sim-first unit with deterministic floor 0 placement (mount_accepted before MQTT) on GET /v0/zonio/units",
                hasSimUnit,
                u1 == null ? "timeout" : $"units={u1.units.Length}, rev={u1.catalogRevision}");

            mock.SetEvents(new
            {
                eventId = "evt_2",
                tsWall = DateTime.UtcNow.ToString("O"),
                severity = "info",
                kind = "mqtt.publish",
                summary = "mqtt",
                data = new
                {
                    runId = "run_a_1",
                    topic = "zonio/sim/fw_twin/radar/1",
                    plain = "{\"targets\":0}",
                    retained = false
                }
            });

            ZonioUnitsResponse? u1Online = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.units.Any(x => x.unitId == "sim:i1" && x.lifecycleState == "online"),
                5000);
            check("Direction A transitions sim-first unit to online after valid mqtt.publish on current generation baseTopic",
                u1Online != null && u1Online.units.Any(x => x.unitId == "sim:i1" && x.lifecycleState == "online"),
                u1Online == null ? "timeout" : string.Join(",", u1Online.units.Select(x => $"{x.unitId}:{x.lifecycleState}")));

            ZonioUnitsDeltaEventMessage? initialDelta = await WaitForWsMessageAsync<ZonioUnitsDeltaEventMessage>(
                ws,
                "zonio-units-delta",
                d => d.runId == "run_a_1" && d.resetRequired,
                wsCts.Token);
            check("WS /v0/events emits zonio-units-delta with resetRequired=true on initial NEW_RUN",
                initialDelta != null && initialDelta.upsertedUnits.Any(x => x.simInstanceId == "i1"),
                initialDelta == null ? "timeout" : $"rev={initialDelta.catalogRevision}");

            // Trigger CURSOR_EVICTED
            mock.SetEvents(MakeTelemetryEvent("evt_10", 10.0));
            ZonioUnitsDeltaEventMessage? evictedDelta = await WaitForWsMessageAsync<ZonioUnitsDeltaEventMessage>(
                ws,
                "zonio-units-delta",
                d => d.resetRequired,
                wsCts.Token);
            check("CURSOR_EVICTED emits zonio-units-delta with resetRequired=true",
                evictedDelta != null,
                evictedDelta == null ? "timeout" : $"rev={evictedDelta.catalogRevision}");

            // Trigger NEW_RUN
            mock.SetRun("run_a_2");
            mock.SetEvents(MakeTelemetryEvent("evt_1", 1.0));
            ZonioUnitsDeltaEventMessage? newRunDelta = await WaitForWsMessageAsync<ZonioUnitsDeltaEventMessage>(
                ws,
                "zonio-units-delta",
                d => d.runId == "run_a_2" && d.resetRequired,
                wsCts.Token);
            check("NEW_RUN emits zonio-units-delta with resetRequired=true and new runId",
                newRunDelta != null && newRunDelta.runId == "run_a_2",
                newRunDelta == null ? "timeout" : $"runId={newRunDelta.runId}");

            await ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", wsCts.Token);
            await host.StopAsync();
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestDirectionBCreateSeededProvisionRemoveIdempotencyAndConflictsAsync(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi038-dirb-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioAssemblyUpstream(mockPort, readOnly: false);
        mock.SetRun("run_b_1");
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

            ZonioUnitsResponse? ready = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.runId == "run_b_1" && u.capabilities.canAssemble,
                5000);
            check("Upstream families probed and canAssemble=true", ready != null, "");

            // Pick a valid slot on floor 0
            FloorResponse floor0 = await GetJsonAsync<FloorResponse>(http, baseUrl + "/v0/buildings/building.skyscraper.v0/floors/0");
            string slotA = floor0.slots[0].id;
            string slotB = floor0.slots[1].id;

            // 1) Seeded create
            var seededReq = new
            {
                idempotencyKey = "idem-seeded-1",
                expectedRunId = "run_b_1",
                family = "radar",
                provision = false,
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = slotA, x = 10.0, y = 0.0, z = 10.0, yawDeg = 0.0 }
            };
            (HttpStatusCode c1Code, string c1Body) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/units", seededReq);
            ZonioAssemblyRequestResponse c1 = JsonSerializer.Deserialize<ZonioAssemblyRequestResponse>(c1Body, WorkshopProtocol.JsonOptions)!;
            ZonioAssemblyRequestResponse? c1Done = await WaitForAsync(
                () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + "/v0/zonio/requests/" + c1.requestId),
                r => r.status == "confirmed" || r.status == "rejected",
                5000);
            check("Direction B seeded create transitions 202 accepted -> confirmed",
                c1Code == HttpStatusCode.Accepted && c1Done != null && c1Done.status == "confirmed" && !string.IsNullOrWhiteSpace(c1Done.simInstanceId),
                $"code={c1Code}, status={c1Done?.status}, err={c1Done?.errorCode}:{c1Done?.message}");

            // 2) Idempotency replay (same key, same body -> 200, mount count unchanged)
            int mountsBeforeReplay = mock.MountCount;
            (HttpStatusCode repCode, string repBody) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/units", seededReq);
            ZonioAssemblyRequestResponse rep = JsonSerializer.Deserialize<ZonioAssemblyRequestResponse>(repBody, WorkshopProtocol.JsonOptions)!;
            check("Idempotency replay returns 200 OK without calling upstream fw.mount again",
                repCode == HttpStatusCode.OK && rep.requestId == c1.requestId && mock.MountCount == mountsBeforeReplay,
                $"code={repCode}, mounts={mock.MountCount}/{mountsBeforeReplay}");

            // 3) Idempotency mismatch (same key, different body -> 409)
            var mismatchReq = new
            {
                idempotencyKey = "idem-seeded-1",
                expectedRunId = "run_b_1",
                family = "radar",
                provision = false,
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = slotB }
            };
            (HttpStatusCode misCode, string misBody) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/units", mismatchReq);
            check("Idempotency key with different body returns 409 idempotency-key-mismatch",
                HasError(misCode, misBody, HttpStatusCode.Conflict, "idempotency-key-mismatch"),
                $"{misCode}: {misBody}");

            // 4) Slot collision (different key, same occupied slot -> 409)
            var slotCollisionReq = new
            {
                idempotencyKey = "idem-collision-1",
                expectedRunId = "run_b_1",
                family = "radar",
                provision = false,
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = slotA }
            };
            (HttpStatusCode colCode, string colBody) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/units", slotCollisionReq);
            check("Occupied slot returns 409 slot-occupied",
                HasError(colCode, colBody, HttpStatusCode.Conflict, "slot-occupied"),
                $"{colCode}: {colBody}");

            // 5) expectedRunId mismatch -> 409
            var runMismatchReq = new
            {
                idempotencyKey = "idem-run-mis-1",
                expectedRunId = "wrong_run",
                family = "radar",
                provision = false,
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = slotB }
            };
            (HttpStatusCode rmCode, string rmBody) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/units", runMismatchReq);
            check("expectedRunId mismatch returns 409 run-mismatch",
                HasError(rmCode, rmBody, HttpStatusCode.Conflict, "run-mismatch"),
                $"{rmCode}: {rmBody}");

            // 6) Provision=true (grow_led requiresGateProvisioning) -> configgate + gate.selfconfig + fw.mount + gate.configcmd -> confirmed
            var provReq = new
            {
                idempotencyKey = "idem-prov-1",
                expectedRunId = "run_b_1",
                family = "grow_led",
                provision = false, // server forces true because requiresGateProvisioning == true
                autoGateConfig = true,
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = slotB },
                config = new { mqtt = new { base_topic = "zonio/sim/fw_twin/workshop/slot_b" } }
            };
            (HttpStatusCode pCode, string pBody) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/units", provReq);
            ZonioAssemblyRequestResponse pResp = JsonSerializer.Deserialize<ZonioAssemblyRequestResponse>(pBody, WorkshopProtocol.JsonOptions)!;
            ZonioAssemblyRequestResponse? pDone = await WaitForAsync(
                () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + "/v0/zonio/requests/" + pResp.requestId),
                r => r.status == "confirmed" || r.status == "rejected",
                5000);
            check("Direction B provision=true runs configgate + gate.selfconfig + fw.mount + gate.configcmd -> confirmed",
                pCode == HttpStatusCode.Accepted
                && pDone != null
                && pDone.status == "confirmed"
                && mock.ObservedActions.Contains("gate.selfconfig")
                && mock.ObservedActions.Contains("gate.configcmd"),
                $"status={pDone?.status}, actions={string.Join(",", mock.ObservedActions)}");

            // 7) Remove unit -> fw.stop -> confirmed
            var remReq = new { idempotencyKey = "idem-rem-1", expectedRunId = "run_b_1", reason = "test" };
            (HttpStatusCode remCode, string remBody) = await PostJsonRawAsync(http, baseUrl + $"/v0/zonio/units/{c1.unitId}/remove", remReq);
            ZonioAssemblyRequestResponse remResp = JsonSerializer.Deserialize<ZonioAssemblyRequestResponse>(remBody, WorkshopProtocol.JsonOptions)!;
            ZonioAssemblyRequestResponse? remDone = await WaitForAsync(
                () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + "/v0/zonio/requests/" + remResp.requestId),
                r => r.status == "confirmed" || r.status == "rejected",
                5000);
            check("POST /v0/zonio/units/{unitId}/remove calls fw.stop and confirms",
                remCode == HttpStatusCode.Accepted && remDone != null && remDone.status == "confirmed" && mock.ObservedActions.Contains("fw.stop"),
                $"status={remDone?.status}");

            // 8) Atomic persistence files exist without leftover .tmp
            bool unitsFileExists = File.Exists(Path.Combine(tempStateDir, ZonioRequestStore.UnitsFileName));
            bool reqsFileExists = File.Exists(Path.Combine(tempStateDir, ZonioRequestStore.RequestsFileName));
            bool noTmp = Directory.GetFiles(tempStateDir, "*.tmp").Length == 0;
            check("zonio-units.v0.json and zonio-assembly-requests.v0.json persisted atomically without .tmp files",
                unitsFileExists && reqsFileExists && noTmp,
                $"units={unitsFileExists}, reqs={reqsFileExists}, noTmp={noTmp}");

            await host.StopAsync();
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestSecurityRejections403Async(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi038-sec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioAssemblyUpstream(mockPort, readOnly: false);
        mock.SetRun("run_sec_1");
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

            await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.runId == "run_sec_1",
                5000);

            // 1) base_topic outside zonio/sim/
            (HttpStatusCode c1, string b1) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/units", new
            {
                idempotencyKey = "sec-1",
                family = "radar",
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s0" },
                config = new { mqtt = new { base_topic = "zonio/prod/device/1" } }
            });
            check("Rejects non-sandbox base_topic with 403 sandbox-prefix-required",
                HasError(c1, b1, HttpStatusCode.Forbidden, "sandbox-prefix-required"),
                $"{c1}: {b1}");

            // 2) base_topic > 63 bytes
            string longTopic = "zonio/sim/" + new string('a', 60);
            (HttpStatusCode c2, string b2) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/units", new
            {
                idempotencyKey = "sec-2",
                family = "radar",
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s0" },
                config = new { mqtt = new { base_topic = longTopic } }
            });
            check("Rejects base_topic > 63 bytes with 403 sandbox-prefix-required",
                HasError(c2, b2, HttpStatusCode.Forbidden, "sandbox-prefix-required"),
                $"{c2}: {b2}");

            // 3) MAC outside AA:BB:CC:DD:EE:
            (HttpStatusCode c3, string b3) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/units", new
            {
                idempotencyKey = "sec-3",
                family = "radar",
                mac = "11:22:33:44:55:66",
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s0" }
            });
            check("Rejects non-synthetic MAC with 403 real-hardware-forbidden",
                HasError(c3, b3, HttpStatusCode.Forbidden, "real-hardware-forbidden"),
                $"{c3}: {b3}");

            // 4) gate.configcmd.real
            (HttpStatusCode c4, string b4) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/units", new
            {
                idempotencyKey = "sec-4",
                action = "gate.configcmd.real",
                family = "radar",
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s0" }
            });
            check("Rejects gate.configcmd.real with 403 real-hardware-forbidden",
                HasError(c4, b4, HttpStatusCode.Forbidden, "real-hardware-forbidden"),
                $"{c4}: {b4}");

            check("Zero control calls reached upstream on 403 rejections",
                mock.MountCount == 0 && mock.ObservedActions.IsEmpty,
                $"mounts={mock.MountCount}");

            await host.StopAsync();
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestKillRestartRecoveryAsync(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi038-rec-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        // Pre-seed two pending requests before server boot
        var persistedReqs = new ZonioRequestsPersistenceState
        {
            protocol = "v0",
            updatedUtc = "2026-11-27T12:00:00Z",
            records = new[]
            {
                new ZonioAssemblyRequestRecord
                {
                    requestHash = "hash-alive",
                    operation = "create-unit",
                    unitId = "u_alive",
                    simInstanceId = "i99",
                    family = "radar",
                    response = new ZonioAssemblyRequestResponse
                    {
                        protocol = "v0",
                        requestId = "req_alive",
                        idempotencyKey = "k-alive",
                        runId = "run_rec_1",
                        operation = "create-unit",
                        status = "pending",
                        unitId = "u_alive",
                        simInstanceId = "i99",
                        createdUtc = "2026-11-27T12:00:00Z",
                        updatedUtc = "2026-11-27T12:00:00Z"
                    }
                },
                new ZonioAssemblyRequestRecord
                {
                    requestHash = "hash-gone",
                    operation = "create-unit",
                    unitId = "u_gone",
                    simInstanceId = "i100",
                    family = "radar",
                    response = new ZonioAssemblyRequestResponse
                    {
                        protocol = "v0",
                        requestId = "req_gone",
                        idempotencyKey = "k-gone",
                        runId = "run_rec_1",
                        operation = "create-unit",
                        status = "accepted",
                        unitId = "u_gone",
                        simInstanceId = "i100",
                        createdUtc = "2026-11-27T12:00:00Z",
                        updatedUtc = "2026-11-27T12:00:00Z"
                    }
                }
            }
        };
        File.WriteAllText(
            Path.Combine(tempStateDir, ZonioRequestStore.RequestsFileName),
            JsonSerializer.Serialize(persistedReqs, WorkshopProtocol.IndentedJsonOptions),
            Encoding.UTF8);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioAssemblyUpstream(mockPort, readOnly: false);
        mock.SetRun("run_rec_1");
        mock.AddSimInstance("i99", "radar", provision: false, baseTopic: "zonio/sim/fw_twin/radar/99");
        // i100 is intentionally absent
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

            ZonioAssemblyRequestResponse? rAlive = await WaitForAsync(
                () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + "/v0/zonio/requests/req_alive"),
                r => r.status == "confirmed" || r.status == "rejected",
                5000);
            ZonioAssemblyRequestResponse? rGone = await WaitForAsync(
                () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + "/v0/zonio/requests/req_gone"),
                r => r.status == "confirmed" || r.status == "rejected",
                5000);

            check("Kill/restart recovery confirms running simInstanceId in same runId without re-issuing fw.mount",
                rAlive != null && rAlive.status == "confirmed" && mock.MountCount == 0,
                $"status={rAlive?.status}, mounts={mock.MountCount}");

            check("Kill/restart recovery rejects missing simInstanceId with server-restarted-before-confirm",
                rGone != null && rGone.status == "rejected" && rGone.errorCode == "server-restarted-before-confirm" && mock.MountCount == 0,
                $"status={rGone?.status}, err={rGone?.errorCode}, mounts={mock.MountCount}");

            await host.StopAsync();
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestLinkBridgeCreateAndCapabilitiesAsync(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi046-link-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioAssemblyUpstream(mockPort, readOnly: false);
        mock.SetRun("run_link_1");
        mock.AddSimInstance("i1", "weather", provision: false, baseTopic: "zonio/sim/fw_twin/weather/1");
        mock.AddSimInstance("i2", "grow_led", provision: false, baseTopic: "zonio/sim/fw_twin/grow_led/1");
        mock.SetEvents(MakeTelemetryEvent("evt_1", 1.0));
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

            ZonioUnitsResponse? ready = await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.capabilities.canAssemble && u.units.Length >= 2,
                5000);
            check("viz-lab upstream sets capabilities.canLinkHttp=true",
                ready != null && ready.capabilities.canLinkHttp && ready.capabilities.upstreamKind == "viz-lab",
                ready == null ? "timeout" : $"canLinkHttp={ready.capabilities.canLinkHttp}, kind={ready.capabilities.upstreamKind}");

            var linkPayload = new
            {
                idempotencyKey = "wi046-link-1",
                kind = "link_bridge",
                sourceUnitId = "sim:i1",
                targetUnitId = "sim:i2",
                trigger = "presence"
            };
            (HttpStatusCode lCode, string lBody) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/links", linkPayload);
            ZonioAssemblyRequestResponse? lAcc = JsonSerializer.Deserialize<ZonioAssemblyRequestResponse>(lBody, WorkshopProtocol.JsonOptions);
            ZonioAssemblyRequestResponse? lTerm = lAcc != null
                ? await WaitForAsync(
                    () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + $"/v0/zonio/requests/{lAcc.requestId}"),
                    r => r.status == "confirmed" || r.status == "rejected",
                    5000)
                : null;

            ZonioUnitsResponse afterLink = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");
            bool linkRegistered = afterLink.links.Any(l =>
                l.kind == "link_bridge"
                && l.sourceUnitId == "sim:i1"
                && l.targetUnitId == "sim:i2"
                && l.state == "active"
                && !string.IsNullOrWhiteSpace(l.linkId));
            check("POST /v0/zonio/links (link_bridge) returns 202 -> confirmed, calls link.create, and registers active link in /v0/zonio/units",
                lCode == HttpStatusCode.Accepted
                && lTerm != null
                && lTerm.status == "confirmed"
                && mock.ObservedActions.Contains("link.create")
                && linkRegistered,
                $"code={lCode}, status={lTerm?.status}, err={lTerm?.errorCode}, links={afterLink.links.Length}");

            await host.StopAsync();
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestLinkBridgePlainAndRemoveAsync(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi049-link-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioAssemblyUpstream(mockPort, readOnly: false);
        mock.SetRun("run_link_plain_1");
        mock.AddSimInstance("i1", "weather", provision: false, baseTopic: "zonio/sim/fw_twin/weather/1");
        mock.AddSimInstance("i2", "grow_led", provision: false, baseTopic: "zonio/sim/fw_twin/grow_led/1");
        mock.SetEvents(MakeTelemetryEvent("evt_1", 1.0));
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

            await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.capabilities.canAssemble && u.capabilities.canLinkHttp && u.units.Length >= 2,
                5000);

            (HttpStatusCode badOpCode, string badOpBody) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/links", new
            {
                idempotencyKey = "wi049-bad-op-1",
                operation = "bogus",
                kind = "link_bridge",
                sourceUnitId = "sim:i1",
                targetUnitId = "sim:i2"
            });
            check("POST /v0/zonio/links rejects unsupported operation with 422 unsupported-link-operation",
                HasError(badOpCode, badOpBody, HttpStatusCode.UnprocessableEntity, "unsupported-link-operation"),
                $"{badOpCode}: {badOpBody}");

            (HttpStatusCode tooLongCode, string tooLongBody) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/links", new
            {
                idempotencyKey = "wi049-long-plain-1",
                operation = "create",
                kind = "link_bridge",
                sourceUnitId = "sim:i1",
                targetUnitId = "sim:i2",
                trigger = "presence",
                matchPlain = "1",
                outputPlain = new string('x', 97)
            });
            check("POST /v0/zonio/links rejects outputPlain > 96 chars with 400 invalid-output-plain",
                HasError(tooLongCode, tooLongBody, HttpStatusCode.BadRequest, "invalid-output-plain"),
                $"{tooLongCode}: {tooLongBody}");

            (HttpStatusCode cCode, string cBody) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/links", new
            {
                idempotencyKey = "wi049-plain-create-1",
                operation = "create",
                kind = "link_bridge",
                sourceUnitId = "sim:i1",
                targetUnitId = "sim:i2",
                trigger = "presence",
                matchPlain = "1",
                outputPlain = "on"
            });
            ZonioAssemblyRequestResponse? cAcc = JsonSerializer.Deserialize<ZonioAssemblyRequestResponse>(cBody, WorkshopProtocol.JsonOptions);
            ZonioAssemblyRequestResponse? cTerm = cAcc != null
                ? await WaitForAsync(
                    () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + $"/v0/zonio/requests/{cAcc.requestId}"),
                    r => r.status == "confirmed" || r.status == "rejected",
                    5000)
                : null;

            ZonioUnitsResponse afterCreate = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");
            ZonioUnitLinkDef? createdLink = afterCreate.links.FirstOrDefault(l =>
                l.kind == "link_bridge"
                && l.sourceUnitId == "sim:i1"
                && l.targetUnitId == "sim:i2");

            bool payloadObserved = mock.ObservedLinkCreatePayloads.Any(p => p.MatchPlain == "1" && p.OutputPlain == "on");
            check("POST /v0/zonio/links forwards matchPlain/outputPlain to link.create and stores them in ZonioUnitLinkDef",
                cCode == HttpStatusCode.Accepted
                && cTerm != null
                && cTerm.status == "confirmed"
                && payloadObserved
                && createdLink != null
                && createdLink.matchPlain == "1"
                && createdLink.outputPlain == "on",
                $"code={cCode}, status={cTerm?.status}, payloadObserved={payloadObserved}, match={createdLink?.matchPlain}, out={createdLink?.outputPlain}");

            (HttpStatusCode missCode, string missBody) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/links", new
            {
                idempotencyKey = "wi049-rm-missing-1",
                operation = "remove",
                kind = "link_bridge",
                linkId = "link_does_not_exist"
            });
            check("POST /v0/zonio/links (operation=remove) returns 404 link-not-found for unknown linkId",
                HasError(missCode, missBody, HttpStatusCode.NotFound, "link-not-found"),
                $"{missCode}: {missBody}");

            string targetLinkId = createdLink?.linkId ?? "";
            using var ws = new ClientWebSocket();
            var wsUri = new Uri(baseUrl.Replace("http://", "ws://", StringComparison.Ordinal) + "/v0/events");
            await ws.ConnectAsync(wsUri, CancellationToken.None);

            (HttpStatusCode rCode, string rBody) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/links", new
            {
                idempotencyKey = "wi049-rm-ok-1",
                operation = "remove",
                kind = "link_bridge",
                linkId = targetLinkId
            });
            ZonioAssemblyRequestResponse? rAcc = JsonSerializer.Deserialize<ZonioAssemblyRequestResponse>(rBody, WorkshopProtocol.JsonOptions);
            ZonioAssemblyRequestResponse? rTerm = rAcc != null
                ? await WaitForAsync(
                    () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + $"/v0/zonio/requests/{rAcc.requestId}"),
                    r => r.status == "confirmed" || r.status == "rejected",
                    5000)
                : null;

            bool wsSawRemovedLink = false;
            using (var wsCts = new CancellationTokenSource(3000))
            {
                byte[] buf = new byte[16384];
                while (!wsCts.IsCancellationRequested && !wsSawRemovedLink)
                {
                    try
                    {
                        WebSocketReceiveResult res = await ws.ReceiveAsync(buf, wsCts.Token);
                        if (res.MessageType == WebSocketMessageType.Close)
                        {
                            break;
                        }
                        string msgText = Encoding.UTF8.GetString(buf, 0, res.Count);
                        using JsonDocument msgDoc = JsonDocument.Parse(msgText);
                        if (msgDoc.RootElement.TryGetProperty("type", out JsonElement tEl)
                            && tEl.GetString() == "zonio-units-delta"
                            && msgDoc.RootElement.TryGetProperty("removedLinkIds", out JsonElement remEl)
                            && remEl.ValueKind == JsonValueKind.Array)
                        {
                            foreach (JsonElement item in remEl.EnumerateArray())
                            {
                                if (item.GetString() == targetLinkId)
                                {
                                    wsSawRemovedLink = true;
                                    break;
                                }
                            }
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        break;
                    }
                }
            }

            ZonioUnitsResponse afterRemove = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");
            bool linkStillPresent = afterRemove.links.Any(l => l.linkId == targetLinkId);
            check("POST /v0/zonio/links (operation=remove) returns 202 -> confirmed, calls link.remove, emits WS removedLinkIds, and removes link from /v0/zonio/units",
                rCode == HttpStatusCode.Accepted
                && rTerm != null
                && rTerm.status == "confirmed"
                && mock.ObservedActions.Contains("link.remove")
                && mock.ObservedRemovedLinkIds.Contains(targetLinkId)
                && wsSawRemovedLink
                && !linkStillPresent,
                $"code={rCode}, status={rTerm?.status}, wsRemoved={wsSawRemovedLink}, stillPresent={linkStillPresent}");

            await host.StopAsync();
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestConfigGateSelfConfigRetryAsync(
        string repoRoot,
        Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi046-sc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockZonioAssemblyUpstream(mockPort, readOnly: false);
        mock.SetRun("run_sc_1");
        mock.GateSelfConfigFailuresRemaining = 2;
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

            await WaitForAsync(
                () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                u => u.capabilities.canAssemble,
                5000);

            var createPayload = new
            {
                idempotencyKey = "wi046-sc-growled-1",
                family = "grow_led",
                provision = true,
                autoGateConfig = true,
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "f0-s0" }
            };
            (HttpStatusCode cCode, string cBody) = await PostJsonRawAsync(http, baseUrl + "/v0/zonio/units", createPayload);
            ZonioAssemblyRequestResponse? cAcc = JsonSerializer.Deserialize<ZonioAssemblyRequestResponse>(cBody, WorkshopProtocol.JsonOptions);
            ZonioAssemblyRequestResponse? cTerm = cAcc != null
                ? await WaitForAsync(
                    () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + $"/v0/zonio/requests/{cAcc.requestId}"),
                    r => r.status == "confirmed" || r.status == "rejected",
                    10000)
                : null;

            int selfConfigCalls = mock.ObservedActions.Count(a => a == "gate.selfconfig");
            check("configgate gate.selfconfig retries after transient HTTP 400 and confirms grow_led provision=true",
                cCode == HttpStatusCode.Accepted
                && cTerm != null
                && cTerm.status == "confirmed"
                && selfConfigCalls == 3,
                $"code={cCode}, status={cTerm?.status}, err={cTerm?.errorCode}, selfConfigCalls={selfConfigCalls}");

            await host.StopAsync();
        }
        finally
        {
            await mock.DisposeAsync();
            TryDeleteDir(tempStateDir);
        }
    }

    private static bool HasError(HttpStatusCode actualCode, string body, HttpStatusCode expectedCode, string expectedError)
    {
        if (actualCode != expectedCode)
        {
            return false;
        }
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("protocol", out JsonElement p) && p.GetString() == "v0"
                && doc.RootElement.TryGetProperty("error", out JsonElement e) && e.GetString() == expectedError;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<T?> WaitForAsync<T>(Func<Task<T>> fetch, Func<T, bool> predicate, int timeoutMs)
        where T : class
    {
        DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                T val = await fetch();
                if (predicate(val))
                {
                    return val;
                }
            }
            catch
            {
            }
            await Task.Delay(30);
        }
        return null;
    }

    private static async Task<T> GetJsonAsync<T>(HttpClient http, string url)
    {
        using HttpResponseMessage resp = await http.GetAsync(url);
        string body = await resp.Content.ReadAsStringAsync();
        return JsonSerializer.Deserialize<T>(body, WorkshopProtocol.JsonOptions)!;
    }

    private static async Task<(HttpStatusCode Status, string Body)> PostJsonRawAsync<T>(HttpClient http, string url, T payload)
    {
        string json = JsonSerializer.Serialize(payload, WorkshopProtocol.JsonOptions);
        using var content = new StringContent(json, Encoding.UTF8, "application/json");
        using HttpResponseMessage resp = await http.PostAsync(url, content);
        string body = await resp.Content.ReadAsStringAsync();
        return (resp.StatusCode, body);
    }

    private static async Task<T?> WaitForWsMessageAsync<T>(
        ClientWebSocket ws,
        string expectedType,
        Func<T, bool> predicate,
        CancellationToken ct) where T : class
    {
        byte[] buffer = new byte[16384];
        for (int i = 0; i < 40; i++)
        {
            using var ms = new MemoryStream();
            while (true)
            {
                WebSocketReceiveResult res = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                if (res.MessageType == WebSocketMessageType.Close)
                {
                    return null;
                }
                ms.Write(buffer, 0, res.Count);
                if (res.EndOfMessage)
                {
                    break;
                }
            }

            string text = Encoding.UTF8.GetString(ms.ToArray());
            using JsonDocument doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("type", out JsonElement t) && t.GetString() == expectedType)
            {
                T? parsed = JsonSerializer.Deserialize<T>(text, WorkshopProtocol.JsonOptions);
                if (parsed != null && predicate(parsed))
                {
                    return parsed;
                }
            }
        }
        return null;
    }

    private static int GetFreeTcpPort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static object MakeTelemetryEvent(string eventId, double simTimeSec) => new
    {
        eventId,
        tsWall = "2026-11-27T12:00:00Z",
        severity = "info",
        kind = "telemetry",
        summary = "tick",
        data = new { simTimeSec, pwmPct = 50.0, measuredLux = 900.0, canopyTempC = 23.0 }
    };

    private static void TryDeleteDir(string path)
    {
        if (!Directory.Exists(path))
        {
            return;
        }
        try
        {
            Directory.Delete(path, recursive: true);
        }
        catch
        {
        }
    }

    private sealed class MockZonioAssemblyUpstream : IAsyncDisposable
    {
        private sealed class MockInstance
        {
            public string InstanceId = "";
            public string Family = "";
            public string Base = "";
            public bool Provision;
            public bool Exited;
            public string Mac = "";
            public string ConfigStatus = "";
            public bool HasSchema;
        }

        private readonly int _port;
        private readonly bool _readOnly;
        private readonly object _gate = new();
        private HttpListener? _listener;
        private CancellationTokenSource? _cts;
        private Task? _loopTask;
        private int _disposed;

        private string _runId = "run_001";
        private int _nextInstNum = 1;
        private int _nextLinkNum = 1;
        private int _etagCounter = 1;
        private readonly List<MockInstance> _instances = new();
        private List<object> _events = new();

        public string BaseUrl => $"http://127.0.0.1:{_port}";
        public int MountCount { get; private set; }
        public int GateSelfConfigFailuresRemaining { get; set; }
        public ConcurrentBag<string> ObservedActions { get; } = new();
        public ConcurrentBag<(string? MatchPlain, string? OutputPlain)> ObservedLinkCreatePayloads { get; } = new();
        public ConcurrentBag<string> ObservedRemovedLinkIds { get; } = new();

        public MockZonioAssemblyUpstream(int port, bool readOnly)
        {
            _port = port;
            _readOnly = readOnly;
        }

        public void SetRun(string runId)
        {
            lock (_gate)
            {
                _runId = runId;
                _etagCounter++;
            }
        }

        public void AddSimInstance(string instanceId, string family, bool provision, string baseTopic)
        {
            lock (_gate)
            {
                _instances.Add(new MockInstance
                {
                    InstanceId = instanceId,
                    Family = family,
                    Base = baseTopic,
                    Provision = provision
                });
                _etagCounter++;
            }
        }

        public void SetEvents(params object[] events)
        {
            lock (_gate)
            {
                _events = new List<object>(events);
            }
        }

        public void Start()
        {
            _cts = new CancellationTokenSource();
            _listener = new HttpListener();
            _listener.Prefixes.Add(BaseUrl + "/");
            _listener.Start();
            _loopTask = Task.Run(() => ServeAsync(_listener, _cts.Token));
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
            {
                return;
            }
            try
            {
                _cts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
            if (_listener != null)
            {
                try
                {
                    _listener.Stop();
                    _listener.Close();
                }
                catch
                {
                }
                _listener = null;
            }
            if (_loopTask != null)
            {
                try
                {
                    await _loopTask;
                }
                catch
                {
                }
            }
            _cts?.Dispose();
        }

        private async Task ServeAsync(HttpListener listener, CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try
                {
                    ctx = await listener.GetContextAsync();
                }
                catch
                {
                    break;
                }

                string method = ctx.Request.HttpMethod;
                string path = ctx.Request.Url?.AbsolutePath ?? "/";
                string query = ctx.Request.Url?.Query ?? "";
                string reqBody = "";
                if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                {
                    using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                    reqBody = await reader.ReadToEndAsync(ct);
                }

                string json;
                int status = 200;

                lock (_gate)
                {
                    if (path == "/api/families")
                    {
                        if (_readOnly)
                        {
                            status = 404;
                            json = "{\"error\":\"not-found\"}";
                        }
                        else
                        {
                            json = JsonSerializer.Serialize(new object[]
                            {
                                new { id = "configgate", label = "configgate", mode = "provisioning", requiresGateProvisioning = (bool?)null },
                                new { id = "radar", label = "radar", mode = "seeded", requiresGateProvisioning = false },
                                new { id = "grow_led", label = "grow_led", mode = "seeded", requiresGateProvisioning = true }
                            });
                        }
                    }
                    else if (path == "/ai/v1/health")
                    {
                        json = JsonSerializer.Serialize(new
                        {
                            ok = true,
                            mode = _readOnly ? "grow-led-soak" : "standalone-lab",
                            scenarioId = "test",
                            run = new { runId = _runId, state = "running" }
                        });
                    }
                    else if (path == "/ai/v1/snapshot")
                    {
                        bool hasEtag = query.Contains("etag=", StringComparison.Ordinal);
                        string etag = $"etag-{_etagCounter}";
                        if (hasEtag && query.Contains($"etag={etag}", StringComparison.Ordinal))
                        {
                            json = JsonSerializer.Serialize(new { changed = false, etag });
                        }
                        else
                        {
                            var instList = _instances.Select(i => new
                            {
                                instanceId = i.InstanceId,
                                family = i.Family,
                                @base = i.Base,
                                mode = i.Family == "configgate" ? "provisioning" : "seeded",
                                provision = i.Provision,
                                exited = i.Exited,
                                mac = i.Mac
                            }).ToArray();

                            var pendList = _instances.Where(i => !string.IsNullOrEmpty(i.Mac)).Select(i => new
                            {
                                mac = i.Mac,
                                schema = i.HasSchema,
                                configStatus = i.ConfigStatus
                            }).ToArray();

                            object snap = new
                            {
                                run = new { runId = _runId, state = "running" },
                                instances = instList,
                                gate = new { connected = true, pending = pendList }
                            };
                            json = hasEtag
                                ? JsonSerializer.Serialize(new { changed = true, etag, snapshot = snap })
                                : JsonSerializer.Serialize(snap);
                        }
                    }
                    else if (path == "/ai/v1/summary")
                    {
                        json = JsonSerializer.Serialize(new { runId = _runId, total = 0, counts = new { bySeverity = new { warn = 0, error = 0 } } });
                    }
                    else if (path == "/ai/v1/events")
                    {
                        json = JsonSerializer.Serialize(new { runId = _runId, events = _events });
                        _events.Clear();
                    }
                    else if (path == "/ai/v1/gate/pending")
                    {
                        var devs = _instances.Where(i => !string.IsNullOrEmpty(i.Mac)).Select(i => new
                        {
                            mac = i.Mac,
                            schema = i.HasSchema,
                            configStatus = i.ConfigStatus
                        }).ToArray();
                        json = JsonSerializer.Serialize(new { connected = true, devices = devs });
                    }
                    else if (path == "/ai/v1/control" && string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase))
                    {
                        if (_readOnly)
                        {
                            status = 405;
                            json = "{\"error\":\"readonly\"}";
                        }
                        else
                        {
                            using JsonDocument bodyDoc = JsonDocument.Parse(reqBody);
                            string action = bodyDoc.RootElement.GetProperty("action").GetString() ?? "";
                            ObservedActions.Add(action);
                            if (action == "fw.mount")
                            {
                                MountCount++;
                                string fam = bodyDoc.RootElement.GetProperty("family").GetString() ?? "radar";
                                bool prov = bodyDoc.RootElement.TryGetProperty("provision", out JsonElement p) && p.ValueKind == JsonValueKind.True;
                                int num = _nextInstNum++;
                                string instId = $"i{num}";
                                string mac = prov && fam != "configgate" ? $"AA:BB:CC:DD:EE:{num:X2}" : "";
                                _instances.Add(new MockInstance
                                {
                                    InstanceId = instId,
                                    Family = fam,
                                    Base = $"zonio/sim/fw_twin/{fam}/{num}",
                                    Provision = prov,
                                    Mac = mac,
                                    HasSchema = !string.IsNullOrEmpty(mac)
                                });
                                _etagCounter++;
                                json = JsonSerializer.Serialize(new { ok = true, instanceId = instId });
                            }
                            else if (action == "gate.selfconfig")
                            {
                                if (GateSelfConfigFailuresRemaining > 0)
                                {
                                    GateSelfConfigFailuresRemaining--;
                                    status = 400;
                                    json = JsonSerializer.Serialize(new { error = "configgate-not-ready" });
                                }
                                else
                                {
                                    json = JsonSerializer.Serialize(new { ok = true });
                                }
                            }
                            else if (action == "link.create")
                            {
                                string? matchPlain = bodyDoc.RootElement.TryGetProperty("matchPlain", out JsonElement mp) && mp.ValueKind == JsonValueKind.String
                                    ? mp.GetString()
                                    : null;
                                string? outputPlain = bodyDoc.RootElement.TryGetProperty("outputPlain", out JsonElement op) && op.ValueKind == JsonValueKind.String
                                    ? op.GetString()
                                    : null;
                                ObservedLinkCreatePayloads.Add((matchPlain, outputPlain));
                                string linkId = $"link{_nextLinkNum++}";
                                json = JsonSerializer.Serialize(new { ok = true, link = new { linkId } });
                            }
                            else if (action == "link.remove")
                            {
                                string linkId = bodyDoc.RootElement.TryGetProperty("linkId", out JsonElement lid) && lid.ValueKind == JsonValueKind.String
                                    ? (lid.GetString() ?? "")
                                    : "";
                                ObservedRemovedLinkIds.Add(linkId);
                                json = JsonSerializer.Serialize(new { ok = true, removed = true });
                            }
                            else if (action == "gate.configcmd")
                            {
                                string mac = bodyDoc.RootElement.GetProperty("mac").GetString() ?? "";
                                MockInstance? target = _instances.FirstOrDefault(i => string.Equals(i.Mac, mac, StringComparison.OrdinalIgnoreCase));
                                if (target != null)
                                {
                                    target.ConfigStatus = "success";
                                    _etagCounter++;
                                }
                                json = JsonSerializer.Serialize(new { ok = true });
                            }
                            else if (action == "fw.stop")
                            {
                                string instId = bodyDoc.RootElement.GetProperty("instanceId").GetString() ?? "";
                                MockInstance? target = _instances.FirstOrDefault(i => i.InstanceId == instId);
                                if (target != null)
                                {
                                    target.Exited = true;
                                    _etagCounter++;
                                }
                                json = JsonSerializer.Serialize(new { ok = true, stopped = true });
                            }
                            else
                            {
                                json = JsonSerializer.Serialize(new { ok = true });
                            }
                        }
                    }
                    else
                    {
                        status = 404;
                        json = "{\"error\":\"not-found\"}";
                    }
                }

                byte[] bytes = Encoding.UTF8.GetBytes(json);
                ctx.Response.StatusCode = status;
                ctx.Response.ContentType = "application/json; charset=utf-8";
                ctx.Response.ContentLength64 = bytes.Length;
                await ctx.Response.OutputStream.WriteAsync(bytes, 0, bytes.Length, ct);
                ctx.Response.Close();
            }
        }
    }
}
