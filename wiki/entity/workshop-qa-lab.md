---
type: entity
sources:
  - tools/whatif-workshop/telemetry-check.ps1
  - research/claude/wi057-zonio-unit-telemetry.md
  - agent_pool/shared/reviews/WI-057.md
  - tools/whatif-workshop/run-lab.ps1
  - tools/whatif-workshop/lab-oracle.ps1
  - tools/whatif-workshop/zonio-preflight.ps1
  - tools/whatif-workshop/test-zonio-preflight.ps1
  - tools/whatif-workshop/oracle/console-dash-offline.json
  - tools/whatif-workshop/env.ps1
  - agent_pool/shared/briefs/WI-076.md
  - agent_pool/shared/reviews/WI-076.md
  - .claude/skills/wi-qa/SKILL.md
  - agent_pool/shared/reviews/WI-067.md
  - src/WhatIf.Workshop.Server/RequestLog.cs
  - engine-unity/WhatIf/Assets/Scripts/Workshop/WorkshopUiLog.cs
  - agent_pool/shared/reviews/WI-055.md
  - tools/whatif-workshop/build-stamp.ps1
  - tools/whatif-workshop/test-build-stamp.ps1
  - tools/whatif-workshop/build-client.ps1
  - tools/whatif-workshop/measure-reality1.ps1
  - agent_pool/shared/reviews/WI-073.md
  - tools/whatif-workshop/oracle/kart-lap.json
  - agent_pool/shared/reviews/WI-082.md
updated: 2026-12-02
status: provisional
aliases:
  - QA lab Dílny
  - run-lab.ps1
  - lab-oracle
  - zonio-preflight
  - per-unit telemetrie
  - build stamp
  - whatif-build-stamp.json
---

# Dílna: QA lab, per-unit telemetrie a preflight Zonio

Součást [[workshop]] (rozcestník); rozdělení `WI-068`.

