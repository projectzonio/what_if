# Zonio Lab (Realita 1): Protokol opakovatelného A/B experimentu (`tools/zonio-lab/`)

Ticket: `WI-029` · Navazující implementace: `WI-031` · Kontext: `D-019`, `D-029`, `D-038`, `D-043`, `wiki/concept/external-tools-zonio.md`.
Pravidlo hranice: `D:/workspace/zonio_app` se **neupravuje ani nekopíruje**; wrapper v `what_if/tools/zonio-lab/` spouští existující runner na místě a čte výstupy pouze read-only (`GET` / soubory).

---

## 1. Inventura `run-grow-led-soak.mjs` a `soak/*` (`zonio_app`)

Všechny cesty níže jsou relativní k `D:/workspace/zonio_app/simulace/fw_twin_cpp/`.

### 1.1 CLI argumenty a env proměnné
- **CLI (`viz/run-grow-led-soak.mjs:262-287`):**
  - `--contract <path>` (výchozí `viz/scenarios/soak/grow-led-v4-feasible.json`, `:35,264,270`)
  - `--duration-sec <N>` (`>= 30`, přepíše `contract.durationSec`, `:271,280-282,378`)
  - `--profile <id>` (výchozí `contract.defaultProfile` nebo první profil, `:272,379`)
  - `--resume <checkpoint.json>` (obnova z checkpointu pod `tempRoot`, `:273,390-396`)
  - `--bridge-port <1..65535>` / `--no-bridge` (výchozí `SOAK_BRIDGE_PORT || 4174`, `:266,274-275`)
  - `--verbose` (`:276`), `--allow-partial-pass` (exit `0` místo `2` při `PARTIAL_PASS`, `:277,1040-1041`)
  - **`--seed` v CLI neexistuje:** seed je dán pouze v kontraktu (`contract.seed`, `:436`; `viz/soak/scenario-contract.mjs:46-48`) a ve `worldConfig.time.seed` (`viz/worlds/grow-tent-regulation-soak-v2.json:10`).
- **Env proměnné (`viz/env.mjs:93-109`, `viz/run-grow-led-soak.mjs:266,608-623`):**
  - `SOAK_BRIDGE_PORT` (`:266`, výchozí `4174`), `MQTT_BROKER_URL`, `MQTT_BROKER_PORT`, `MQTT_USERNAME`, `MQTT_PASSWORD` (`viz/env.mjs:97-105`, přebíjejí `.env`, fallback `127.0.0.1:1883`).
  - Twin procesu se předávají `FWTWIN_NVS_FILE`, `FWTWIN_HTTP_PORT`, `FWTWIN_CHIP_ID`, `FWTWIN_WIFI_MAC` (`viz/run-grow-led-soak.mjs:610-621`).
  - `FWTWIN_TIME_SCALE` (`1..100000`, výchozí `1.0`) a `FWTWIN_LOOP_HZ` (výchozí `250`, `0` = vypnuto) existují v `arduino_shim/src/Arduino.cpp:71-75,113-125`, ale `run-grow-led-soak.mjs` je nenastavuje.
- **Cesty k `.exe` a výstupní složce (OMEZENÍ):**
  - `growLedV4Exe = build/fw_twin_grow_led_v4.exe` a `weatherExe = build/fw_twin_weather.exe` jsou **natvrdo** (`viz/run-grow-led-soak.mjs:406-407`), bez CLI/env přepínače — dnes **nelze** podsunout kandidátní binárku (např. `build/fw_twin_grow_led_v4_candidate.exe`) bez úpravy `zonio_app`.
  - `DEFAULT_TEMP_ROOT = temp/grow-led-v4-soak` je také **natvrdo** (`viz/run-grow-led-soak.mjs:36,386`).

