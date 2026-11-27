# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-27 ~14:23 (orchestrátor pod supervizorem): Schváleny a mergnuty `WI-039` (`zonio_app/simulace` lokální commit `c68dee6`: `link.create`/`link.remove`/`fw.close` + `/ai/v1/families`) a `WI-040` (`engine-unity/WhatIf`: `ZonioUnitAssembler`, `ZonioBuildPanel`, `measure-reality1-assembly.ps1`, 1080p P95 `3.296`/`2.755 ms`), aktualizovány wiki + RAG (`48/48 pass`), založeny elektro tickety (`WI-041`, `WI-042` research; `WI-043` `blocked` na validaci uživatele) a předány `WI-041` + `WI-042` (`sonnet/medium`, bez GPU, 2 workery).**
- **Schválen `WI-039` (`agent/claude/WI-039` -> `main`, review `agent_pool/shared/reviews/WI-039.md`):**
  - V `D:/workspace/zonio_app/simulace` (větev `codex/smart-home-finetuning-20260722`, lokální commit `c68dee6`, bez pushe): `fw_twin_cpp/viz/ai-routes.mjs` (`ALLOWED_ACTIONS` + `link.create`, `link.remove`, `fw.close`, `idempotencyKey` v `ai.control`, `GET /ai/v1/families` + `/api/fw-twin/families`), `server.mjs` (`linkCreateForSession`, `linkRemoveForSession`, `closeInstance` se zachováním `sim.assertSandboxPrefix` `403` + `ai.control.rejected`, zachované `/api/families` i WS handlery), `viz/test/ai-link-families-routes.test.mjs` (`9/9` route testů s `ai-home-routes.test.mjs`, `node --check` exit `0`, čistý `git status --short` v `zonio_app` i `zonio_app/simulace`; v celém adresáři `viz/test/*.test.mjs` 2 pre-existující selhání `fw_twin_radar.exe`).
  - Brány `what_if`: `branch-scope.py` exit `0` (`failures=0 unlisted=1`), `verify-hygiene.ps1` exit `0` (`1892 files clean`), `git merge-tree` bez konfliktu.
- **Schválen `WI-040` (`agent/claude/WI-040` -> `main`, review `agent_pool/shared/reviews/WI-040.md`):**
  - `engine-unity/WhatIf/Assets/Scripts/Workshop/`: `ZonioModels.cs` (camelCase DTO zrcadlící `ProtocolModels.cs:257-430`), `WorkshopClient.cs` (ohraničená WS fronta `MaxWsQueueSize = 256` pro `zonio-units-delta`/`zonio-request-status` + `OnWebSocketReconnected`), `ZonioWorkshopClient.cs` (`GET /v0/zonio/units`, `CreateUnit`/`RemoveUnit`/`CreateLink`/`QueryRequestStatus` s `idempotencyKey` a resetem po `NEW_RUN`), `ZonioUnitAssembler.cs` (předalokované materiály, `LegacyRuntime.ttf`, rebuild jen při změně `UnitsVersion`/patra, skryté v Realitě 2), `ZonioBuildPanel.cs` (`READ-ONLY` při `!canAssemble`, skryté v Realitě 2), `WorkshopBootstrap.cs`, `WorkshopWalker.cs`, `WorkshopOptions.cs`, `WorkshopAutomation.cs`.
  - `tools/whatif-workshop/mock-zonio-upstream.mjs` + `measure-reality1.ps1` (`MOCK_READONLY=1`, oprava `dashboardUrlRejected` na ř. 99) + `measure-reality1-assembly.ps1`: `sim -> Unity` + `Unity -> sim` (`initialUnits=1`, `afterCreateUnits=2`, `visualsAfterCreate=2`, `create/link/removeStatus=confirmed`, `writeCount=7`), `NEW_RUN` `run_002` re-sync (`unitsCount=1`), Realita 2 `enabled=False`, read-only `measure-reality1.ps1` `writeCount=0`.
  - 1080p na `Intel(R) UHD Graphics` / `i3-1215U` (`vsync=0`): patro 0 `P95 = 3.296 ms` (baseline `WI-032`: `5.650 ms`), patro 5 `P95 = 2.755 ms` (baseline `WI-032`: `4.697 ms`), `PeakWorkingSet64 = 292.6 MB`. Živý E2E běh Unity -> `WhatIf.Workshop.Server` -> `zonio_app/simulace` zůstává nezměřen; prahová čísla kontraktu (`4 Hz / 250 ms`, `45 s`, `1000`) jsou `návrh, nezměřeno`.
  - Brány: `branch-scope.py` exit `0`, `compile-check.ps1` 4/4 `0 error(s)`, `verify-hygiene.ps1` exit `0` (`1897 files clean`), `check.ps1` `37/37 runners passed in 96 s`.