## QA lab, telemetrie a preflight
- **QA lab Dílny (`WI-055`, skill `wi-qa`, [[agent-skills]]):** `tools/whatif-workshop/run-lab.ps1` (`-Upstream zonio|viz|mock|none`, `-DryRun`, `-Oracle <scénář>`, `-OracleMutant`) nastartuje server (`modules.reality1.v0.json`, request log `RequestLog.cs` do run adresáře), upstream a klienta (UI log `WorkshopUiLog.cs` vedle `-logFile`, nikdy `persistentDataPath`) a uklidí jen své procesy; oracle (`WorkshopAutomation.cs`, jen s `--oracle-scenario`) kliká na skutečná tlačítka s odemčeným kurzorem a raycastem (od `WI-056` hlavně kroky konzole `key`/`type`, scénáře `console-*.json`, [[workshop-console]]), `lab-oracle.ps1` křížově kontroluje logy a píše `oracle-result.json` PASS/FAIL/INVALID RUN (exit 0/1/3). Past: `build-client.ps1` před review; od WI-073 to hlídá otisk (níže). Run adresáře `artifacts/workshop-lab/runs/<runId>/`.
- **Per-unit telemetrie a směr Dílny (`WI-057`, `research/claude/wi057-zonio-unit-telemetry.md`, uživatel 2026-12-01):** hodnoty jednotek končí ve `fw-lab` (`/ai/v1/events` `mqtt.publish` `data.plain`); server je bude číst přes HTTP, bez MQTT klienta (§3.1). Rozpad: `WI-064` server (telemetrie + `POST /v0/zonio/units/{id}/control`), `WI-065` klient (`//values`, štítek), `WI-066` dashboard jako **herní obrazovka** (prohlížeč se neotevírá), zařízení v místnosti a interaktivní stůl (WI-057 C/D) čekají na otázky §7. Pravé panely `ZonioBuildPanel`/`ZonioHudPanel` jsou zrušené, akce jdou příkazovou konzolí vlevo dole (`WI-056`, [[workshop-console]]); `WI-067` diagnostikuje „Zonio odmítá připojení“ (IP v `.env`, readiness, token). Verdikty: `decisions/USER_DECISIONS.md` § „směr Dílny“. Elektro: [[workshop-elektro]].
- **Otisk zdrojů klienta (`WI-073`, review `agent_pool/shared/reviews/WI-073.md`):** `build-client.ps1` po úspěšném buildu zapíše `<build>/whatif-build-stamp.json` (`tools/whatif-workshop/build-stamp.ps1` `Write-ClientBuildStamp`: SHA-256 přes ordinálně setříděné `relativní/cesta` + SHA-256 obsahu souborů `Assets/Scripts/**/*.cs`, `Assets/Editor/**/*.cs`, `Assets/**/*.asmdef`, `src/WhatIf.Workshop/**/*.cs` bez `obj/`/`bin/`; **ne** `Workshop.unity` (build ho přepisuje) ani `.meta`; plus `gitHead`, `builtUtc`, per-soubor hashe). Obsah, ne čas souboru: checkout/merge mění mtime. `run-lab.ps1` (i `-NoBuild`, `-DryRun`) a `measure-reality1*.ps1` volají `Test-ClientBuildStamp` → `ok` / `stale` / `missing`; neshoda = INVALID RUN (run-lab exit 3, `run-info.json` `buildStamp`, `buildStampChanged`; measure skripty throw) se jmény změněných souborů (max. 5) a příkazem `build-client.ps1`. `-AllowStaleBuild` = `stale-allowed` + varování, jen pro diagnózu, nikdy důkaz acceptance (past v `wi-qa`). `-DryRun` bez postaveného exe vypíše `skipped (client not built)` a projde (kvůli `test-zonio-preflight.ps1` v čerstvém worktree). Test `test-build-stamp.ps1` (15 kontrol, fiktivní strom v `artifacts/tmp`), runner `build-stamp-selftest` v `scripts/test.ps1`. Proč: WI-070 měřil na DLL starší než `WorkshopHud.cs` ([[workshop-client]]). Výpočet ~0,34 s / 174 souborů (měření workera WI-073).
- **Zonio preflight (`WI-067`, review `agent_pool/shared/reviews/WI-067.md`):** `run-lab.ps1 -Upstream zonio` (i `-DryRun`) volá `tools/whatif-workshop/zonio-preflight.ps1`: fáze `env` porovná host z `MQTT_BROKER_URL` v `zonio_app/vanilla_v1.11/.env` (čte jen ten klíč, `.env` nikdy nepřepisuje) s lokálními IPv4 → `env_ip_mismatch` = INVALID RUN s příkazy `sync-bench-ip.js --dry-run` / `--ip <ip>` (přepis dělá uživatel); fáze `post` rozliší `tcp_refused` / `tcp_timeout` / `tcp_unreachable` / `tls_error` / `http_auth` (401/403) / `ready` na `/api/app-mode` (per adresa IPv4 i `::1`), viz `:4175` a `mqttBroker` (TCP na broker z `.env`, `mqtt_unreachable`; app jinak stav brokeru hlásí jen socket.io `mqtt:status`). Výsledek v `preflight.json` run adresáře, exit 0/3. **Past (změřeno 2026-12-01):** Windows vrací `ConnectionRefused` na zavřený loopback port až po ~2,05 s → odmítnutí se na loopbacku určuje z tabulky listenerů (`source: listener-table`), connect timeout `-ConnectTimeoutMs` 5000 (návrh, nezměřeno) je oddělen od HTTP `-TimeoutMs`. Odmítne-li jedna adresa a druhá vyprší, stav je `tcp_refused` (souhrn per adresa v hlášce). Od WI-067 také: `-Upstream mock` sonduje `/ai/v1/health`, `-MockReadOnly` (mock s `MOCK_READONLY=1`, zapsáno v `run-info.json`), `lab-oracle.ps1` dává INVALID RUN pro `upstream=none` jen v `reality1`, `-OracleMutant` přijme `spawn-broken`/`cover-popup`. Testy: `test-zonio-preflight.ps1` — od WI-071 runner `zonio-preflight-selftest` v `scripts/test.ps1` (běží v `check.ps1`, [[rag-knowledge-tools]] § WI-071).
- **Telemetrie bez Unity (`WI-064`):** `tools/whatif-workshop/telemetry-check.ps1` — výsledkový test serveru proti živému fw-lab (weather `bme temp 25.5`, light `button press`, volitelně `-CheckStale`), PASS / FAIL / INVALID RUN v `telemetry-result.json`; popis v [[workshop-units]].
- **Identita spawnu (`WI-084`):** oracle `zonio-spawn-identity.json` s `-Upstream viz` (24 kroků, chat `spawn=`/`rev=`), mutant `create-no-listener` musí dát FAIL a `-Upstream none` INVALID RUN; chyba závislá na časování se ověřuje 3× po sobě. Popis v [[workshop-units]].
- **Nástroje QA (`WI-076`, brief `agent_pool/shared/briefs/WI-076.md`):** `run-lab.ps1 -OracleMutant` bere libovolné jméno (bez `ValidateSet`); vždy nastaví env `WHATIF_ORACLE_MUTANT`, argument `--oracle-mutant` předá jen pro `create-no-listener|cover-build-panel|spawn-broken|cover-popup` (`ApplyMutant` jiná jména hlásí INVALID). `test-zonio-preflight.ps1` volá `run-lab -DryRun -AllowStaleBuild`, selftest tedy nezávisí na `artifacts/wi015/build`; skutečný oracle běh stamp (WI-073) dál vynucuje. `measure-reality1*.ps1` nastaví `$RequireClientBuildStamp` a `env.ps1` zkontroluje stamp před `Use-NotebookSlot` (zamítnutý build nenechá `.git/nightracer-slot.lock`). Nový scénář `oracle/console-dash-offline.json` (`-Upstream none`, `//dash`, banner `UPSTREAM OFFLINE`, Esc); scénář nese `"expectUpstream": "none"` a `lab-oracle.ps1` pak pod `-Upstream none` nechá platit verdikt klienta jen při `posts == 0` (jinak, nebo pod živým upstreamem, INVALID RUN); Reality 1 scénář bez pole zůstává pod `-Upstream none` INVALID RUN (review `agent_pool/shared/reviews/WI-076.md`). `ZonioObserverTests.WaitForStateAsync` má dolní mez čekání 20 s (flaky při souběžném buildu).
- **Kroky oraclu WI-078:** `walk` (chůze s kolizí k bodu), `elevator` (jízda výtahem v dosahu dveří), expect `floor`, `kartTrack`, `posInRect(x0,z0,x1,z1)`, mutant `kart-track-none`; scénář `kart-track-walk.json` běží `-Mode reality2` — [[workshop-kart-track]].
- **Kolo motokárou a `reality1` offline (`WI-082`, review `agent_pool/shared/reviews/WI-082.md`):** krok `kartAutopilot {distance|laps, pauseAtEnd, timeoutS}` zapne autopilota jen pro oracle (přepis vstupu v [[whatif-kart]], ne syntetické klávesy); expecty `kartLaps` (kolo = délka osy ± 5 %), `kartMaxY` / `kartMinY` (výška **relativně k podlaze patra**), dál `kartStuck`, `kartOnScreen`. Scénář `oracle/kart-lap.json` (34 kroků): patro 0 → výtah 5 → F → zatáčka u bariéry → most (`kartMaxY>=8.0`, horní úroveň 9 m − 1 m) → celé kolo; PASS v `-Mode reality1` i `reality2` s `-Upstream none`. Mutanty: `kart-autopilot-off` a `kart-track-flat` (příznak `WorkshopBootstrap.FlattenKartTrack`: y = 0, bez mostů i bariér) oba FAIL na kroku 19 `kartMaxY`; `kart-camera-wide` vrací kolizní sféru kamery 0,35 m. Klient hlásí `zonioPosts` vedle `posts` a `lab-oracle.ps1` u `expectUpstream: none` počítá jen Zonio POSTy — `POST /v0/elevator/request` už `reality1` nezneplatní (`kart-track-walk.json` reality1 PASS, `zonioPosts=0 (local posts=1)`). `console-values.json` s `-Upstream none` zůstává INVALID RUN (potřebuje observer reality1). Starší klient bez `zonioPosts` → počítá se součet.