### 1.2 Provenance, identita běhu a izolace souběhu
- **`fileProvenance(file)` (`viz/run-grow-led-soak.mjs:54-62,409-418`):** počítá `{ sha256, bytes, mtimeUtc }` pro `contract`, `growLedV4Binary`, `growLedV4BuildScript`, `weatherBinary` a přidává `git` (`FW` a `simulace` HEAD + dirty flag, `:38-52`).
- **Identita běhu (`viz/soak/run-coordinator.mjs:58-73,111-122`, `viz/soak/run-identity.mjs:3-10`):**
  - `allocateRunScope` generuje `runId = run_${scenarioId}_${YYYYMMDDHHMMSS}_${uuid16}`, složku `tempRoot/runs/<runId>/nvs/`, rezervuje volné loopback porty OS (`weatherGate`, `growLedGate`, `:19-29,67-72`) a kontroluje, že `tempRoot` leží na `D:\` (`:13-17`).
  - `deriveRunIdentity(scope.runId, family)` počítá ze SHA-256(`${runId}:${family}`) unikátní `FWTWIN_CHIP_ID` (`0x` + 6 hex) a `FWTWIN_WIFI_MAC` (`02:...`).
- **Izolace NVS a MQTT:** twiny startují s `--empty-nvs` (`:114`) a vlastním `FWTWIN_NVS_FILE` (`:610,618`). MQTT namespace je `zonio/sim/v4/${scope.runId.slice(-16)}` (`:527-529`, limit `char[64]` v FW, `:525`), takže dva souběžné běhy nekolidují v topicích ani při sdíleném brokeru.

### 1.3 Časová osa a měřené metriky
- **Časová osa:** `createScenarioTimeline` (`viz/soak/timeline.mjs:21-47`, `viz/run-grow-led-soak.mjs:534`) měří **wall-clock** (`Date.now()`). `worldConfig.time.speed` je `1` (`viz/worlds/grow-tent-regulation-soak-v2.json:10`, `viz/world/world-engine.mjs:10-11,389`). Plný `grow-led-v4-feasible.json` má `durationSec: 16200` (`4.5 h` wall-clock, `:5`); `dayCompression` (`viz/world/world-engine.mjs:83-88`) posouvá jen solární hodiny (výchozí `1`).
- **Měření a brány:**
  - `LexicographicMetrics` (`viz/soak/metrics.mjs:12-194`): `safety` (`expectationViolations`, `nonFinite`, `processExits`, `tempSourceGaps`, `aboveWakeupSec`, `aboveFailsafeSec`, `maxTempC`), `stability` (`maeC`, `p95AbsErrorC`, `tempStdDevC`, `targetCrossings`), `yield` (`meanPpfdUmolM2s`, `minPpfdUmolM2s`, `meanLightPct`, `dliMolM2`), `cost` (`pwmChanges`, `pwmTotalVariation`, `minPwmDwellSec`, `mqttReconnects`, `telemetryGaps`, `traceDropped`).
  - `createStreamingOracle` (`viz/soak/streaming-oracle.mjs:59-245`): vyhodnocuje `expectations` z kontraktu (`temperature_hard_cap`, `fail_closed_consistent`, `temperature_target_band`, `useful_light`, `pwm_chatter` v `grow-led-v4-feasible.json:38-44`) + `cursor_continuity` (`:142-152`).
  - `createReferenceTracker` (`viz/soak/reference-tracker.mjs:25-92`, `:439-464`): porovnává `airTempC` proti `referenceCurves` (`toleranceC: 1.5` v `grow-led-v4-feasible.json:48`).
  - `runtimeActions` (`:34-37`, `viz/run-grow-led-soak.mjs:869-913`): `weather.stop` (`12600s`) ověřuje fail-closed přechod (`temp_stale`, `effective === 0`) a `weather.restart` (`13500s`) obnovu.
  - Výstupy v `scope.runDir` (`:419-427`): `events.jsonl`, `expectations.jsonl`, `metrics.jsonl`, `reference-comparison.jsonl`, `background.log`, `checkpoint.json`, `report.json` (schéma `zonio-grow-led-v4-soak-report.v1`, verdikt `PASS | PARTIAL_PASS | FAIL`, `:1017-1032`).
  - Čtecí API mostu `:4174` (`viz/soak/read-only-bridge.mjs:16-57`, `viz/bridge-read-api.mjs:156-202`): pouze `GET /ai/v1/{health,snapshot,events,summary,chain,runs}`.

---

## 2. Protokol wrapperu `tools/zonio-lab/` (`what_if`)

### 2.1 Manifest běhu a provenance
Wrapper uloží ke každému běhu `<experimentDir>/runs/<runId>/manifest.json` (git-ignorované pod `artifacts/zonio-lab/`):
```json
{
  "schema": "whatif-zonio-ab-manifest.v1",
  "experimentId": "ab_20261127T104000Z_grow_led_v4",
  "role": "baseline | candidate | negative_control",
  "runId": "run_grow_led_v4_feasible_...",
  "createdUtc": "2026-11-27T10:40:00Z",
  "whatIfGitHead": "<sha>",
  "zonioGitHead": { "fw": "<sha>", "simulation": "<sha>", "fwDirty": false, "simulationDirty": false },
  "contract": { "path": "...", "sha256": "...", "scenarioId": "grow_led_v4_feasible", "profileId": "forced_nominal_80", "durationSec": 1800, "seed": "grow-led-v4-feasible-provisional-1" },
  "worldConfig": { "path": "...", "sha256": "...", "timeSeed": 4404 },
  "fwBinaries": {
    "grow_led": { "path": "...", "sha256": "...", "bytes": 0 },
    "weather": { "path": "...", "sha256": "...", "bytes": 0 }
  },
  "isolation": { "bridgePort": 4174, "mqttHost": "127.0.0.1", "mqttPort": 1883, "wireNamespace": "zonio/sim/v4/<last16>" },
  "zonioRunDir": "D:/workspace/zonio_app/simulace/fw_twin_cpp/temp/grow-led-v4-soak/runs/<runId>",
  "reportPath": ".../report.json"
}
```
Kontrola před startem: `manifest` ověří, že `zonioRunDir` i `artifacts/zonio-lab` leží na `D:\` (PD-007) a po skončení porovná `fwBinaries.*.sha256` proti `report.json -> git.*Binary.sha256`.

### 2.2 Izolace souběhu (A/B nebo dva paralelní běhy)
1. **Port mostu:** wrapper přidělí každému běhu vlastní `--bridge-port` (`4174` pro A, `4175` pro B, nebo dynamicky volný port > `4174`) — případně `--no-bridge`, pokud běží jen dávkově.
2. **MQTT broker a prefix:** `run-grow-led-soak.mjs` izoluje topicy přes `scope.runId.slice(-16)` (`:527`), `FWTWIN_CHIP_ID`/`FWTWIN_WIFI_MAC` (`run-identity.mjs:3-10`) a NVS (`run-coordinator.mjs:73`). Pro sdílený Mosquitto (`:1883`) drží wrapper souborový zámek `artifacts/zonio-lab/broker.lock` (nebo spustí izolovaný Mosquitto na jiném portu a předá `MQTT_BROKER_URL`/`MQTT_BROKER_PORT` přes env procesu, viz `viz/env.mjs:97-100`).
3. **Korelace `runId`:** wrapper předá `run-grow-led-soak.mjs` jednoznačné `--bridge-port`, po startu přečte `GET /ai/v1/health -> run.runId` (nebo diff adresáře `temp/grow-led-v4-soak/runs/`) a sváže `runId` s manifestem.

### 2.3 Vyhodnocení A/A a A/B + prahy
Všechny numerické prahy níže jsou **návrh, nezměřeno** (stanoví se až po prvním A/A měření nad dvěma běhy téže binárky):
- **Tvrdá brána (platí vždy):** oba běhy musí mít `observations > 0`, `fatal === null`, `safetyFailuresEver.length === 0`, `missingDue.length === 0`, `processExits === 0` (`report.json`).
- **A/A shoda (stejná binárka A₁ vs A₂):**
  - `|Δ mean(tempC)|` ≤ `0.25 °C` *(návrh, nezměřeno)*
  - `|Δ mean(ppfdUmolM2s)|` / `|Δ mean(lux)|` ≤ `3 %` *(návrh, nezměřeno)*
  - `|Δ mean(pwmPct)|` ≤ `2.0 p.b.` a `|Δ pwmChangesPerHour|` ≤ `4 / h` *(návrh, nezměřeno)*
  - `warnCount` (`nonBlockingFailureIds.length`) a `errorCount` (`blockingFailureIds.length`) shodné *(návrh, nezměřeno)*
  - ztracené vzorky (`tempSourceGaps === 0`, `cursor_continuity` bez `FAIL`, `telemetryGaps === 0`) *(návrh, nezměřeno)*
- **A/B porovnání (baseline A vs kandidát B):** používá lexikografické pořadí z `metrics.mjs:176` (`safety -> stability -> -yield -> cost`). Regrese v `safety` nebo překročení `A/A` šumového pásma směrem k horší `stability`/`cost` bez schváleného zlepšení = `FAIL`. Neúplný běh (`PARTIAL_PASS` bez `--allow-partial-pass`), výpadek MQTT nebo nekompletní `observations` = `INCONCLUSIVE`.

### 2.4 Negativní kontrola (`test-the-test`)
Wrapper musí umět spustit alespoň jednu povinnou negativní kontrolu, která **nesmí** skončit `PASS`:
1. **Ztráta senzorového vstupu bez obnovy / poškozený weather twin:** buď kontrakt s `weather.stop` bez `weather.restart` během fáze vyžadující `sensorValid == 1` / `useful_light`, nebo spuštění `fw_twin_weather_BUGGY.exe` (po doplnění CLI výběru binárky). Očekávaný výsledek: `FAIL` (`fail_closed_consistent` / `temp_stale` / `useful_light` violation) nebo `INCONCLUSIVE`, nikdy `PASS`.
2. **Syntetická degradace prahu (smoke check vyhodnocovače):** v unit testu `tools/zonio-lab/` podsunout `report.json` s `safetyFailuresEver` nebo překročeným `|Δ mean(tempC)|` — porovnávač musí vrátit `FAIL` (při `observations === 0` pak `INCONCLUSIVE`).

### 2.5 Evidence pro `pool.py` (kompaktní JSON + šablona outboxu)
Wrapper vygeneruje kompaktní `artifacts/zonio-lab/experiments/<experimentId>/summary.json` (git-ignorovaný plný log zůstává v `zonioRunDir`; do gitu/outboxu jde pouze souhrn + lokátor + SHA-256):
```json
{
  "schema": "whatif-zonio-ab-summary.v1",
  "experimentId": "ab_20261127T104000Z_grow_led_v4",
  "verdict": "PASS | FAIL | INCONCLUSIVE",
  "idempotencyKey": "<baselineRunId>__<candidateRunId>",
  "baseline": { "runId": "...", "fwSha256": "...", "verdict": "PASS", "eventsJsonl": ".../events.jsonl", "eventsSha256": "..." },
  "candidate": { "runId": "...", "fwSha256": "...", "verdict": "PASS", "eventsJsonl": ".../events.jsonl", "eventsSha256": "..." },
  "deltas": { "meanTempC": 0.0, "meanLux": 0.0, "meanPwmPct": 0.0, "pwmChangesPerHour": 0.0, "warnCount": 0, "errorCount": 0, "lostSamples": 0 }
}
```
- **Idempotence vůči `runId`:** `pool.py` / čtečka indexuje podle `(baseline.runId, candidate.runId)`; opakované načtení téhož páru `runId` nevytváří duplicitní záznam ani nový ticket.
- **Šablona bloku do outboxu / `pool.py review --evidence`:**
  - `Experiment: <experimentId> | Verdikt: PASS / FAIL / INCONCLUSIVE`
  - `Baseline: <runId> (fw_sha256: <8hex>) | Candidate: <runId> (fw_sha256: <8hex>)`
  - `Deltas: ΔtempC=..., Δlux=..., ΔpwmPct=..., Δchatter=..., warn=..., error=..., lost=...`
  - `Trace locator: <zonioRunDir>/events.jsonl (sha256: <8hex>)`

---

## 3. Mezery v `zonio_app` (návrh minimálních změn pro uživatele)

Následující mezery brání plnému A/B běhu dvou verzí FW bez zásahu do `zonio_app` (protože v `build/` už existují `fw_twin_grow_led_v4_candidate.exe` i `fw_twin_weather_candidate.exe`):
1. **Natvrdo zadrátované cesty k binárkám (`viz/run-grow-led-soak.mjs:406-407`):** přidat volitelné CLI/env `--grow-led-exe` (`SOAK_GROW_LED_EXE`) a `--weather-exe` (`SOAK_WEATHER_EXE`) se zachováním stávajících výchozích cest a zápisem skutečné cesty + SHA-256 do `provenance`.
2. **Natvrdo `DEFAULT_TEMP_ROOT` (`viz/run-grow-led-soak.mjs:36,386`):** přidat volitelné `--out-dir` (`SOAK_TEMP_ROOT`) s kontrolou `ensureDPath` (`run-coordinator.mjs:13-17`), aby šly stopy izolovat per experiment.
3. **Chybějící `--seed` override (`viz/run-grow-led-soak.mjs:262-287,436`):** volitelný `--seed` (přepíše `contract.seed` a zaznamená se do `report.json`), aby šel spouštět A/A/B sweep přes více seedů bez klonování celého JSON kontraktu.
