# Wiki log (append-only)

## 2026-11-16 — založení wiki what_if

- Wiki převzata z race_game (stránky o What If planetě, worldgenu, pracovním postupu, RAG a pastech harnessu); odkazy na Unity, KN5 a závodní část vypuštěny.
- Přidány [[what-if-project]], [[planetary-engine-research]], [[source-precedence]]; přepsány [[agent-skills]] a [[workflow-tools]].

## 2026-11-23 — Dílna a obří mrakodrap

- Nová stránka [[workshop]] (provisional): architektura W1 (WI-013..015), velikost a limity z WI-016, velkoměsto v Planetě 2.0.
- [[what-if-project]]: vztah k race_game (ADR-042 bod 6, odběr DLL/UPM, žádný fork).

## 2026-11-24 — ADR planetárního jádra (WI-010)

- [[planetary-engine-research]]: ADR-001..015 úplná, `decisions/PE_REGISTER.md` v `sources:`; přijaté ADR-001/008/010/013 podle rozhodnutí uživatele 2026-11-24.
- [[planetary-engine-research]]: `decisions/DECISION_LOG.md` (WI-021) v `sources:`, stav ADR opraven; RAG případ `wi-decision-log`.

## 2026-11-25 — dvě reality labu (D-029)

- [[workshop]], [[planetary-engine-research]]: uživatel uzavřel čas labu, RZ-03 a RZ-05 zavřené, ADR-010 bez bublin.
- [[planetary-engine-research]]: jazyk jádra Rust označen za konečný, RZ-01 uzavřen; `AGENTS.md` a README už nepíšou, že je jazyk otevřený.
- [[planetary-engine-research]]: D-030, C# kód se v první etapě neportuje.
- [[planetary-engine-research]]: D-031, jazyk jádra rozhodne A/B test WI-022.
- [[planetary-engine-research]]: D-031 upřesněno, A/B test WI-022 je Rust vs C# („c++“ nebylo doslova).
- [[whatif-core-rust]] (nová, WI-011), [[planetary-engine-research]]: ADR-016 schválen (WI-012).
- [[planetary-engine-research]]: MB a B1–B4 srovnané s DECISION_LOG (WI-023), RZ-07 uzavřen, R8 v MB, pravidlo úprav bez posunu řádků; RAG případ `wi-master-baseline`.
- [[what-if-planet-sector-contract]] (nová, WI-024), vazby z [[what-if-planet-anchors]] a [[what-if-planet-runtime]]; RAG případ `wi-planet-sector-contract`.
- [[whatif-core-rust]]: past `normalize` vrácené do lokální fyziky (review WI-022), výsledky běhů 1 a 2 neplatné; RAG případ `wi-normalize-feedback-trap`.
- [[agent-harness-traps]]: kódová stránka podprocesu (`tasklist` pod `-X utf8`, review WI-022 kolo 2); RAG případ `wi-subprocess-codepage-trap`.
- [[whatif-core-rust]]: past A/B měření po jednom procesu na stranu, prokládané bloky ABBA (review WI-022 kolo 3); RAG případ `wi-ab-interleave-trap`.
- [[workshop]]: obsah venkovních parcel `SiteLayout.cs` (WI-025), past minima parcely psaného zvlášť; RAG případ `wi-site-layout`.
- [[whatif-core-rust]], [[planetary-engine-research]]: výsledek A/B testu WI-022 (režie NE, D-032, zůstává Rust); RAG případ `wi-ab-result`.
- [[what-if-planet-sector-contract]], [[planetary-engine-research]]: D-033 (PLANET_SECTOR přijat, bitová shoda), D-034 (RZ-04), D-035 (RZ-06); RAG případ `wi-decisions-033-035`.
- [[workshop]], [[planetary-engine-research]], [[whatif-core-rust]], [[what-if-planet-sector-contract]]: D-036 (data pro vektory času), D-037 (USER-001 obojí), D-038 (Dílna ve dvou realitách, časová kapsle); RAG případ `wi-decisions-036-038`.
- [[workshop]], [[planetary-engine-research]], [[whatif-core-rust]]: D-039 (V1 varianta A, SPICE/JPL odloženo), D-040 (bez časové kapsle a bubliny); RAG případ `wi-decisions-039-040`.
- [[workshop]], [[planetary-engine-research]], [[agent-harness-traps]]: D-041 (rustfmt na D:), D-042 (ADR-001/002 po schválení WI-026), D-043 (fyzika reality 1 mimo server), PD-007 (disk C: nezapisovat ani nemazat); RAG případ `wi-decisions-041-043`.
- [[whatif-core-rust]], [[planetary-engine-research]]: WI-026 schválen (časové škály, vektory ERFA na kvantum, past UT1 v přestupné sekundě), D-042 účinné (ADR-001 bez podmínky, ADR-002 Accepted); RAG případy `wi-time-scales-v1`, `wi-ut1-leap-trap`.

