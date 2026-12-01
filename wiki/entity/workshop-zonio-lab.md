---
type: entity
sources:
  - architecture/workshop/ZONIO-AB-EXPERIMENT-PROTOCOL.md
  - agent_pool/shared/reviews/WI-029.md
  - tools/zonio-lab/zonio-lab.mjs
  - tools/zonio-lab/lib.mjs
  - tools/zonio-lab/test.mjs
  - tools/zonio-lab/contracts/negative-control-sensor-loss.json
  - agent_pool/shared/reviews/WI-031.md
  - tools/whatif-workshop/measure-reality1.ps1
  - tools/whatif-workshop/mock-zonio-upstream.mjs
  - agent_pool/shared/reviews/WI-034.md
  - experiments/zonio-lab-ab/RESULTS.md
  - experiments/zonio-lab-ab/summary.json
  - agent_pool/shared/reviews/WI-036.md
  - agent_pool/shared/reviews/WI-039.md
  - tools/zonio-lab/test-reality1-live.ps1
  - experiments/zonio-lab-ab/REALITY1-LIVE-E2E.md
  - agent_pool/shared/reviews/WI-044.md
  - agent_pool/shared/reviews/WI-046.md
updated: 2026-12-01
status: provisional
aliases:
  - Zonio Lab
  - A/B runner
  - zonio-lab.mjs
  - REALITY1-LIVE-E2E
---

# Dílna: Zonio Lab A/B runner a živý E2E test

Součást [[workshop]] (rozcestník); rozdělení `WI-068`.