- **Wiki & RAG:** aktualizovány `wiki/entity/workshop.md`, `wiki/concept/external-tools-zonio.md`, `wiki/index.md`, `wiki/log.md` a `tools/knowledge/rag-evaluation.v1.json` (`lint-wiki.js` 0 fatal, `evaluate_rag.py` `48/48 pass`, `verify-hygiene.ps1` `1947 files clean`); commitnuto v `de9328e` (včetně `research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg`).
- **Předané tickety (čekají na doběhnutí pod supervizorem, max. 2 workery, disjunktní write scope):**
  - `WI-041` (`Research`, `sonnet/medium`, bez GPU, job `20261127T132245565717Z_WI-041`, worktree `D:\workspace\what_if-worktrees\claude-WI-041`, vlastní `research/claude/wi041-elektro-architecture.md`): architektura hratelné a generovatelné elektro vrstvy (komponenty s ID, svorky, kabely/průřezy, trasy a úpravy budov, Realita 1 vs 2).
  - `WI-042` (`Research`, `sonnet/medium`, bez GPU, job `20261127T132247398234Z_WI-042`, worktree `D:\workspace\what_if-worktrees\claude-WI-042`, vlastní `research/claude/wi042-elektro-mtp-hdo.md`): přímé/nepřímé měření s MTP, rozbor `research/user/elektro-neprime-mereni-mtp-vyrobna-100kw.jpg` (FA01 400 A, FU01, MTP1-3, ZS, ELM+BS, OR, HDO K1 -> N 0 % z L1, PV/TUV/AKU), fail-safe / zkratování ZS, validační checklist pro uživatele (bez stahování PDF).
- **Stav ostatních ticketů:** `38` `done`, `1` `review` (`WI-017` — čeká na ruční jízdu uživatele v `race_game`, neblokuje), `2` `blocked` (`WI-008` zrušen uživatelem; `WI-043` elektro implementační brána — čeká na `WI-041`/`WI-042` a ruční validaci uživatele), `2` `queued` (`WI-041`, `WI-042`), `0` `todo`.
- **Disk C: (PD-007):** nezapisovat a nemazat. `TEMP`/`TMP`/`TMPDIR` vždy jen pro daný proces na `<worktree>/artifacts/tmp/temp`. Tato relace na C: nic nezapsala ani nesmazala (kromě systémových logů samotného harnessu).

## Decisions inbox (user)
- **Elektro lane GATE (2026-11-27 ~13:30, přes dohled):** research a plán smí běžet (`WI-041`, `WI-042`). Implementační tickety elektro (`WI-043` a další z rozpadu) zakládat jako `blocked` a uvolnit až po ruční validaci uživatele (elektrikář z povolání).
- **ADR-017 bod 3 (`Proposed`):** po schválení `WI-038`, `WI-039` i `WI-040` lze uživateli navrhnout přijetí `ADR-017` bodu 3 (`Accepted`, s poznámkou že živý E2E běh proti `zonio_app` `viz/server.mjs` a prahy kontraktu jsou zatím nezměřené).
- **Nezodpovězené otázky z 2026-11-25 (neblokují `WI-041`/`WI-042`):** `TEMP` v `scripts/_common.ps1`, datová páteř (`zonio:261`), CC0 pro data Dílny (odložit na F4), katalog `PROVISIONAL`/`CALIBRATED` pro Realitu 2, zda `audit/` je jen rejstřík ID.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`.
- **Elektro validace (po dokončení `WI-041` + `WI-042`):** ruční kontrola návrhu architektury a zapojení MTP/HDO/OR uživatelem před odblokováním `WI-043`.

## Pending from the user
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše zůstává lokálně (včetně lokálních commitů `61a133b`, `fdfb99a`, `c68dee6` v `zonio_app/simulace`).

## Next step
1. **Zrevidovat doběhnuté `WI-041` a `WI-042`:**
   - U obou research ticketů ověřit `branch-scope.py`, `verify-hygiene.ps1`, >= 5 citovaných `path:řádky` / primárních V zdrojů (žádné stažené PDF, žádné `research/worker-0N`, všechna nezměřená čísla označena `návrh, nezměřeno` / `k potvrzení uživatelem`).
   - Mergnout (`--no-ff`), `pool.py approve`, aktualizovat `wiki/entity/workshop.md` (nebo založit `wiki/entity/workshop-elektro.md` + `sources:` + wikilinky), `wiki/index.md`, `wiki/log.md`, `rag-evaluation.v1.json`.
2. **Po schválení `WI-041` a `WI-042`:**
   - Přenést validační checklist a otevřené elektro otázky z `WI-041`/`WI-042` do `## Pending manual tests` / `## Decisions inbox` k ruční validaci uživatele (`WI-043` zůstává `blocked` až do potvrzení uživatele).
   - Současně lze podle potřeby založit/uvolnit ne-elektro navazující ticket (např. živý E2E kouřový test Unity Dílna -> `WhatIf.Workshop.Server` -> `zonio_app/simulace` `viz/server.mjs` po `WI-039`+`WI-040`, nebo `TEMP` v `scripts/_common.ps1`), aby pipeline nestála, pokud bude uživatel validovat elektro.
3. **Po verdiktu jízdy `WI-017`:** OK -> přenést/mergnout `KartTrack.cs` + `WorkshopKart` do `what_if`, `pool.py approve WI-017`, aktualizovat wiki `workshop`; FAIL -> `## Rework 2`.