## 2026-11-27 — import RG-237 (WI-027) a Zonio Lab Realita 1 (WI-028, WI-029)

- [[what-if-unity-vehicle-base]] (nová, WI-027), [[what-if-project]], [[workshop]]: import `engine-unity/WhatIf` a `src/NightRacer.*` / `tests/NightRacer.*` (`37/37` runnerů, 4× `compile-check`); RAG případ `wi-unity-vehicle-base`.
- [[workshop]], [[external-tools-zonio]]: Zonio Lab Realita 1 baseline a čtecí kontrakt `ZonioReadObserver` (`WI-028`, past `eventsSince` v `event-bus.mjs`) + protokol opakovatelného A/B experimentu (`WI-029`, mezera pevných `.exe` v `run-grow-led-soak.mjs`); RAG případy `wi-zonio-reality1-baseline`, `wi-zonio-ab-protocol`.
- [[workshop]], [[external-tools-zonio]]: schváleny `WI-030` (`ZonioReadObserver` v `WhatIf.Workshop.Server`, `/v0/zonio/*`, `WS zonio-state`, statický `/viewer/`, `modules.reality1.v0.json`) a `WI-031` (`tools/zonio-lab/` A/A + `test-the-test` negativní kontrola nad `run-grow-led-soak.mjs` bez úprav `zonio_app`); RAG případy `wi-zonio-observer-viewer`, `wi-zonio-lab-runner`.
- [[workshop]]: schváleny `WI-032` (Unity Realita 1: `ZonioHudPanel` uGUI + `Texture2D`/`Color32[]`, `ZonioDesk3D`, `ZonioLabBeacon`, kill/restart obnova, 1080p P95 `5.650`/`4.697 ms`, `311.08 MB`, HTTPS-only `dashboardUrl`) a `WI-033` (`WhatIf.Workshop.Server` konfigurovatelný upstream/prefix/Bearer env, HTTPS-only `dashboardUrl`, interaktivní read-only `/viewer/`); RAG případ `wi-zonio-unity-reality1-https`.
- [[workshop]], [[external-tools-zonio]]: schválen `WI-034` (`run-grow-led-soak.mjs` v `zonio_app/simulace` lokální commit `61a133b` se zpětně kompatibilními `--grow-led-exe`/`--weather-exe`/`--out-dir`/`--seed` + `tools/zonio-lab` `run-ab`, `9/9` unit testů; živý běh `ab_wi034_live` `INCONCLUSIVE`, protože `fw_twin_grow_led_v4_candidate.exe` z 2026-07-21 vrací `500` na Gate config); RAG případ `wi-zonio-lab-ab-candidate`.
- [[what-if-unity-vehicle-base]]: schválen `WI-035` (doplněny `[Ll]ibrary/`, `[Uu]ser[Ss]ettings/`, `[Tt]emp/`, `[Oo]bj/`, `[Bb]uild/`, `[Bb]uilds/`, `[Ll]ogs/`, `.utmp/` do `engine-unity/WhatIf/.gitignore`, `engine-unity/WhatIf/.gitignore` a `reviews/WI-035.md` v `sources:`); RAG případ `wi-unity-gitignore`.
- [[workshop]]: zapsáno `D-044` (`decisions/DECISION_LOG.md`, `decisions/USER_DECISIONS.md`): schválen rebuild `*_candidate.exe` v `zonio_app` + živé A/B (`WI-036`) a obousměrné sestavování jednotek v Dílně Reality 1 (rozšiřuje `D-019`/`D-043`, kontrakt `WI-037` / `ADR-017`).
- [[workshop]], [[planetary-engine-research]]: schválen `WI-037` (`architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md`, `decisions/ADR/ADR-017-workshop-bidirectional-units.md`): kontrakt obousměrného sestavování jednotek (`sim -> Unity` a `Unity -> sim`) s `idempotencyKey`, zachováním pojistek `agent-capabilities.v1.json` (`gate.configcmd` vs `gate.configcmd.real`), mezery `zonio_app` a rozpad na 3 kroky (`WI-038`..`WI-040`); RAG případ `wi-zonio-unit-assembly-contract`.
- [[workshop]], [[external-tools-zonio]]: schválen `WI-036` (`experiments/zonio-lab-ab/{RESULTS.md,summary.json}`, přebuilděné `fw_twin_grow_led_v4_candidate.exe` + `fw_twin_weather_candidate.exe` s lokálním commitem `fdfb99a` v `zonio_app/simulace` bez pushe, živý 30s běh `ab_wi036_live` `PASS` s `observations = 15` na obou větvích bez HTTP 500) a `WI-038` (`ZonioUnitRegistry`, `ZonioControlClient`, `ZonioRequestStore`, `modules.reality1.v0.json` role `zonio-unit-bridge`, `PROTOCOL-v0.md` + oprava ř. 5, `ZonioUnitBridgeTests.cs` pro Realitu 2 `404`, read-only `501`, `403` pojistky, `idempotencyKey` a kill/restart obnovu); RAG případy `wi-zonio-ab-live-candidate` a `wi-zonio-unit-bridge-server`.
- [[workshop]], [[external-tools-zonio]]: schváleny `WI-039` (`zonio_app/simulace` lokální commit `c68dee6` bez pushe: `link.create`, `link.remove`, `fw.close` a `/ai/v1/families` v `ai-routes.mjs`/`server.mjs` se zachováním `assertSandboxPrefix`, `9/9` route testů) a `WI-040` (Unity Dílna Realita 1: `ZonioModels.cs`, `WorkshopClient.cs` WS fronta, `ZonioWorkshopClient.cs`, `ZonioUnitAssembler.cs`, `ZonioBuildPanel.cs`, `measure-reality1-assembly.ps1` + `mock-zonio-upstream.mjs`, 1080p P95 `3.296`/`2.755 ms`, `292.6 MB`, 4× `compile-check.ps1`); RAG případy `wi-zonio-viz-link-families` a `wi-zonio-unity-unit-assembly`.
- [[workshop-elektro]] (nová, `WI-041`, `WI-042`), [[workshop]]: schváleny research tickety `WI-041` (`research/claude/wi041-elektro-architecture.md` — `ElectroComponentDef`/`ElectroTerminalDef`/`ElectroCableDef`, `ElectroBackboneGenerator` + `ElectroMutationLog`, trasy a prostupy, Realita 1 vs 2) a `WI-042` (`research/claude/wi042-elektro-mtp-hdo.md` — rozbor `research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg`, `FA01 400A`/`FU01`/`MTP1-3`/`ZS`/`ELM+BS`/`OR`/`HDO K1 -> N 0%` z `L1`, zákaz rozpojení sekundáru MTP bez zkratu v `ZS`, 7bodový checklist pro elektrikáře; bez stahování PDF); `WI-043` zůstává `blocked` do ruční validace uživatele; RAG případ `wi-workshop-elektro`.
- [[whatif-core-rust]]: schválen `WI-045` (`LeapTable::parse` povoluje jen skoky DTAI `±1` s / jinak `InvalidFormat`, `Ut1::to_utc` v mezeře záporné přestupné sekundy vrací `InvalidUtcSecond` místo `Before1972`, `rustfmt`/`clippy`/`v1_vectors.rs` + `37/37`); nález `follow-ups.md:70-71` uzavřen; RAG případ `wi-time-negative-leap-gap`.
- [[workshop]], [[external-tools-zonio]]: schválen `WI-044` (`tools/zonio-lab/test-reality1-live.ps1`, `experiments/zonio-lab-ab/REALITY1-LIVE-E2E.md` — první živý E2E běh proti `viz/server.mjs` `c68dee6` bez úprav `zonio_app`: Směr A `sim -> Unity` + API `create-unit`/`idempotencyKey`/přímý `link.create`/`remove`/`fw.close` prošly, odhaleny 3 odchylky v `ZonioControlClient.cs:436-452`, `ZonioUnitRegistry.cs` `canLinkHttp` a `WorkshopAutomation.cs:226`); RAG případ `wi-zonio-reality1-live-e2e`.
- [[workshop]]: schváleny `WI-047` (`PlotKinds.Range300 = "range-300"` v `SiteModel.cs`, zpětně kompatibilní `SiteLayoutGenerator.Range300PlotKind`, testy v `WhatIf.Workshop.Server.Tests/Program.cs`, uzavřen nález `follow-ups.md:63`) a `WI-046` (`PostGateSelfConfigWithRetryAsync` + `WaitForConfigGateMqttReadyAsync` v `ZonioControlClient.cs`, `canLinkHttp = true` pro `viz-lab` + `link_bridge` + `RegisterLink`, `WorkshopAutomation.cs:226`, živý E2E `test-reality1-live.ps1` `overallOk: true` vč. `directionB_unityToSim` `grow_led` `provision=true` a `POST /v0/zonio/links` `202 -> confirmed` bez zásahu do `zonio_app`); RAG případy `wi-workshop-plotkinds-range300`, `wi-zonio-live-e2e-link-bridge`.
- [[whatif-core-rust]]: schválen `WI-048` (diagnostika a optimalizace Kernel K2 `SpatialState::normalize`: příčinou `1,84×` rozdílu v `WI-022` nebylo CRT `floor` vs `vroundsd`, ale horká cesta bez `#[inline]` a zbytečné kopie `self`; `#[inline]` fast-path `[0, cell_size)` + `#[cold]` `normalize_slow` zkrátily K2 v krátkém ABBA běhu z `161,90 ms` na `102,72 ms`, `r = 1,81 -> 1,205` při bitově shodném `chk = 63944309435621255` a `0` `unsafe`; uzavřen nález `follow-ups.md:67`); RAG případ `wi-spatial-k2-normalize`.
- [[workshop]]: schváleny `WI-049` (`matchPlain`/`outputPlain` `<= 96` a `operation = "remove"` / `link.remove` -> `removedLinkIds` v `WhatIf.Workshop.Server` i Unity klientu `ZonioModels`/`ZonioWorkshopClient`/`ZonioBuildPanel`) a `WI-050` (`architecture/workshop/ZONIO-3D-BOARDS-PERIPHERALS.md`: ověřený inventář 6 SoC složek `zonio_app/fw/zrfw` + `espressif-board-capabilities.v1.json` + Zonio wiki a návrh parametrické 3D knihovny se svorkami `<unitId>:pin:<pinId>` a rozpadem implementačních ticketů); RAG případy `wi-zonio-link-remove-plain`, `wi-zonio-3d-boards-peripherals`.
- [[workshop]]: schválen `WI-051` (`data/workshop/zonio-boards.v0.json` pro 6 SoC, 12 modulů, 2 protoboardy, 18 `familyBindings`; `ZonioBoardCatalog.cs` + `GET /v0/zonio/board-catalog` `200`/`404`; zrcadlená `JsonUtility` DTO v `ProtocolModels.cs`/`ZonioModels.cs`; `ZonioBoardCatalogTests.cs`); RAG případ `wi-zonio-board-catalog`.
- [[workshop]]: schválen `WI-052` (`ZonioWorkshopClient.FetchBoardCatalogRoutine`, `ZonioBoardMeshBuilder` se sdílenými meshi/materiály a svorkami `<unitId>:pin:<pinId>` / `TryGetTerminalPosition`, `ZonioUnitAssembler`, `ZonioDesk3D` `AssemblyPad`; 1080p `measure-reality1.ps1` P95 `3.006`/`2.731 ms`, `315.0 MB`; nález `mock-zonio-upstream.mjs` bez `link.create` předán do `WI-053`); RAG případ `wi-zonio-3d-board-mesh-builder`.
- [[workshop]]: schválen `WI-053` (`ZonioDupontWireRenderer` — kvadratické Bézierovy oblouky `DupontWireSpec` s M/F koncovkami a signálovými barvami uvnitř jednotek i pro `ZonioUnitLinkDef`, `ActiveDupontWireCount` v `ZonioUnitAssembler`/`ZonioBuildPanel`, doplněno `link.create`/`link.remove` v `mock-zonio-upstream.mjs`; kompletní 1080p `measure-reality1-assembly.ps1` `confirmed` vč. `NEW_RUN` a Reality 2, P95 `3.049`/`2.593 ms`, `317.45 MB`; uzavřen nález `follow-ups.md:80`); RAG případ `wi-zonio-dupont-wire-renderer`.

