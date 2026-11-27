# Zonio Lab (Realita 1) — Lokální baseline a čtecí kontrakt `ZonioReadObserver`

Ticket: `WI-028` (`agent_pool/shared/briefs/WI-028.md`). Rozhodnutí: `D-019`, `D-029`, `D-038`, `D-043` (`decisions/DECISION_LOG.md:49,59,68,73`).
Závazná hranice: `WhatIf.Workshop.Server` (`127.0.0.1:5280`, `src/WhatIf.Workshop.Server/WorkshopServerHost.cs:137`) vůči `zonio_app` pouze čte (`HTTP GET` + read-only soubory stop); nic nezapisuje ani neposílá `POST /ai/v1/control`.

## 1. Tabulka zdrojů pravdy (ověřeno 2026-11-27)

### 1.1 Stav repozitářů
| Repozitář | Větev | `HEAD` SHA | Pracovní stav (`git status -s`) |
| --- | --- | --- | --- |
| `D:/workspace/zonio_app` | `master` | `0dbb343db1d5e3b1966d80da8ac902130a29dfa8` | čistý (0 změn) |
| `D:/workspace/what_if` | `main` | `ea68402ae42f23da1ba60d01e7a519d6db94b2e0` | špinavý jen soubory `agent_pool/` a `.planning/what-if/` od dispatchu `WI-027`/`WI-028` |
| `D:/workspace/race_game` | `main` | `82e6df006f44c175ddfdb47c49924e389dff15b2` | čistý (0 změn) |

### 1.2 Aktivní lokální služby a porty v `zonio_app`
| Služba | Vstupní bod | Port / protokol | Poznámka a stav |
| --- | --- | --- | --- |
| Hlavní backend (Node.js) | `vanilla_v1.11/src/server/server.js:44-46` | `:3000` HTTPS (`vanilla_v1.11/config.js:36`, `blocks/12-startup-lifecycle.js:202`) | Aktivní oracle; montuje read-only proxy `/api/ai-bridge/v1/*` (`blocks/09c-api-mounts.js:44`, `ai-bridge-routes.js:297-403`). |
| Rust port backendu | `rust/crates/zonio-config/src/lib.rs:334-336` | `:8081` HTTP / `:8444` HTTPS | Paralelní port; `/api/ai-bridge/v1*` v `rust/` **chybí** (ověřeno 0 výskytů v `rust/**/*.rs`). |
| C++ FW Twin Lab | `simulace/fw_twin_cpp/viz/server.mjs:1200-1201` | `:4173` HTTP + WS (`127.0.0.1` / `0.0.0.0`) | `ai-routes.mjs:312-380`: sdílené `/ai/v1/*` + `/api/fw-twin/*` + řízení `/ai/v1/control`. |
| Soak Read-Only Bridge | `simulace/fw_twin_cpp/viz/soak/read-only-bridge.mjs:16-56` | `:4174` HTTP (`127.0.0.1`, `SOAK_BRIDGE_PORT` v `run-grow-led-soak.mjs:266`) | Pouze `GET` (jinak `405`); spouští se z `run-grow-led-soak.mjs:563`. |
| Home Sim | `simulace/home/server.js:34-38` | `:5204` HTTP (`127.0.0.1`, `HOME_SIM_PORT`) | Celodomovní model a `/api/home-sim`. |

### 1.3 Supervisoři: `zonio-stack.js` vs. `pool-supervisor.js`
| Vlastnost | `tools/stack/zonio-stack.js` | `tools/agents/pool-supervisor.js` |
| --- | --- | --- |
| Role | Životní cyklus procesů (`dev`, `sim`, `bench`, `zonio-stack.js:15,79-145`) | Životní cyklus agentních oken (`claude`/`agy`, `pool-supervisor.js:1-44,60-86`) |
| Stav a zámky | `tools/.runtime/zonio-stack/registry.json` + `services/<id>.lease.json` (`zonio-stack.js:40,202-207,259`) | `artifacts/pool-supervisor/state.json` + `supervisor.pid` (`pool-supervisor.js:189,194,197`) + sdílený `gpu.lock` (`GPU_LOCK_SEC=120`, `pool-supervisor.js:504-505,556`) |
| `claim` / fronta | neřeší | `agent_pool/events.jsonl` (`pool-supervisor.js:192,1304-1306`) a `.planning/<proj>/task_pool.json` (`pool-supervisor.js:186,207-211`) |
| Heartbeat / živost | `isAlive(wrapperPid/childPid)` + `probeHealth` (`zonio-stack.js:159,195,334-337`) | `runs/<id>` `eventsFile` + `pidAlive(run.pid)` + `state.json` (`pool-supervisor.js:195,1333-1370`) |
| Výsledek běhu / `WAIT_USER` | `services/<id>.exit.json`, `logs/<id>.log` (`zonio-stack.js:261-262`) | `SUPERVISOR: DONE \| WAIT_USER` (`pool-supervisor.js:378`); alarm `{ alarm: 'wait' }` v `artifacts/pool-supervisor/alarms.jsonl` (`pool-supervisor.js:202,1347,1362`) |