## Zonio Lab: A/B runner a živý E2E
- **Opakovatelný A/B protokol a runner (`architecture/workshop/ZONIO-AB-EXPERIMENT-PROTOCOL.md`, `WI-029`, `WI-031`, `WI-034`, [[external-tools-zonio]]):** `run-grow-led-soak.mjs` v `zonio_app/simulace` (lokální commit `61a133b` schválený uživatelem 2026-11-27, bez pushe) izoluje `runId`, NVS (`--empty-nvs`), porty a MQTT prefix (`zonio/sim/v4/<last16>`), měří wall-clock (`time.speed = 1`) a nově podporuje zpětně kompatibilní `--grow-led-exe`/`SOAK_GROW_LED_EXE`, `--weather-exe`/`SOAK_WEATHER_EXE`, `--out-dir`/`SOAK_TEMP_ROOT` (vynucené `D:\` přes `ensureDPath`) a `--seed` (`50/50` soak unit testů). Wrapper `tools/zonio-lab/` (`zonio-lab.mjs`, `lib.mjs`, `contracts/negative-control-sensor-loss.json`, `9` unit testů v `test.mjs`) umí `run-aa`, `run-ab` (`--baseline-grow-led-exe`, `--baseline-weather-exe`, `--candidate-grow-led-exe`, `--candidate-weather-exe`, `--out-dir`, `--seed`), `run-negative` (`test-the-test`) a `compare`, zapisuje manifest (`whatif-zonio-ab-manifest.v1`) a `summary.json` (`whatif-zonio-ab-summary.v1`) s `idempotencyKey = <baselineRunId>__<candidateRunId>`, `fwPath`/`fwSha256`/`weatherPath`/`weatherSha256` a `seed`, vynucuje `D:\` (PD-007) a zámek `broker.lock`, a nastavuje `MQTT_BROKER_URL=127.0.0.1:1883` při zachování `.env` přihlašovacích údajů. Živě ověřeno `aa_wi031_live` (`PASS`, 30 s, `PARTIAL_PASS` povolen), `neg_wi031_live` (`observedVerdict: FAIL`, `testTheTestVerdict: PASS`) a `ab_wi034_live` (`INCONCLUSIVE`: baseline `PARTIAL_PASS` `15` pozorování, stávající `fw_twin_grow_led_v4_candidate.exe` z 2026-07-21 odmítl Gate config `500: {"status":"error"}`, `observations = 0`); všechny numerické prahy A/A a A/B jsou `provisional: true` („návrh, nezměřeno“).
- **Rozšíření Zonio Lab HTTP rozhraní (Krok 1, `WI-039`, `D:/workspace/zonio_app/simulace` lokální commit `c68dee6` bez pushe, [[external-tools-zonio]]):** do `ALLOWED_ACTIONS` v `fw_twin_cpp/viz/ai-routes.mjs` přidány `link.create`, `link.remove` a `fw.close` + ukládání volitelného `idempotencyKey` do `ai.control` + `GET /ai/v1/families` / `/api/fw-twin/families`; v `fw_twin_cpp/viz/server.mjs` přidány `linkCreateForSession`, `linkRemoveForSession` a `closeInstance` se zachováním `sim.assertSandboxPrefix` (`403` + `ai.control.rejected`) i existujících WS handlerů a `/api/families`; `9/9` route testů v `viz/test/ai-link-families-routes.test.mjs` a `ai-home-routes.test.mjs` (`2` pre-existující selhání `fw_twin_radar.exe` v celém adresáři mimo rozsah).
- **První živý E2E kouřový test Reality 1 (`WI-044`, opravy a zelený běh `WI-046`, `tools/zonio-lab/test-reality1-live.ps1`, `experiments/zonio-lab-ab/REALITY1-LIVE-E2E.md`, [[external-tools-zonio]]):** spuštěn reálný `viz/server.mjs` (`19` rodin, izolace přes `MQTT_BROKER_URL=127.0.0.1` + `MQTT_BROKER_PORT=1883`) ↔ `WhatIf.Workshop.Server` (`modules.reality1.v0.json`, `upstreamKind="viz-lab"`) ↔ `WhatIfWorkshop.exe` bez zásahu do `zonio_app`. Ve `WI-044` prošel Směr A (`weather`) a API roundtrip `provision=false`, zatímco `--workshop-reality1-assembly` (`grow_led`, `provision=true`) a `POST /v0/zonio/links` odhalily 3 odchylky od mocku. Ve `WI-046` opraveno: (1) `ZonioControlClient.PostGateSelfConfigWithRetryAsync` (`200 ms` retry do `10 s`, `návrh, nezměřeno`) + `WaitForConfigGateMqttReadyAsync` (čekání na `fw.console` `[MQTT] connected` po restartu `configgate`), (2) `ZonioUnitRegistry` nastavuje `canLinkHttp = true` pro `viz-lab` a `ZonioControlClient.ExecuteLinkAsync` implementuje `link_bridge` (`link.create` + `RegisterLink`), (3) `WorkshopAutomation.cs:226` přepnuto na `canLinkHttp ? "link_bridge" : "home_binding"`. Živý `test-reality1-live.ps1` po opravě prošel `overallOk: true` (vč. `directionB_unityToSim.ok == true` pro `grow_led` `provision=true` + `link_bridge` a `POST /v0/zonio/links` `202 -> confirmed`). Ve `WI-049` doplněno předávání `matchPlain`/`outputPlain` (validace `outputPlain.Length <= 96` -> `400 invalid-output-plain`) a `operation = "remove"` (`link.remove` -> `ZonioUnitRegistry.RemoveLink`, WS `zonio-units-delta` `removedLinkIds`, `404 link-not-found`, `501 link-http-unsupported`) v `WhatIf.Workshop.Server` i Unity klientu (`ZonioModels.cs`, `ZonioWorkshopClient.RemoveLink`, `ZonioBuildPanel` `Unlink Selected`), bez spouštění Unity Editor/Player (`compile-check.ps1` `0` chyb). Pozor při buildu klienta: `build-client.ps1` (`WorkshopBuilder.SetupAndBuild`) přepisuje `Workshop.unity` (nutno zkontrolovat/vrátit mimo scope).
- **Živé A/B ověření `*_candidate.exe` (`WI-036`, `experiments/zonio-lab-ab/`):** po doplnění `Preferences.cpp` do `build_grow_led_v4.ps1` v `zonio_app/simulace` (lokální commit `fdfb99a`, bez pushe) a přebuildění `fw_twin_grow_led_v4_candidate.exe` + `fw_twin_weather_candidate.exe` proběhl živý běh `ab_wi036_live` (`--duration-sec 30 --allow-partial-pass --seed wi036-ab-1`): obě větve (`baseline` i `candidate`) prošly Gate configem bez HTTP 500, `observations = 15` (`PARTIAL_PASS`), celkový verdikt `PASS` (`relMeanPpfdPct: null`, prahy `provisional: true`, plný 4,5h soak zůstává nezměřen).