## 2026-12-01 — paměťová vrstva (WI-054)

- Nová stránka [[memory-layer-hygiene]]: registr `tools/knowledge/memory-rules.v1.json` (11 pravidel, jeden vlastník), `tools/knowledge/audit-memory-layer.py` (PASS / FAIL / INVALID RUN) a test `tests/knowledge/test_audit_memory_layer.py`; skill `wi-cleanup`, subagenti `wi-explore` (haiku) a `wi-verify` (sonnet), runner přílohy `runner-claude.md` / `runner-agy.md`.
- `AGENTS.md`, `wi-orchestrator`, `wi-worker`, `agent_pool/README.md`, `.planning/what-if/README.md`: kopie pravidel nahrazené odkazy na PD-xxx; „no Unity ride“ nahrazeno PD-009; runner: Claude výchozí, agy volitelný podle limitů Claude (uživatel 2026-12-01).
- [[agent-skills]], [[orchestration-workflow]], [[external-tools-zonio]] doplněny odkazy.

## 2026-12-01 — review WI-054, runner Claude + agy paralelně

- Schválen `WI-054` (review `agent_pool/shared/reviews/WI-054.md`, živá mutace auditu → FAIL).
- [[memory-layer-hygiene]]: `.agents/skills.json` zpřístupní skilly `wi-*` pro agy (ověřeno živě se souborem a bez něj); `runner-agy.md` — výchozí Claude, workery Claude + agy paralelně (`routing.strategy: spread` v pool-supervisoru), kdy vynutit runner, povinnosti tahu na agy; outbox začíná řádkem `Runner:`.