### 1.4 AI pasti v `zonio_app` (nepoužívat jako zdroj pravdy pro FW/dům)
1. **Solax „House Sim“** (`vanilla_v1.11/solax_project/server.js:1-38`, `:3002`): FVE + baterie + agregovaná zátěž domu; nemá pokoje, ESP jednotky ani `fw_twin` smyčku.
2. **Solax Cloud V2 Mock** (`vanilla_v1.11/solax_project/versions/v7/cloud_server.js:15-17,208-221`, `:3003`): čtení má 5min cache (`CACHE_DURATION_MS`), ale aplikační `setInterval` pro simulaci efektu řídicích SET příkazů je zakomentovaný (`[DISABLED]`).
3. **Legacy JS FW Twin** (`simulace/fw_twin/README.md:1-35`): in-memory JS emulátor (`FakeClock`), nespouští C++ firmware ani `zonio_runtime` AES-CTR/HMAC.

## 2. Čtecí povrch `/ai/v1/*`, past `eventsSince` a stopy na disku

### 2.1 Sdílené endpointy `bridge-read-api.mjs` (`:4173` i `:4174`)
- `GET /ai/v1/health` (`bridge-read-api.mjs:161-164`): slučuje `health()` + `problems: { total, recent[<=3] }`. V `run-grow-led-soak.mjs:565-580` vrací `ok`, `mode: "grow-led-soak"`, `run: { runId, parentRunId, state, elapsedSec, remainingSec, phase }`, `scenarioId`, `profileId`, `durationSec`, `observations`, `broker`, `git`. V `ai-routes.mjs:147-158` vrací `mode: "standalone-lab"`, `run: { runId, state }`, `mounted`, `world`, `home`.
- `GET /ai/v1/snapshot[?fields=a.b,c&etag=<hash>]` (`bridge-read-api.mjs:144-151,165-173`): bez parametrů vrací syrový objekt `snapshot()` (`run`, `scenarioId`, `profileId`, `latestSafety`, `latestFirmware`, `oracle`, `reference`, `runtimeActionResults`, `git` v `run-grow-led-soak.mjs:581-600`). S `fields`/`etag` vrací `{ changed: false, etag }` při shodě 16znakové SHA-1 nebo `{ changed: true, etag, snapshot }`.
- `GET /ai/v1/events[?since=<eventId>&limit=500&kinds=...&minSeverity=...&summaryMatch=...]` (`bridge-read-api.mjs:65-76,174-180`): vrací `{ runId, events, filtered? }`, `MAX_EVENT_LIMIT = 5000` (`bridge-read-api.mjs:26`).
- `GET /ai/v1/summary[?since=<cursor>]` (`bridge-read-api.mjs:79-100,181-184`): vrací `{ runId, since, nextCursor, total, counts: { bySeverity, byKind }, problems: { total, recent[<=10] }, lastEvent }`.
- `GET /ai/v1/runs` (`bridge-read-api.mjs:189-192`): vrací `{ current: bus.runId, runs: string[] }` (adresáře `run_*` v `temp/grow-led-v4-soak/runs` nebo `viz/runs`).

### 2.2 Past `eventsSince` a detekce `cursor_gap`
- `event-bus.mjs:40-43,77-82`: kruhový buffer má `bufferMax = 20000`. Při `eventsSince(sinceEventId)` hledá `buffer.findIndex((e) => e.eventId === sinceEventId)`. Pokud kurzor vypadl z bufferu nebo patří jinému běhu (`idx === -1`), funkce tiše nastaví `startIdx = 0` a vrátí nejstarší dostupné události bez příznaku chyby.
- `vanilla_v1.11/src/server/ai-bridge-routes.js:155-230`: proxy parsuje `evt_(\d+)`, porovnává `firstSequence` vůči `requestedSequence + 1` (pro nefiltrovaný dotaz) a vrací `gap: { detected, reason, requestedCursor, expectedNext, actualFirst }` s důvody `cursor_replayed`, `cursor_gap`, `non_contiguous_batch` nebo `cursor_unverifiable`. `ZonioReadObserver` musí implementovat stejnou kontrolu i při přímém čtení `:4174`/`:4173`.

