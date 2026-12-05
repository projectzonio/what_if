using System.Net;
using System.Text;
using System.Text.Json;
using WhatIf.Workshop.Server;

/// <summary>
/// WI-087 server tests: semantic opening IDs, spawnable windows/luminaires/wall-touch anchors,
/// anchor compatibility &amp; collision rejection, occupied parent rejection (<c>has-dependents</c>),
/// reload persistence, and delayed-mount reservation for <c>blind</c>.
/// </summary>
internal static class WorkshopMountTests
{
    public static async Task RunAllAsync(string repoRoot, Action<string, bool, string> check)
    {
        await TestSemanticOpeningsFixturesMountsAndReloadAsync(repoRoot, check);
        await TestDelayedBlindMountDoesNotDuplicateAsync(repoRoot, check);
    }

    private static async Task TestSemanticOpeningsFixturesMountsAndReloadAsync(string repoRoot, Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi087-mounts-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockMountUpstream(mockPort);
        mock.SetRun("run_wi087_1");
        mock.Start();

        string win1SpawnId = "";
        string win2SpawnId = "";
        string lumSpawnId = "";
        string touchSpawnId = "";
        string blindUnitId = "";
        string blindSpawnId = "";
        string lightUnitId = "";
        string lightSpawnId = "";
        string opening1Id = "";
        string opening2Id = "";

        try
        {
            await using (WorkshopServerHost host = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = tempStateDir,
                ModulesFilePath = Path.Combine(repoRoot, "data", "workshop", "modules.reality1.v0.json"),
                ZonioUpstreamUrl = mock.BaseUrl,
                ZonioPollIntervalMs = 50,
                SuppressConsoleLogging = true
            }))
            {
                await host.StartAsync();
                using var http = new HttpClient();
                string baseUrl = host.BaseUri.GetLeftPart(UriPartial.Authority);

                ZonioUnitsResponse? ready = await WaitForAsync(
                    () => GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units"),
                    u => u.capabilities.canAssemble && u.runId == "run_wi087_1",
                    5000);
                if (ready == null)
                {
                    check("WI-087 upstream readiness", false, "WaitForAsync timed out waiting for run_wi087_1");
                    return;
                }

                // 1) Semantic opening IDs on floor 0
                WorkshopMountsResponse? mounts0 = await GetJsonAsync<WorkshopMountsResponse>(http, baseUrl + "/v0/workshop/mounts?buildingId=building.skyscraper.v0&floorIndex=0");
                WorkshopOpeningDef? op1 = mounts0?.openings.FirstOrDefault(o => o.wallSide == "south" && Math.Abs(o.centerX - 4.0) < 0.1);
                WorkshopOpeningDef? op2 = mounts0?.openings.FirstOrDefault(o => o.wallSide == "south" && Math.Abs(o.centerX - 12.0) < 0.1);
                opening1Id = op1?.openingId ?? "";
                opening2Id = op2?.openingId ?? "";
                bool semanticOk = mounts0 != null
                    && opening1Id == "gen:building.skyscraper.v0:opening:f0:south:x4:z0"
                    && opening2Id == "gen:building.skyscraper.v0:opening:f0:south:x12:z0"
                    && mounts0.catalog.Any(c => c.definitionId == "window.facade.v0")
                    && mounts0.catalog.Any(c => c.definitionId == "luminaire.ceiling.v0")
                    && mounts0.catalog.Any(c => c.definitionId == "touch_anchor.wall.v0");
                check("WI-087 semantic opening IDs derived deterministically from building, floor, wall, position",
                    semanticOk,
                    $"op1={opening1Id}, op2={opening2Id}, openings={mounts0?.openings.Length}");

                // 2) Create and place two adjacent windows; duplicate opening fails with 409 opening-occupied
                var (w1Code, w1Resp) = await PostJsonAsync<WorkshopFixtureResponse>(http, baseUrl + "/v0/workshop/fixtures", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-w1-create",
                    definitionId = "window.facade.v0",
                    held = false,
                    buildingId = "building.skyscraper.v0",
                    floorIndex = 0,
                    targetKind = "opening",
                    openingId = opening1Id
                }));
                var (w2Code, w2Resp) = await PostJsonAsync<WorkshopFixtureResponse>(http, baseUrl + "/v0/workshop/fixtures", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-w2-create",
                    definitionId = "window.facade.v0",
                    held = false,
                    buildingId = "building.skyscraper.v0",
                    floorIndex = 0,
                    targetKind = "opening",
                    openingId = opening2Id
                }));
                var (wDupCode, wDupErr) = await PostJsonAsync<ErrorResponse>(http, baseUrl + "/v0/workshop/fixtures", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-wdup-create",
                    definitionId = "window.facade.v0",
                    held = false,
                    buildingId = "building.skyscraper.v0",
                    floorIndex = 0,
                    targetKind = "opening",
                    openingId = opening1Id
                }));
                win1SpawnId = w1Resp?.spawnId ?? "";
                win2SpawnId = w2Resp?.spawnId ?? "";
                bool windowsOk = w1Code == HttpStatusCode.OK && w2Code == HttpStatusCode.OK
                    && !string.IsNullOrEmpty(win1SpawnId) && !string.IsNullOrEmpty(win2SpawnId) && win1SpawnId != win2SpawnId
                    && (w1Resp?.fixture?.anchors.Any(a => a.anchorKind == "window_blind" && a.anchorId == win1SpawnId + ":blind") ?? false)
                    && wDupCode == HttpStatusCode.Conflict && wDupErr?.error == "opening-occupied";
                check("WI-087 adjacent windows placed in distinct semantic openings and duplicate rejected (409)",
                    windowsOk,
                    $"w1={w1Code}/{win1SpawnId}, w2={w2Code}/{win2SpawnId}, dup={wDupCode}/{wDupErr?.error}");

                // 3) Create luminaire (ceiling) + wall touch anchor; check collision
                var (lumCode, lumResp) = await PostJsonAsync<WorkshopFixtureResponse>(http, baseUrl + "/v0/workshop/fixtures", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-lum-create",
                    definitionId = "luminaire.ceiling.v0",
                    held = false,
                    buildingId = "building.skyscraper.v0",
                    floorIndex = 0,
                    targetKind = "ceiling",
                    x = 12.0,
                    z = 10.0
                }));
                var (lumColCode, lumColErr) = await PostJsonAsync<ErrorResponse>(http, baseUrl + "/v0/workshop/fixtures", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-lum-col",
                    definitionId = "luminaire.ceiling.v0",
                    held = false,
                    buildingId = "building.skyscraper.v0",
                    floorIndex = 0,
                    targetKind = "ceiling",
                    x = 12.3,
                    z = 10.2
                }));
                var (tCode, tResp) = await PostJsonAsync<WorkshopFixtureResponse>(http, baseUrl + "/v0/workshop/fixtures", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-touch-create",
                    definitionId = "touch_anchor.wall.v0",
                    held = false,
                    buildingId = "building.skyscraper.v0",
                    floorIndex = 0,
                    targetKind = "wall",
                    x = 7.7,
                    y = 1.3,
                    z = 0.3,
                    yawDeg = 0.0
                }));
                lumSpawnId = lumResp?.spawnId ?? "";
                touchSpawnId = tResp?.spawnId ?? "";
                bool fixturesOk = lumCode == HttpStatusCode.OK
                    && (lumResp?.fixture?.anchors.Any(a => a.anchorKind == "luminaire_relay" && a.anchorId == lumSpawnId + ":relay") ?? false)
                    && (lumResp?.fixture?.terminals.Length ?? 0) >= 4
                    && lumColCode == HttpStatusCode.Conflict && lumColErr?.error == "fixture-collision"
                    && tCode == HttpStatusCode.OK
                    && (tResp?.fixture?.anchors.Any(a => a.anchorKind == "wall_touch" && a.anchorId == touchSpawnId + ":touch") ?? false);
                check("WI-087 luminaire (relay anchor + terminals) and wall touch anchor placed with collision check",
                    fixturesOk,
                    $"lum={lumCode}/{lumSpawnId}(terms={lumResp?.fixture?.terminals.Length}), lumCol={lumColCode}/{lumColErr?.error}, touch={tCode}/{touchSpawnId}");

                // 4) Spawn blind held -> reject incompatible targets (slot, opening, luminaire anchor) -> mount on win1 -> reject duplicate blind
                var (cbCode, cbAccepted) = await PostJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + "/v0/zonio/units", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-blind-1",
                    expectedRunId = "run_wi087_1",
                    family = "blind",
                    definitionId = "blind",
                    held = true,
                    heldBy = "player",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "" }
                }));
                ZonioAssemblyRequestResponse? cbDone = cbCode == HttpStatusCode.Accepted && cbAccepted != null
                    ? await WaitForAsync(() => GetJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/requests/{cbAccepted.requestId}"),
                        r => r.status == "confirmed" || r.status == "rejected", 5000)
                    : null;
                if (cbDone == null || cbDone.status != "confirmed")
                {
                    check("WI-087 spawn held blind confirmed", false, $"cbCode={cbCode}, status={cbDone?.status ?? "null"}");
                    return;
                }
                blindUnitId = cbDone.unitId;
                blindSpawnId = cbDone.spawnId;

                var (badSlotCode, badSlotErr) = await PostJsonAsync<ErrorResponse>(http, $"{baseUrl}/v0/zonio/units/{blindUnitId}/placement", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-blind-bad-slot",
                    expectedRunId = "run_wi087_1",
                    expectedRevision = 1,
                    operation = "place",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, targetKind = "slot", slotId = "f0-s0" }
                }));
                var (badLumCode, badLumErr) = await PostJsonAsync<ErrorResponse>(http, $"{baseUrl}/v0/zonio/units/{blindUnitId}/placement", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-blind-bad-lum",
                    expectedRunId = "run_wi087_1",
                    expectedRevision = 1,
                    operation = "place",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, targetKind = "anchor", mountId = lumSpawnId + ":relay" }
                }));
                var (mountBCode, mountBResp) = await PostJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/units/{blindUnitId}/placement", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-blind-mount-w1",
                    expectedRunId = "run_wi087_1",
                    expectedRevision = 1,
                    operation = "place",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, targetKind = "anchor", mountId = win1SpawnId + ":blind" }
                }));
                // Idempotent replay + GET request check (WI-086 trap)
                var (mountBRepCode, mountBRep) = await PostJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/units/{blindUnitId}/placement", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-blind-mount-w1",
                    expectedRunId = "run_wi087_1",
                    expectedRevision = 1,
                    operation = "place",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, targetKind = "anchor", mountId = win1SpawnId + ":blind" }
                }));
                ZonioAssemblyRequestResponse? getBResp = mountBResp != null
                    ? await GetJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/requests/{mountBResp.requestId}")
                    : null;

                bool blindMountOk = badSlotCode == HttpStatusCode.UnprocessableEntity && badSlotErr?.error == "incompatible-target"
                    && badLumCode == HttpStatusCode.UnprocessableEntity && badLumErr?.error == "incompatible-target"
                    && mountBCode == HttpStatusCode.OK && mountBResp?.revision == 2
                    && mountBResp.parentSpawnId == win1SpawnId && mountBResp.openingId == opening1Id && mountBResp.mountId == win1SpawnId + ":blind"
                    && mountBRepCode == HttpStatusCode.OK && mountBRep?.parentSpawnId == win1SpawnId && mountBRep.openingId == opening1Id
                    && getBResp != null && getBResp.parentSpawnId == win1SpawnId && getBResp.mountId == win1SpawnId + ":blind";
                check("WI-087 blind rejects incompatible targets and mounts to window 1 with replay/GET identity",
                    blindMountOk,
                    $"badSlot={badSlotCode}/{badSlotErr?.error}, badLum={badLumCode}/{badLumErr?.error}, mount={mountBCode}/rev={mountBResp?.revision}/parent={mountBResp?.parentSpawnId}, get={getBResp?.mountId}");

                // Second blind cannot mount on already-occupied window 1 anchor
                var (cb2Code, cb2Accepted) = await PostJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + "/v0/zonio/units", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-blind-2",
                    expectedRunId = "run_wi087_1",
                    family = "blind",
                    definitionId = "blind",
                    held = true,
                    heldBy = "player",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "" }
                }));
                ZonioAssemblyRequestResponse? cb2Done = cb2Code == HttpStatusCode.Accepted && cb2Accepted != null
                    ? await WaitForAsync(() => GetJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/requests/{cb2Accepted.requestId}"),
                        r => r.status == "confirmed" || r.status == "rejected", 5000)
                    : null;
                if (cb2Done == null || cb2Done.status != "confirmed")
                {
                    check("WI-087 spawn second blind confirmed", false, "second blind confirm failed/timed out");
                    return;
                }
                var (occBCode, occBErr) = await PostJsonAsync<ErrorResponse>(http, $"{baseUrl}/v0/zonio/units/{cb2Done.unitId}/placement", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-blind2-occ-w1",
                    expectedRunId = "run_wi087_1",
                    expectedRevision = 1,
                    operation = "place",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, targetKind = "anchor", mountId = win1SpawnId + ":blind" }
                }));
                check("WI-087 second blind on occupied window 1 anchor rejected (409 anchor-occupied)",
                    occBCode == HttpStatusCode.Conflict && occBErr?.error == "anchor-occupied",
                    $"occB={occBCode}/{occBErr?.error}");

                // 5) Spawn light relay held -> reject window_blind anchor -> mount into luminaire_relay anchor
                var (clCode, clAccepted) = await PostJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + "/v0/zonio/units", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-light-1",
                    expectedRunId = "run_wi087_1",
                    family = "light",
                    definitionId = "light",
                    held = true,
                    heldBy = "player",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "" }
                }));
                ZonioAssemblyRequestResponse? clDone = clCode == HttpStatusCode.Accepted && clAccepted != null
                    ? await WaitForAsync(() => GetJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/requests/{clAccepted.requestId}"),
                        r => r.status == "confirmed" || r.status == "rejected", 5000)
                    : null;
                if (clDone == null || clDone.status != "confirmed")
                {
                    check("WI-087 spawn held light confirmed", false, "light confirm failed/timed out");
                    return;
                }
                lightUnitId = clDone.unitId;
                lightSpawnId = clDone.spawnId;

                var (badLightCode, badLightErr) = await PostJsonAsync<ErrorResponse>(http, $"{baseUrl}/v0/zonio/units/{lightUnitId}/placement", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-light-bad-win",
                    expectedRunId = "run_wi087_1",
                    expectedRevision = 1,
                    operation = "place",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, targetKind = "anchor", mountId = win2SpawnId + ":blind" }
                }));
                var (mountLCode, mountLResp) = await PostJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/units/{lightUnitId}/placement", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-light-mount-lum",
                    expectedRunId = "run_wi087_1",
                    expectedRevision = 1,
                    operation = "place",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, targetKind = "anchor", mountId = lumSpawnId + ":relay" }
                }));
                check("WI-087 light relay rejects window anchor and mounts into luminaire relay anchor",
                    badLightCode == HttpStatusCode.UnprocessableEntity && badLightErr?.error == "incompatible-target"
                    && mountLCode == HttpStatusCode.OK && mountLResp?.parentSpawnId == lumSpawnId && mountLResp.mountId == lumSpawnId + ":relay",
                    $"badLight={badLightCode}/{badLightErr?.error}, mountL={mountLCode}/parent={mountLResp?.parentSpawnId}");

                // 6) Occupied window & luminaire cannot be grabbed/moved/removed until dependents are unmounted
                var (rmOccWinCode, rmOccWinErr) = await PostJsonAsync<ErrorResponse>(http, $"{baseUrl}/v0/workshop/fixtures/{win1SpawnId}/remove", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-rm-occ-win1",
                    reason = "test"
                }));
                var (mvOccWinCode, mvOccWinErr) = await PostJsonAsync<ErrorResponse>(http, $"{baseUrl}/v0/workshop/fixtures/{win1SpawnId}/placement", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-grab-occ-win1",
                    expectedRevision = 1,
                    operation = "grab"
                }));
                var (rmOccLumCode, rmOccLumErr) = await PostJsonAsync<ErrorResponse>(http, $"{baseUrl}/v0/workshop/fixtures/{lumSpawnId}/remove", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-rm-occ-lum",
                    reason = "test"
                }));

                // Unmount blind from win1 -> move blind to win2 -> now win1 can be removed!
                var (grabBCode, _) = await PostJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/units/{blindUnitId}/placement", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-blind-grab",
                    expectedRunId = "run_wi087_1",
                    expectedRevision = 2,
                    operation = "grab",
                    heldBy = "player"
                }));
                var (rmFreeWinCode, _) = await PostJsonAsync<WorkshopFixtureResponse>(http, $"{baseUrl}/v0/workshop/fixtures/{win1SpawnId}/remove", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-rm-free-win1",
                    reason = "test-after-unmount"
                }));
                var (moveBToW2Code, moveBToW2Resp) = await PostJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/units/{blindUnitId}/placement", JsonSerializer.Serialize(new
                {
                    idempotencyKey = "wi087-blind-mount-w2",
                    expectedRunId = "run_wi087_1",
                    expectedRevision = 3,
                    operation = "place",
                    placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, targetKind = "anchor", mountId = win2SpawnId + ":blind" }
                }));

                check("WI-087 occupied parent remove/grab rejected (409 has-dependents) and succeeds after unmount",
                    rmOccWinCode == HttpStatusCode.Conflict && rmOccWinErr?.error == "has-dependents"
                    && mvOccWinCode == HttpStatusCode.Conflict && mvOccWinErr?.error == "has-dependents"
                    && rmOccLumCode == HttpStatusCode.Conflict && rmOccLumErr?.error == "has-dependents"
                    && grabBCode == HttpStatusCode.OK && rmFreeWinCode == HttpStatusCode.OK
                    && moveBToW2Code == HttpStatusCode.OK && moveBToW2Resp?.parentSpawnId == win2SpawnId && moveBToW2Resp.openingId == opening2Id,
                    $"rmOccW={rmOccWinCode}/{rmOccWinErr?.error}, mvOccW={mvOccWinCode}/{mvOccWinErr?.error}, rmOccL={rmOccLumCode}/{rmOccLumErr?.error}, rmFree={rmFreeWinCode}, moveW2={moveBToW2Code}/{moveBToW2Resp?.parentSpawnId}");

                await host.StopAsync();
            }

            // 7) Restart server in same stateDir (same runId) -> reload preserves fixtures, anchors, and parent-child mount links
            await using (WorkshopServerHost reloaded = WorkshopServerHost.Build(new WorkshopServerOptions
            {
                Port = 0,
                DataDir = Path.Combine(repoRoot, "data", "workshop"),
                StateDir = tempStateDir,
                ModulesFilePath = Path.Combine(repoRoot, "data", "workshop", "modules.reality1.v0.json"),
                ZonioUpstreamUrl = mock.BaseUrl,
                ZonioPollIntervalMs = 50,
                SuppressConsoleLogging = true
            }))
            {
                await reloaded.StartAsync();
                using var http2 = new HttpClient();
                string baseUrl2 = reloaded.BaseUri.GetLeftPart(UriPartial.Authority);

                ZonioUnitsResponse? ready2 = await WaitForAsync(
                    () => GetJsonAsync<ZonioUnitsResponse>(http2, baseUrl2 + "/v0/zonio/units"),
                    u => u.capabilities.canAssemble && u.runId == "run_wi087_1",
                    5000);
                if (ready2 == null)
                {
                    check("WI-087 reload preserves fixtures, anchors, terminals, and parent-child mount relations", false, "WaitForAsync timed out after reload");
                    return;
                }

                WorkshopMountsResponse? afterMounts = await GetJsonAsync<WorkshopMountsResponse>(http2, baseUrl2 + "/v0/workshop/mounts?buildingId=building.skyscraper.v0&floorIndex=0");
                ZonioUnitsResponse? afterUnits = ready2;

                ZonioUnitDescriptor? bReload = afterUnits?.units.FirstOrDefault(u => u.unitId == blindUnitId);
                ZonioUnitDescriptor? lReload = afterUnits?.units.FirstOrDefault(u => u.unitId == lightUnitId);
                WorkshopFixtureDescriptor? w2Reload = afterMounts?.fixtures.FirstOrDefault(f => f.spawnId == win2SpawnId);
                WorkshopFixtureDescriptor? lumReload = afterMounts?.fixtures.FirstOrDefault(f => f.spawnId == lumSpawnId);
                WorkshopFixtureDescriptor? tReload = afterMounts?.fixtures.FirstOrDefault(f => f.spawnId == touchSpawnId);

                bool reloadOk = afterMounts != null
                    && afterMounts.fixtures.All(f => f.spawnId != win1SpawnId)
                    && w2Reload != null && w2Reload.openingId == opening2Id
                    && lumReload != null && lumReload.terminals.Length >= 4
                    && tReload != null
                    && bReload != null && bReload.spawnId == blindSpawnId && bReload.parentSpawnId == win2SpawnId && bReload.openingId == opening2Id && bReload.mountId == win2SpawnId + ":blind" && bReload.revision == 4
                    && lReload != null && lReload.spawnId == lightSpawnId && lReload.parentSpawnId == lumSpawnId && lReload.mountId == lumSpawnId + ":relay" && lReload.revision == 2
                    && (w2Reload.anchors.FirstOrDefault()?.occupiedByUnitId == blindUnitId);

                check("WI-087 reload preserves fixtures, anchors, terminals, and parent-child mount relations",
                    reloadOk,
                    $"w2={w2Reload?.openingId}, bParent={bReload?.parentSpawnId}/rev={bReload?.revision}, lParent={lReload?.parentSpawnId}/rev={lReload?.revision}");

                await reloaded.StopAsync();
            }
        }
        finally
        {
            TryDeleteDir(tempStateDir);
        }
    }

    private static async Task TestDelayedBlindMountDoesNotDuplicateAsync(string repoRoot, Action<string, bool, string> check)
    {
        string tempStateDir = Path.Combine(repoRoot, "artifacts", "tmp", "wi087-blind-delay-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempStateDir);

        int mockPort = GetFreeTcpPort();
        await using var mock = new MockMountUpstream(mockPort);
        mock.SetRun("run_blind_delay_1");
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
                u => u.capabilities.canAssemble && u.runId == "run_blind_delay_1",
                5000);
            if (ready == null)
            {
                check("WI-087 delayed blind mount does not duplicate unit", false, "WaitForAsync timed out for readiness");
                return;
            }

            var mountGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var confirmGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            mock.SetGates(mountGate, confirmGate);

            var (cCode, accepted) = await PostJsonAsync<ZonioAssemblyRequestResponse>(http, baseUrl + "/v0/zonio/units", JsonSerializer.Serialize(new
            {
                idempotencyKey = "wi087-blind-delay-1",
                expectedRunId = "run_blind_delay_1",
                family = "blind",
                definitionId = "blind",
                held = true,
                heldBy = "player",
                placement = new { buildingId = "building.skyscraper.v0", floorIndex = 0, slotId = "" }
            }));
            if (cCode != HttpStatusCode.Accepted || accepted == null)
            {
                mountGate.TrySetResult();
                confirmGate.TrySetResult();
                check("WI-087 delayed blind mount does not duplicate unit", false, $"create failed: http={cCode}");
                return;
            }

            bool entered = await mock.WaitForMountEnteredAsync(5000);
            if (!entered)
            {
                mountGate.TrySetResult();
                confirmGate.TrySetResult();
                check("WI-087 delayed blind mount does not duplicate unit", false, "timed out waiting for fw.mount");
                return;
            }

            int p0 = mock.ObserverSnapshotPollCount;
            bool polledDuringMount = await mock.WaitForObserverPollsAsync(p0 + 3, 5000);
            ZonioUnitsResponse? duringMount = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");

            mountGate.TrySetResult();
            int p1 = mock.ObserverSnapshotPollCount;
            bool polledDuringConfirm = await mock.WaitForObserverPollsAsync(p1 + 3, 5000);
            ZonioUnitsResponse? duringConfirm = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");

            confirmGate.TrySetResult();
            ZonioAssemblyRequestResponse? confirmed = await WaitForAsync(
                () => GetJsonAsync<ZonioAssemblyRequestResponse>(http, $"{baseUrl}/v0/zonio/requests/{accepted.requestId}"),
                r => r.status == "confirmed" || r.status == "rejected",
                5000);
            if (confirmed == null || confirmed.status != "confirmed")
            {
                check("WI-087 delayed blind mount does not duplicate unit", false, $"confirm failed/timed out: {confirmed?.status ?? "null"}");
                return;
            }

            ZonioUnitsResponse? after = await GetJsonAsync<ZonioUnitsResponse>(http, baseUrl + "/v0/zonio/units");
            bool ok = polledDuringMount && polledDuringConfirm
                && duringMount != null && duringMount.units.Length == 0
                && duringConfirm != null && duringConfirm.units.Length == 0
                && after != null && after.units.Length == 1
                && after.units[0].unitId == accepted.unitId
                && after.units[0].family == "blind"
                && after.units[0].simInstanceId == "i1";
            check("WI-087 delayed blind mount does not duplicate unit (sim:i1 prevented)",
                ok,
                $"duringMount={duringMount?.units.Length}, duringConfirm={duringConfirm?.units.Length}, after={after?.units.Length}:{after?.units.FirstOrDefault()?.unitId}");

            await host.StopAsync();
        }
        finally
        {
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

    private sealed class MockMountUpstream : IAsyncDisposable
    {
        private HttpListener _listener = new();
        private readonly CancellationTokenSource _cts = new();
        private readonly object _gate = new();
        private string _runId = "run_1";
        private readonly List<(string Id, string Family, string BaseTopic)> _instances = new();
        private Task? _loop;
        private TaskCompletionSource? _mountGate;
        private TaskCompletionSource? _confirmGate;
        private readonly TaskCompletionSource _mountEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _pollCount;
        private int _etagSeq;
        private int _disposed;

        public string BaseUrl { get; private set; }
        public int ObserverSnapshotPollCount => Volatile.Read(ref _pollCount);

        public MockMountUpstream(int port)
        {
            BaseUrl = $"http://127.0.0.1:{port}";
            _listener.Prefixes.Add(BaseUrl + "/");
        }

        public void SetRun(string runId) { lock (_gate) { _runId = runId; _instances.Clear(); } }
        public void SetGates(TaskCompletionSource? mountGate, TaskCompletionSource? confirmGate) { lock (_gate) { _mountGate = mountGate; _confirmGate = confirmGate; } }
        public async Task<bool> WaitForMountEnteredAsync(int timeoutMs)
        {
            Task done = await Task.WhenAny(_mountEntered.Task, Task.Delay(timeoutMs));
            return done == _mountEntered.Task;
        }
        public async Task<bool> WaitForObserverPollsAsync(int targetCount, int timeoutMs)
        {
            DateTime deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
            while (DateTime.UtcNow < deadline)
            {
                if (Volatile.Read(ref _pollCount) >= targetCount) return true;
                await Task.Delay(15);
            }
            return false;
        }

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
            CancellationToken token = _cts.Token;
            _loop = Task.Run(async () =>
            {
                while (!token.IsCancellationRequested)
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
            string json = "{}";
            if (path == "/ai/v1/health")
            {
                lock (_gate) json = JsonSerializer.Serialize(new { ok = true, mode = "standalone-lab", runId = _runId });
            }
            else if (path == "/api/families" || path == "/ai/v1/families")
            {
                json = JsonSerializer.Serialize(new
                {
                    families = new[]
                    {
                        new { id = "light", label = "light", mode = "seeded", requiresGateProvisioning = false },
                        new { id = "blind", label = "blind", mode = "seeded", requiresGateProvisioning = false }
                    }
                });
            }
            else if (path == "/ai/v1/summary")
            {
                lock (_gate) json = JsonSerializer.Serialize(new { runId = _runId, total = 0, counts = new { bySeverity = new { warn = 0, error = 0 } } });
            }
            else if (path == "/ai/v1/snapshot")
            {
                string query = ctx.Request.Url?.Query ?? "";
                bool hasEtag = query.Contains("etag=", StringComparison.Ordinal);
                TaskCompletionSource? snapGate;
                lock (_gate) snapGate = hasEtag ? null : _confirmGate;
                if (snapGate != null)
                {
                    await snapGate.Task.WaitAsync(_cts.Token);
                }
                lock (_gate)
                {
                    var snapObj = new
                    {
                        run = new { runId = _runId },
                        instances = _instances.Select(x => new
                        {
                            instanceId = x.Id,
                            family = x.Family,
                            @base = x.BaseTopic,
                            mode = "seeded",
                            provision = false,
                            exited = false,
                            exitCode = 0
                        }).ToArray(),
                        gate = new { connected = false, pending = Array.Empty<object>() }
                    };
                    if (hasEtag)
                    {
                        Interlocked.Increment(ref _pollCount);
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
                lock (_gate) json = JsonSerializer.Serialize(new { runId = _runId, events = Array.Empty<object>() });
            }
            else if (path == "/ai/v1/control" && ctx.Request.HttpMethod == "POST")
            {
                using var sr = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                string body = await sr.ReadToEndAsync();
                using var doc = JsonDocument.Parse(body);
                string action = doc.RootElement.TryGetProperty("action", out var a) ? (a.GetString() ?? "") : "";
                if (action == "fw.mount")
                {
                    string fam = doc.RootElement.TryGetProperty("family", out var f) ? (f.GetString() ?? "light") : "light";
                    TaskCompletionSource? mGate;
                    string instId;
                    lock (_gate)
                    {
                        instId = $"i{_instances.Count + 1}";
                        _instances.Add((instId, fam, $"zonio/sim/fw_twin/{fam}/{_instances.Count + 1}"));
                        mGate = _mountGate;
                    }
                    _mountEntered.TrySetResult();
                    if (mGate != null) await mGate.Task.WaitAsync(_cts.Token);
                    json = JsonSerializer.Serialize(new { ok = true, instanceId = instId });
                }
                else if (action == "fw.stop")
                {
                    json = JsonSerializer.Serialize(new { ok = true });
                }
            }

            byte[] bytes = Encoding.UTF8.GetBytes(json);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            ctx.Response.ContentLength64 = bytes.Length;
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        }

        public async ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0) return;
            _cts.Cancel();
            try { _listener.Stop(); _listener.Close(); } catch { }
            if (_loop != null)
            {
                try { await _loop.WaitAsync(TimeSpan.FromSeconds(1)); } catch { }
            }
            _cts.Dispose();
        }
    }
}