## 2026-12-01 — review WI-061, podklad chyb Dílny

- Schválen `WI-061` (KN5 pryč z what_if, review `agent_pool/shared/reviews/WI-061.md`, guard probe reviewera `.kn5` → hygiene FAIL). [[what-if-planet-viewer]] a [[worldgen]]: poznámka WI-061 (bez `-Car`, `validate_dataset.py` odmítá kn5, `road_stats.py` pryč).
- Podklad `research/claude/dilna-defects-intake-20261201.md` (uživatel: „agy pipeline splnila úkoly jen povrchně“) promítnut do briefů WI-055 (subagent `wi-qa-run`, runner Claude), WI-056 (kurzor/Tab po `//panel`, popisek majáku) a WI-057 (X/I/N, ≥ 5 citací, výsledkový test u navržených ticketů).

## 2026-12-01 — D-047: hook modelu subagentů (T17), sdílené úložiště dat (T22, ADR-018)

- Nová stránka [[shared-asset-store]] (ADR-018): data mimo oba repozitáře, provenance v repu, fáze 1 junctiony (WI-063), fáze 2 přesun před vyřazením race_game.
- T17: `.claude/settings.json` — PreToolUse hook `pin-subagent-model.js --agents-dir "$CLAUDE_PROJECT_DIR/.claude/agents"`; PD-008 a `runner-claude.md` doplněny.

