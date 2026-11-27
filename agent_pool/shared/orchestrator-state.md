# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-27 (orchestrátor pod supervizorem): Review + merge + approve `WI-032` (Rework 1) a `WI-033`, aktualizace wiki/RAG (`wiki/entity/workshop.md`, `evaluate_rag.py` 41/41), předán `WI-034` (`sonnet/medium`, `--gpu no`).**
- **Schváleno a mergnuto:**
  - `WI-032` (`7e8db2a`, `agent_pool/shared/reviews/WI-032.md`): `branch-scope.py` exit `0`, `compile-check.ps1 -ScriptAssemblies artifacts/wi032/ScriptAssemblies` exit `0` (`0` chyb), `verify-hygiene.ps1` (`1858 files clean`), `check.ps1` (`37/37` v `89 s`), HTTPS-only `dashboardUrl` (`https://localhost:3000/home.html` + `--zonio-dashboard-url`, odmítnutí `http://127.0.0.1:4173` v `artifacts/wi032/recovery/reality1-test.json`), kill/restart (`run_002`, `gapCount=1`, `writeCount=0`) a 1080p na i3-1215U (`frametime.json`: patro 0 P95 `5.650 ms`, latence P50 `3.319`/P95 `81.097 ms`, patro 5 P95 `4.697 ms`, latence P50 `4.913`/P95 `144.245 ms`, `PeakWorkingSet64` `311.08 MB`, `0` neomezeně rostoucích per-frame alokací).
  - `WI-033` (`a36aa81`, `agent_pool/shared/reviews/WI-033.md`): `branch-scope.py` exit `0`, `verify-hygiene.ps1` (`1846 files clean`), `check.ps1` (`37/37` v `88 s`, `WhatIf.Workshop.Server.Tests` v `9,1 s`). Konfigurovatelný upstream (`--zonio-upstream-url`, `--zonio-upstream-prefix`, `--zonio-upstream-token-env` bez logování hodnoty), HTTPS-only `dashboardUrl` (`ArgumentException` pro `http://`, blokování v `/viewer/`), interaktivní read-only `/viewer/` (přepínače křivek, časové okno + posuvník, výběr běhu z `/v0/zonio/runs`, detail bodu/`gap`, 0 `POST`/CDN). Neověřeno živě proti `:3000` Node proxy (ověřeno proti `MockZonioUpstreamServer`).
- **Wiki & RAG:** aktualizováno `wiki/entity/workshop.md` (nové zdroje `WI-032`/`WI-033` + `reviews/WI-032.md` a `WI-033.md`), `wiki/index.md`, `wiki/log.md`, přidán případ `wi-zonio-unity-reality1-https` do `tools/knowledge/rag-evaluation.v1.json`; `lint-wiki.js` (`0` fatal), `build-rag-index.js` (`4613` chunků, `859` zdrojů), `evaluate_rag.py` (`41/41 pass`), `rag-query.js` vrací `wiki/entity/workshop.md` na 1. místě.
- **Předaný ticket (čeká na doběhnutí pod supervizorem):**
  - `WI-034` (`Implementation`, `sonnet/medium`, `--gpu no`, worktree `D:/workspace/what_if-worktrees/claude-WI-034`, prompt `agent_pool/shared/prompts/WI-034.md`): zpětně kompatibilní `--grow-led-exe`/`--weather-exe`/`--out-dir`/`--seed` + env v `D:/workspace/zonio_app/simulace/fw_twin_cpp/viz/run-grow-led-soak.mjs` (lokální commit v `zonio_app` bez pushe) + `tools/zonio-lab` (`run-ab`) živé 30s A/B proti `*_candidate.exe`. `D:/workspace/zonio_app` před startem ověřen jako čistý (`git status --short` prázdný).
- **Stav ostatních ticketů:** `WI-017` `review` (čeká na ruční jízdu uživatele v `race_game`, neblokuje); `WI-008` `blocked` (zrušen).
- **Follow-ups (`agent_pool/shared/follow-ups.md`):** `engine-unity/WhatIf/Library/` a `UserSettings/` v `.gitignore`.
- **Disk C: (PD-007):** nezapisovat a nemazat. `TEMP`/`TMP`/`TMPDIR` vždy jen pro daný proces na `<worktree>/artifacts/tmp/temp`. Tato relace na C: vědomě nic nezapsala ani nesmazala (kromě systémových logů samotného harnessu).

## Decisions inbox (user)
- **Neuzavřená otázka k Realitě 1 (neblokuje `WI-034`):** zda „Plně interaktivní“ v Unity Realitě 1 znamená jen interaktivní zobrazení (přepínání křivek, časové okno, výběr běhu/událostí — jako `/viewer/` v `WI-033`, v souladu s D-019/D-043), nebo i posílání řídicích zásahů do Zonio simulace (pak je třeba upravit D-019/D-043).
- **Nezodpovězené otázky z 2026-11-25 (neblokují):**
  - `TEMP` v `scripts/_common.ps1` přímo (odpověď ano -> malý ticket `sonnet/low`).
  - Datová páteř (`zonio:261`), CC0 pro data Dílny (doporučení odložit na F4), katalog `PROVISIONAL`/`CALIBRATED` pro Realitu 2, zda `audit/` je jen rejstřík ID.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`. Otázky: vyjede auto z boxů a dá se objet kolo? Drží bariéry? Nejsou zatáčky R = 5 m moc ostré? Běží obraz plynule?

## Pending from the user
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše zůstává lokálně.

## Next step
1. **Zrevidovat doběhnutý `WI-034`:**
   - Zkontrolovat lokální commit v `D:/workspace/zonio_app` (bez pushe, zpětná kompatibilita `run-grow-led-soak.mjs`, jen povolené soubory),
   - Ověřit `branch-scope.py`, `node tools/zonio-lab/test.mjs`, `scripts/verify-hygiene.ps1`, `scripts/check.ps1`, živé A/B `summary.json` (odlišné SHA-256 baseline vs `*_candidate.exe`, `runId`, delty), mergnout a `pool.py approve WI-034`.
   - Aktualizovat `wiki/entity/workshop.md` a `wiki/concept/external-tools-zonio.md` + `lint-wiki.js` + `build-rag-index.js` + `evaluate_rag.py`.
2. **Zvážit založení malého ticketu na `.gitignore`** pro `engine-unity/WhatIf/Library/` a `UserSettings/` (pokud `WI-034` projde a nebude blokovat nic jiného).
3. **Po verdiktu jízdy `WI-017`:** OK -> přenést/mergnout `KartTrack.cs` + `WorkshopKart` do `what_if`, `pool.py approve WI-017`, aktualizovat wiki `workshop`; FAIL -> `## Rework 2` v `race_game`/`what_if`.
4. **Po odpovědi uživatele na rozsah interaktivity Unity Reality 1 (D-019/D-043) a `TEMP` v `scripts/_common.ps1`:** založit navazující tickety.