### 2.3 Layout uložených stop na disku
- Soak běhy (`run-grow-led-soak.mjs:36,420-426,551,1032`): adresář `simulace/fw_twin_cpp/temp/grow-led-v4-soak/runs/<runId>/` obsahuje po skončení `report.json` (schéma `zonio-grow-led-v4-soak-report.v1`, `verdict`, `expectationStates`, `metrics`, `referenceComparison`, `git`), `events.jsonl`, `metrics.jsonl`, `checkpoint.json` (případně `expectations.jsonl`, `reference-comparison.jsonl`, `background.log`, `nvs/`).
- Lab běhy (`server.mjs:78`): `simulace/fw_twin_cpp/viz/runs/<runId>/` obsahuje `report.json`, `checkpoint.json`, `mqtt-tap.jsonl`, `fw.console.log`, `expected-vs-observed.csv`.

## 3. Kontrakt `ZonioReadObserver` a `/v0/zonio/*` pro `WhatIf.Workshop.Server`

### 3.1 Registrace přes `ModuleRegistry` (návrh, nezměřeno)
- Nová role `WorkshopRoles.ZonioObserver = "zonio-observer"` (`src/WhatIf.Workshop/Modules.cs:9-14`).
- V Realitě 1 (`modules.v0.json` / `--modules-file`): `bindings` obsahuje `{ "role": "zonio-observer", "implementation": "http-read-v1" }`. V Realitě 2 se role do `ModuleSelection` neuvádí a observer se neresolvuje ani nespouští (`D-019`, `D-043`).

### 3.2 Stavový automat obnovy po znovupřipojení (návrh, nezměřeno)
Observer parsuje `evt_(\d+)` (shodně s `ai-bridge-routes.js:155-158`) a udržuje `knownRunId`, `lastSeq`, `lastEventId`, `lastEtag`:
1. **`CONTIGUOUS`**: `payload.runId == knownRunId` a (`events.Length == 0` nebo `firstSeq == lastSeq + 1` a batch je souvislý). Připojí vzorky do série, posune `lastEventId`/`lastSeq`, `connectionState = "live"`.
2. **`CURSOR_EVICTED`**: `payload.runId == knownRunId`, ale `firstSeq > lastSeq + 1`, `firstSeq <= lastSeq`, nebo mezera uvnitř dávky. Zakáže slepé navázání: zvýší `gapCount`, vyčistí/označí neúplný úsek vzorkem `quality = "gap"`, zavolá plný `GET /ai/v1/snapshot` + `GET /ai/v1/summary`, nastaví `resyncRequired = true`.
3. **`NEW_RUN`**: `payload.runId != knownRunId`. Uzavře předchozí běh do seznamu `runs`, vyčistí sérii (`resetSeries = true`), stáhne plný `snapshot` + `summary`, aktualizuje `knownRunId` a odešle WS `zonio-state`.
4. **`FINISHED_ARCHIVE`**: Upstream `:4174`/`:4173` neodpovídá (nebo hlásí konec), ale v `runs/<runId>/report.json` je uzavřený report (`run-grow-led-soak.mjs:1032`). Načte archivní metriky a verdikt, `connectionState = "archived"`.
5. **`UPSTREAM_OFFLINE`**: Timeout / `ECONNREFUSED` na upstreamu a žádný nový uzavřený report. Drží poslední `runId` se stavem `connectionState = "offline"` a `staleSinceUtc`; nikdy nehlásí zdravý klidový stav.