## 2026-12-01 — WI-057/058/060 research, WI-062 brána approve, směr Dílny

- [[workshop-elektro]] §3–4: R1 FVE/backup SolaX (`WI-058`), R3 `plan_maker` ↔ DTO (`WI-060`).
- [[workshop]]: per-unit telemetrie (`WI-057`) a rozpad WI-064..067; pravé panely se ruší (WI-056), dashboard = herní obrazovka (uživatel 2026-12-01).
- [[workflow-tools]]: `pool.py review-template`, brána `approve` (řádek verdiktu na kritérium), `trim-handover.py` exit 3/4 (`WI-062`).

## 2026-12-01 — WI-059 R2 Zonio FVE sim, WI-063 sdílené úložiště fáze 1

- [[workshop-elektro]] §5: plán upgradu FVE v Zonio sim (`WI-059`, Z1–Z4).
- [[shared-asset-store]]: fáze 1 hotová (`WI-063`) — resolver `store_paths.py`, `link-store.ps1`, `verify-store.py`, hygiene pravidlo; status `implemented`.

## 2026-12-01 — WI-056 konzole Dílny, WI-067 rework, GraphRAG tickety

- [[workshop-console]] (nová): konzole a oracle `console-*.json` (`WI-056`), preflight `-Upstream zonio` v reworku (`WI-067`).
- [[workshop]]: zdroje zrušených panelů odebrány, odkaz na konzoli.
- Uživatel 2026-12-01 (GraphRAG): tickety `WI-068` (indexace, isStale, rozdělení workshop.md) a `WI-069` (push dopadu do briefů); povinný `code-graph-cs.js` před editací kódu ve skillu `wi-worker` ([[agent-skills]]).

## 2026-12-02 — WI-067 Zonio preflight

- [[workshop]]: preflight `-Upstream zonio` (`zonio-preflight.ps1`, stavy `tcp_refused`/`tls_error`/`http_auth`/`mqtt_unreachable`, past loopback ConnectionRefused ~2 s), opravy `run-lab -Upstream mock` a `lab-oracle` reality2 (`WI-067`).

## 2026-12-01 — WI-068: rozdělení workshop.md

