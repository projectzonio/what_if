# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-27 (orchestrátor pod supervizorem): Schváleny a mergnuty `WI-027` (`deccaa6` merge), `WI-028` (`f4a393b`->merge) a `WI-029` (`merge`). Aktualizována wiki (`what-if-unity-vehicle-base`, `what-if-project`, `workshop`, `external-tools-zonio`, `workflow-tools`, `lint-wiki` 0 fatal, RAG `38/38`). Předány `WI-030` a `WI-031` do plné kapacity (2 workery, 6/6 j.).**
- **Předaná dávka (čeká na doběhnutí workerů pod supervizorem):**
  - `WI-030` (`Implementation`, 3 j., `sonnet/medium`, `--gpu no`, worktree `D:/workspace/what_if-worktrees/claude-WI-030`): `WhatIf.Workshop.Server` `ZonioReadObserver` + `/v0/zonio/{state,series,runs}` + `WS /v0/events` + statický `/viewer/` + `data/workshop/modules.reality1.v0.json`.
  - `WI-031` (`Implementation`, 3 j., `sonnet/medium`, `--gpu no`, worktree `D:/workspace/what_if-worktrees/claude-WI-031`): `tools/zonio-lab/` wrapper nad `run-grow-led-soak.mjs` (manifest, izolace, A/A běh, negativní kontrola `test-the-test` v `contracts/negative-control-sensor-loss.json`, kompaktní `summary.json`). `D:/workspace/zonio_app` musí zůstat čisté.
- **Navazující fronta v `task_pool.json` (`todo`):** `WI-032` (Unity Dílna Realita 1 uGUI panel + 3D stůl + 5stavový automat, `--gpu yes`, čeká na `WI-030`; `WI-027` je již `done`).
- **Stav ostatních ticketů:** `WI-017` v `review` (čeká na ruční jízdu uživatele v `race_game`, neblokuje); `WI-008` `blocked` (zrušen).
- **Disk C: (PD-007):** nezapisovat a nemazat. `TEMP`/`TMP`/`TMPDIR` vždy jen pro daný proces na `<worktree>/artifacts/tmp/temp`. Tato relace sama na C: vědomě nic nezapsala ani nesmazala (kromě systémových logů samotného harnessu).

## Decisions inbox (user)
- **Z `WI-028` (neblokuje `WI-030`, výchozí nastavení zvoleno s doporučením `http://127.0.0.1:4174` / `http://127.0.0.1:4173`):**
  1. Upstream cesta `ZonioReadObserver`: přímý loopback `:4174`/`:4173` (doporučeno) vs autentizovaný `/api/ai-bridge/v1/*` přes `:3000`.
  2. Výchozí `dashboardUrl` v Dílně: `http://127.0.0.1:4173` (doporučeno pro `fw_twin_cpp`) vs `https://localhost:3000/home.html`.
- **Z `WI-029` (pro plné A/B nad kandidátní binárkou po `WI-031`):**
  - V `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/run-grow-led-soak.mjs:406-407` jsou natvrdo `fw_twin_grow_led_v4.exe` a `fw_twin_weather.exe` (`:36,386` `DEFAULT_TEMP_ROOT`, chybí `--seed`), ačkoliv v `build/` už existují `*_candidate.exe`. Povolit v `zonio_app` doplnění zpětně kompatibilních `--grow-led-exe` (`SOAK_GROW_LED_EXE`), `--weather-exe` (`SOAK_WEATHER_EXE`), `--out-dir` (`SOAK_TEMP_ROOT`) a `--seed`? (Neblokuje `WI-031` — A/A i negativní kontrola přes `--contract` fungují bez úprav `zonio_app`.)
- **Nezodpovězené otázky z 2026-11-25 (neblokují):**
  - `TEMP` v `scripts/_common.ps1` přímo (odpověď ano -> malý ticket `sonnet/low`).
  - Rozsah interaktivity zobrazovače v Realitě 1 (D-043) — doptat se po `WI-030`/`WI-032`.
  - Datová páteř (`zonio:261`), CC0 pro data Dílny (doporučení odložit na F4), katalog `PROVISIONAL`/`CALIBRATED` pro realitu 2, zda `audit/` je jen rejstřík ID.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`. Otázky: vyjede auto z boxů a dá se objet kolo? Drží bariéry? Nejsou zatáčky R = 5 m moc ostré? Běží obraz plynule?

## Pending from the user
- Push do `projectzonio/what_if`: uživatel 2026-11-24 řekl ne, vše zůstává lokálně.

## Next step
1. **Zrevidovat doběhnutou dávku `WI-030` a `WI-031`:**
   - **`WI-030`:** ověřit `branch-scope.py`, `scripts/check.ps1`, `scripts/verify-hygiene.ps1`, testy všech 5 stavů obnovy (`CONTIGUOUS`, `CURSOR_EVICTED`, `NEW_RUN`, `FINISHED_ARCHIVE`, `UPSTREAM_OFFLINE`), 0 zápisů (`GET` only), `modules.v0.json` nenačítá observer, funkční `/viewer/` bez npm. Po approve aktualizovat `wiki/entity/workshop.md` (ze stavu `provisional` na částečně implementované endpointy `/v0/zonio/*` + `sources:`) + `lint-wiki.js` + `build-rag-index.js` + `evaluate_rag.py`.
   - **`WI-031`:** ověřit `branch-scope.py`, `scripts/check.ps1`, `scripts/verify-hygiene.ps1`, `git -C D:/workspace/zonio_app status --short` (0 změn), reálné logy A/A běhu a negativní kontroly (`FAIL`/`INCONCLUSIVE`), `summary.json` pole. Po approve přidat `tools/zonio-lab/` do `wiki/entity/workshop.md` (`sources:`) + `lint-wiki.js` + `build-rag-index.js` + `evaluate_rag.py`.
2. **Po approve `WI-030`:** sepsat brief (s `### Exact write ownership` + `brief-graph-check.py` + `Prepared handoff`), commitnout a uvolnit `WI-032` (Unity Dílna Realita 1 uGUI panel + 3D stůl + 5stavový automat, `--gpu yes`).
3. **Pokud uživatel schválí úpravu `run-grow-led-soak.mjs` v `zonio_app`:** navázat malým ticketem / úpravou pro plné A/B s `fw_twin_grow_led_v4_candidate.exe`.
4. **Po verdiktu jízdy `WI-017`:** OK -> přenést/mergnout `KartTrack.cs` + `WorkshopKart` do `what_if`, `pool.py approve WI-017`, aktualizovat wiki `workshop`; FAIL -> `## Rework 2` v `race_game`/`what_if`.
5. **Po odpovědi uživatele na `TEMP` v `scripts/_common.ps1`:** ano -> malý ticket (`sonnet/low`).