### 3.3 Schémata DTO (`ProtocolModels.cs` konvence — návrh, nezměřeno)
Všechna DTO jsou `[Serializable] public sealed class` s veřejnými camelCase poli pro `System.Text.Json` (`IncludeFields = true`) i Unity `JsonUtility` (`src/WhatIf.Workshop.Server/ProtocolModels.cs:11-38`) a nesou kořenové `protocol = "v0"`:
- **`GET /v0/zonio/state` (`ZonioStateResponse`)**:
  `protocol`, `connectionState` (`live|archived|offline`), `syncMode` (`contiguous|cursor_evicted|new_run|archive|offline`), `resyncRequired` (`bool`), `lastEventId`, `gapCount` (`int`), `updatedUtc`, `staleSinceUtc`, `dashboardUrl`, `runId`, `mode`, `runtimeVersion`, `fwBuildSha`, `scenarioId`, `scenarioHash`, `seed`, `configHash`, `inputDatasetHash`, `simTimeSec` (`double`, `-1` bez virtuálního času), `simTick` (`long`), `pwmPct` (`double`), `measuredLux` (`double`), `canopyTempC` (`double`), `ambientTempC` (`double`), `safetyMode`, `sampleQuality` (`ok|stale|fault|gap`), `warnCount` (`int`), `errorCount` (`int`), `verdict` (`RUNNING|PASS|PARTIAL_PASS|FAIL|INCONCLUSIVE`), `labActivityState`, `activeTicketId`, `pendingDecisionSummary`.
- **`GET /v0/zonio/series?sinceSeq=<n>&maxPoints=600` (`ZonioSeriesResponse`)**:
  `protocol`, `runId`, `resetSeries` (`bool`), `points` (`ZonioSeriesPoint[]`: `seq`, `tsWall`, `simTimeSec`, `pwmPct`, `measuredLux`, `canopyTempC`, `quality`).
- **`GET /v0/zonio/runs` (`ZonioRunsResponse`)**:
  `protocol`, `currentRunId`, `runs` (`ZonioRunSummary[]`: `runId`, `scenarioId`, `profileId`, `verdict`, `durationSec`, `observations`, `baselineRunId`, `candidateRunId`, `evidencePath`).
- **`WS /v0/events` (`ZonioStateEventMessage`)**:
  rozšiřuje `WorkshopServerHost.cs:382-396` o rámec `protocol = "v0"`, `type = "zonio-state"`, `state` (`ZonioStateResponse`), posílaný při změně stavu/vzorku (návrh throttle max `4 Hz` — nezměřeno).

### 3.4 Read-only mapování `task_pool.json` + `alarms.jsonl` na `labActivityState` (návrh, nezměřeno)
| Zdroj v `what_if` / `pool-supervisor` | Podmínka | `labActivityState` |
| --- | --- | --- |
| `artifacts/pool-supervisor/alarms.jsonl` (`pool-supervisor.js:202,1347`) | neuzavřený záznam `alarm: "wait"` (`WAIT_USER`) | `waiting_user` |
| HTTP `:4174`/`:4173` `/ai/v1/health` | `ok == true` a přibývají události / `observations > 0` | `measuring` |
| HTTP `:4174`/`:4173` nebo `pool-supervisor/state.json` | proces běží (`state == "initializing"` nebo živý worker `pid`), bez vzorků | `process_alive` |
| `.planning/what-if/task_pool.json` | aktivní ticket v `in_progress` bez živého běhu | `ticket_claimed` |
| upstream nedostupný + existuje poslední `runId` | `UPSTREAM_OFFLINE` | `offline` |
| žádný aktivní ticket ani živý běh | výchozí klidový stav | `idle` |

## 4. Otevřená rozhodnutí pro uživatele (k rozhodnutí před/při `WI-030`)
1. **Upstream cesta `ZonioReadObserver`:** Číst přímo loopback `:4174`/`:4173`, nebo přes autentizovaný `/api/ai-bridge/v1/*` na `:3000` (`vanilla_v1.11/src/server/ai-bridge-routes.js:297`)?
   *Doporučení:* Přímý loopback `http://127.0.0.1:4174` (primárně pro soak) s volitelným přepnutím na `:4173` v konfiguraci modulu; `/api/ai-bridge/v1/*` na `:3000` vyžaduje session cookie/token (`authenticateToken`, `ai-bridge-routes.js:310`) a v `rust/` `:8081` chybí.
2. **Výchozí `dashboardUrl` pro tlačítko v Dílně:** `http://127.0.0.1:4173` (lab UI) vs `https://localhost:3000/home.html` (hlavní Zonio dashboard)?
   *Doporučení:* Konfigurovatelné v `ZonioObserver` volbách s výchozím `http://127.0.0.1:4173` při běhu z `fw_twin_cpp` a `https://localhost:3000` při běhu se stackem `zonio-stack.js`.
3. **Umístění Unity scény Reality 1 (`D:\workspace\race_game` vs oddělený Unity projekt na `D:`):** Řeší samostatný návrh mimo `WI-028`, zde jen zaznamenáno k uzavření před Unity UI ticketem.