- [[workshop]] rozdělen (> 80 `sources:` ořezávalo `SOURCES_PER_PAGE=2`): rozcestník + [[workshop-site]], [[workshop-server]], [[workshop-units]], [[workshop-client]], [[workshop-zonio-lab]], [[workshop-qa-lab]]; každá ≤ 25 `sources:`, žádný zdroj nevypadl. Odkazy v [[external-tools-zonio]] a [[agent-skills]] přesměrovány.
- Telemetrie `WI-064` (po merge) patří do [[workshop-units]] (server/Zonio most) — doplní orchestrátor.

## 2026-12-02 — WI-068 review (orchestrátor)

- [[rag-knowledge-tools]]: sekce o indexaci (Unity cesta, `rust/`, `research/` …), `isStale` + `loadFreshGraph`, `expectedCodeCard`; pozor na jmennou resoluci hran (WI-069 Rework 1). RAG případ `wi068-code-graph-freshness`.

## 2026-12-02 — WI-069 review (orchestrátor)

- [[rag-knowledge-tools]]: sekce „Impact vlastněných cest“ (`brief-graph-check.py` Impact, `make-prompt.py` vkládá do promptu, filtr víceznačných hran namespace/projekt); `sources:` + testy a fixtura. [[review-tools]]: odkaz. RAG případ `wi069-impact-owned-paths`.

## 2026-12-02 — WI-071 review (orchestrátor)

- [[rag-knowledge-tools]]: sekce „Holý název C# typu → definující soubor“ (`SYMBOL_RANK_BONUS`, `symbol:definition`); `sources:` + `test_rag_symbol_rank.py`, review WI-071. RAG případ `wi071-symbol-rank-rule`.

## 2026-12-02 — WI-070 review (orchestrátor)

- [[workshop-client]]: sekce „HUD bez alokací za snímek“ (zdroj gen0 `WorkshopHud.OnGUI`, cache `GUIContent`, nápověda skrytá při otevřené konzoli; A/B/A reviewera −79 % gen0). RAG případ `wi070-hud-gen0`.

## 2026-12-02 — WI-073 review (orchestrátor)

- [[workshop-qa-lab]]: odstavec „Otisk zdrojů klienta“ (`build-stamp.ps1`, `whatif-build-stamp.json`, INVALID RUN na starém buildu, `-AllowStaleBuild`); `sources:` + `build-stamp.ps1`, `test-build-stamp.ps1`, `build-client.ps1`, `measure-reality1.ps1`, review WI-073. RAG případ `wi073-build-stamp`.

## 2026-12-02 — WI-074 review (orchestrátor)

- [[what-if-planet-surface]]: sekce „Časový test `SurfaceSector.Sample` v `check.ps1`“ (až 3 mediány, řádek `INFO RG-207`, práh 1,5 ms návrh, nezměřeno); `sources:` + review WI-074; backlink z [[workflow-tools]]. RAG případ `wi074-rg207-retry`.

## 2026-12-02 — WI-064 review, ZONIO-REQ-001 uzavřen (orchestrátor)

- [[workshop-units]]: sekce „Per-unit telemetrie a ovládání jednotky (`WI-064`)“ a „Požadavky do zonio_app (ZONIO-REQ)“; `sources:` + `ZonioTelemetry.cs`, `ZonioTelemetryTests.cs`, `telemetry-check.ps1`, review WI-064, `agent_pool/shared/requests/README.md`, ZONIO-REQ-001, PROTOCOL-v0. Backlinky z [[workshop-console]], [[workshop-qa-lab]], [[external-tools-zonio]]. RAG případ `wi064-unit-telemetry`.

## 2026-12-02 — WI-065 review kolo 2 (orchestrátor)

- [[workshop-console]]: odstavec „`//values` a `//control` v klientu (`WI-065`)“; `sources:` + review WI-065, `console-values.json`, `ZonioModels.cs`, `ZonioUnitAssembler.cs`. RAG případ `wi065-values-control`.

## 2026-12-02 — WI-066 review (orchestrátor)

- Nová stránka [[workshop-dashboard]] (`//dash`, `ZonioDashboardScreen.cs`, `DashCommands.cs`, oracle `console-dash.json`, review WI-066). Backlinky z [[workshop-console]] a [[workshop]]; index. RAG případ `wi066-dash`.

## 2026-12-02 — WI-072 review (orchestrátor)

- [[workshop-console]]: odstavec „Jednotka na slotu + štítek v záběru (`WI-072`)“, oprava zmínek o `console-values-unreadable.json`; `sources:` + review WI-072, `console-values-light.json`.
- [[workshop-units]]: sekce „Placement a slot (`WI-072`)“; `sources:` + review WI-072, `ZonioUnitAssembler.cs`; index. RAG případ `wi072-slot-placement`.

## 2026-12-02 — WI-075: orchestrační brány `orch-check.py` a `wiki-rag-gate.py`

- [[review-tools]]: přidán `orch-check.py` + `test_orch_check.py` (pre-review wrapper, `TEMP` na D:, tabulka ≤ 20 řádků + konec outboxu).
- [[rag-knowledge-tools]]: přidán `wiki-rag-gate.py` + `test_wiki_rag_gate.py` (dávková brána lint/build/eval, `--end` + audit/trim).
- [[agent-skills]]: `wi-orchestrator` přepnut na oba wrappery, `wiki-rag-gate.py` jednou na konci dávky, kontextový strop ~120k (návrh, nezměřeno); opravy `orchestrator-review.md` (bez vypisování startovacích promptů) a `rag-query.js` (duplicitní `search`). RAG případ `wi075-orch-gates`.

## 2026-12-02 — WI-076: QA nástroje Dílny

- [[workshop-qa-lab]]: `-OracleMutant` bez `ValidateSet` (env `WHATIF_ORACLE_MUTANT` + arg), selftest preflightu bez buildu (`-AllowStaleBuild`), stamp před slotem v `measure-reality1*`, offline scénář `console-dash-offline.json` s `expectUpstream: none` v `lab-oracle.ps1`, `WaitForStateAsync` 20 s; skill `wi-qa`. RAG případ `wi076-offline-oracle`.

## 2026-12-02 — WI-077 / WI-078: motokára a trať

- [[whatif-kart]]: procedurální motokára z headless Blenderu 5.2, deterministický glb (normalizace po exportu), balíček `assets/original/whatif-kart`. RAG případ `wi077-kart-model`.
- [[workshop-kart-track]]: trať na patře 5 v what_if Unity, box uvnitř smyčky, chodník od výtahu infieldem, oracle `kart-track-walk.json` + nové kroky `walk`/`elevator`/`posInRect` ([[workshop-qa-lab]]). RAG případ `wi078-kart-track`.

## 2026-12-02 — WI-079: motokára ve hře

- [[whatif-kart]]: sekce „Ve hře“ — `WorkshopKartBridge`, F nasednout, arcade-u2, kamera motokáry, oracle `kart-drive.json` + `kartOnScreen`. RAG případ `wi079-kart-drive`.

## 2026-12-02 — WI-080: model trati v2

- [[workshop-kart-track]]: sekce „Model v2“ — `GenerateV2`, `data/workshop/kart-track.v2.json`, 3 mimoúrovňová křížení, úrovně 0/4,5/9 m, bariéry tyres/guardrail, mosty s pilíři, náhled `kart-track-preview.py`. RAG případ `wi080-kart-track-v2`.

## 2026-12-02 — WI-081: trať v2 v Unity

- [[workshop-kart-track]]: sekce „Unity v2“ — StreamingAssets `Track/kart-track.v2.json`, `GenerateV2` bez fallbacku na v1, mosty, pilíře, sloupce pneumatik, svodidla, kolize 1,2 m na mostě, `player.log` počty, oracle `kart-track-walk` na v2. RAG případ `wi081-kart-track-v2-unity`.

## 2026-12-02 — WI-082: kolo motokárou v oraclu, kamera u bariéry, reality1 offline

- [[workshop-qa-lab]]: krok `kartAutopilot`, expecty `kartLaps`/`kartMaxY`/`kartMinY`, scénář `kart-lap.json` (reality1 i reality2), mutanty `kart-autopilot-off`/`kart-track-flat`/`kart-camera-wide`, `zonioPosts` v `lab-oracle.ps1`.
- [[whatif-kart]]: autopilot pure-pursuit s oknem ±20 m (křížení X1–X3), kolizní sféra kamery 0,05 m, `camera.default.json` jednou. RAG případ `wi082-kart-lap-autopilot`.

## 2026-12-03 — Paměťová vrstva: účinné pokyny uživatele 2026-12-03

- [[memory-layer-hygiene]]: novější pokyn má přednost (původní záznam + účinný stav s datem); orchestrace přímo přes Opus bez subagentů (PD-008, D-048, D-049); runner volí pipeline podle limitů (`runner-agy.md`); hold PD-010; registr `contradicts` pro stará znění + pravidlo `hold` (12 pravidel).
- [[agent-skills]], [[orchestration-workflow]], [[workshop]] (ovládání = konzole po WI-056), [[rag-knowledge-tools]] (nález GraphRAG → oprava WI-068; živý stav ticketu s `block_reason`), [[planetary-engine-research]] (ADR-017 bod 3 Accepted D-045). RAG případy `mem20261203-*` (top 1).

## 2026-12-05 — Audit úklidu paměťové vrstvy (dokončení)

- [[memory-layer-hygiene]]: hold PD-010 vynucuje `pool.py` (`execution_policy.hold`, `next` HOLD, `queue`/`handoff` odmítnou); audit cest pokrývá i `tools/knowledge/README.md` a [[rag-knowledge-tools]].
- [[rag-knowledge-tools]]: frontmatter se do vraceného úryvku nedává (skóruje dál), chunky dokumentu s bannerem historie nesou `historical` + `statusNote`; směr A rozdělí ID v dotazu (`ADR-017`); `evaluate_rag.py` umí `expectedGraphNeighbourAny`, `expectedSnippetAny`, `forbiddenSnippetAny`, `snippetTop`. RAG případy `mem20261205-*`.
- [[planetary-engine-research]] (ADR-010 bez bublin, D-029/D-040; zdroje ADR README a ADR-017), [[what-if-planet-engine]] (mandát z race_game → PD-001, otevřené).

## 2026-12-05 — WI-083 schválen (Zonio MQTT diagnostika)

- [[workshop-units]] § Živá diagnostika MQTT: FW přijímá jen crypto v2. ESP32 rodiny používají `deviceId = chipId << 8`, `light` přímo `chipId`. Zonio web padá na v1. Nezávislá sonda `zonio-mqtt-probe.mjs`. RAG případ `wi083-mqtt-deviceid`.

## 2026-12-05 — úklid paměťové vrstvy po D-051 (pokyn uživatele ~19:10)

- [[workshop-elektro]]: účinný stav z D-051 je nahoře (autorita FVE v Zonio Rust backendu, UPS místo průchozího backupu, SolaX Ultra a TriplePower, oprava průřezů ve WI-095, plan_maker ve WI-096). §3–§5 označují, co z WI-058/059/060 je překonané.
- `decisions/USER_DECISIONS.md` § 2026-11-28: u D1, E3/E4, průřezů, topologie záloh a R1–R3 je poznámka „Překonáno 2026-12-05, D-051“. Původní text zůstal beze změny.
- [[memory-layer-hygiene]], `AGENTS.md`, `wi-orchestrator`: hold PD-010 skončil 2026-12-05 (D-051) a mechanismus zůstává.

## 2026-12-05 — WI-095, WI-096 schváleny

- [[workshop-elektro]]: účinný stav doplněn z WI-095 (tabulka průřezů po obvodech, paralelní zdroje bez EPS a 4p ATS, vazební spínač, stavy S1–S6, E-FVE zrušeno, E-SOLAX obrácen na klienta Cloud sim v7) a WI-096 (plan_maker: přenáší se znalost, ne kód; ZPM-04 padá; model konstrukce řeší WI-098). `sources:` rozšířeny o oba dokumenty a reviews.

## 2026-12-05 — WI-098 schválen

- [[workshop-konstrukce]]: nová stránka z `research/claude/wi098-konstrukce-model.md` (model konstrukce v1, K0–K7, QK2–QK5). [[workshop-elektro]] na ni odkazuje a má ji v `sources:`.

## 2026-12-05 — WI-084 schválen

- [[workshop-units]]: nová sekce identita výskytu (`spawnId`, `revision`, `generation`), stavy připravenosti a past `CloneResponse` z Rework 1. `sources:` rozšířeny o `WorkshopSpawnService.cs`, `WorkshopSpawnTests.cs`, oracle `zonio-spawn-identity.json` a review WI-084.

## 2026-12-05 — WI-086 schválen

- [[workshop-units]]: nová sekce katalog Alt+G, držení `//spawn_id` a let do slotu; past replay identity a rezervace `simInstanceId` z Rework 1. `sources:` rozšířeny o `Placement/*`, oracle `spawn-catalog-placement.json` a review WI-086. RAG případ `wi086-catalog-placement`.

## 2026-12-06 — WI-087 schválen

- [[workshop-units]]: nová sekce okna, svítidla, žaluzie a montážní kotvy (sémantické ID otvoru, `WorkshopMountService`, `WorkshopFixtureManager`). `sources:` rozšířeny o mount/fixture soubory, oracle `zone-fixture-mounts.json` a review WI-087. RAG případ `wi087-fixture-mounts`.

## 2026-12-06 — WI-099 schválen

- [[workshop-units]]: nová sekce retry portu mock upstreamů (`MockUpstreamPort.cs`). `sources:` rozšířeny o helper a review WI-099. RAG případ `wi099-mock-upstream-port`.
