# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-27 (orchestrátor pod supervizorem): Review + merge + approve `WI-034` (`e9c32d1`), aktualizace wiki/RAG (`workshop.md`, `external-tools-zonio.md`, `evaluate_rag.py` 42/42), založen a předán `WI-035` (`sonnet/medium`, `--gpu no`).**
- **Schváleno a mergnuto:**
  - `WI-034` (`e9c32d1`, `agent_pool/shared/reviews/WI-034.md`): `branch-scope.py` exit `0` (`4` cesty pod `tools/zonio-lab/**` + outbox), lokální commit v `D:/workspace/zonio_app/simulace` `61a133bc5e2d03076dbc9fbb35772c1f1aa4e23b` (větev `codex/smart-home-finetuning-20260722`, `[ahead 1]`, pracovní strom čistý, bez `git push`), `soak-*.test.mjs` `50/50 pass`, `node tools/zonio-lab/test.mjs` `9/9 pass`, `verify-hygiene.ps1` (`1860 files clean`), `check.ps1` (`37/37` v `90 s`). Živý `run-ab` (`ab_wi034_live`, 30 s, `--seed wi034-ab-1`) zaznamenal oba `runId`, odlišné SHA-256 obou párů `.exe` i `seed`; baseline `PARTIAL_PASS` (`15` pozorování), stávající `fw_twin_grow_led_v4_candidate.exe` (`2026-07-21`) vrátil `500: {"status":"error"}` na Gate config (`observations = 0`), runner korektně vyhodnotil `INCONCLUSIVE` a nezměřené metriky nechal `null`.
- **Wiki & RAG:** aktualizováno `wiki/entity/workshop.md`, `wiki/concept/external-tools-zonio.md` (přidán `agent_pool/shared/reviews/WI-034.md` do `sources:`), `wiki/index.md`, `wiki/log.md`, přidán případ `wi-zonio-lab-ab-candidate` do `tools/knowledge/rag-evaluation.v1.json`; `lint-wiki.js` (`0` fatal), `build-rag-index.js` (`4618` chunků, `860` zdrojů), `evaluate_rag.py` (`42/42 pass`), `rag-query.js` vrací `external-tools-zonio.md` (1.) a `workshop.md` (3.).
- **Předaný ticket (čeká na doběhnutí pod supervizorem):**
  - `WI-035` (`Implementation`, `sonnet/medium`, `--gpu no`, worktree `D:/workspace/what_if-worktrees/claude-WI-035`, prompt `agent_pool/shared/prompts/WI-035.md`): doplnění `[Ll]ibrary/`, `[Uu]ser[Ss]ettings/`, `[Tt]emp/`, `[Oo]bj/`, `[Bb]uild/`, `[Bb]uilds/`, `[Ll]ogs/`, `.utmp/` do `engine-unity/WhatIf/.gitignore` (follow-up z `WI-032`).
- **Stav ostatních ticketů:** `WI-017` `review` (čeká na ruční jízdu uživatele v `race_game`, neblokuje); `WI-008` `blocked` (zrušen).
- **Disk C: (PD-007):** nezapisovat a nemazat. `TEMP`/`TMP`/`TMPDIR` vždy jen pro daný proces na `<worktree>/artifacts/tmp/temp`. Tato relace na C: vědomě nic nezapsala ani nesmazala (kromě systémových logů samotného harnessu).

## Decisions inbox (user)
- **Z `WI-034` (neblokuje `WI-035`):** stávající `D:/workspace/zonio_app/simulace/fw_twin_cpp/build/fw_twin_grow_led_v4_candidate.exe` (`2026-07-21`) vrací `500: {"status":"error"}` na Gate config POST; zda chcete v `zonio_app` přebuildit `*_candidate.exe` ze shodného FW schématu pro úspěšný živý A/B běh nad kandidátem.
- **Neuzavřená otázka k Realitě 1 (neblokuje):** zda „Plně interaktivní“ v Unity Realitě 1 znamená jen interaktivní zobrazení (přepínání křivek, časové okno, výběr běhu/událostí — jako `/viewer/` v `WI-033`, v souladu s D-019/D-043), nebo i posílání řídicích zásahů do Zonio simulace (pak je třeba upravit D-019/D-043).
- **Nezodpovězené otázky z 2026-11-25 (neblokují):**
  - `TEMP` v `scripts/_common.ps1` přímo (odpověď ano -> malý ticket `sonnet/medium`).
  - Datová páteř (`zonio:261`), CC0 pro data Dílny (doporučení odložit na F4), katalog `PROVISIONAL`/`CALIBRATED` pro Realitu 2, zda `audit/` je jen rejstřík ID.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`. Otázky: vyjede auto z boxů a dá se objet kolo? Drží bariéry? Nejsou zatáčky R = 5 m moc ostré? Běží obraz plynule?

## Pending from the user
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše zůstává lokálně (včetně lokálního commitu `61a133b` v `zonio_app/simulace`).

## Next step
1. **Zrevidovat doběhnutý `WI-035`:**
   - Ověřit `branch-scope.py`, `git check-ignore -v` pro `engine-unity/WhatIf/{Library,UserSettings,Temp,Logs}`, `scripts/verify-hygiene.ps1`, `scripts/check.ps1`, mergnout a `pool.py approve WI-035`.
   - Doplnit `engine-unity/WhatIf/.gitignore` do `sources:` ve `wiki/entity/what-if-unity-vehicle-base.md` (aby zmizela mezera z `brief-graph-check.py`) + `lint-wiki.js` + `build-rag-index.js` + `evaluate_rag.py`.
2. **Po verdiktu jízdy `WI-017`:** OK -> přenést/mergnout `KartTrack.cs` + `WorkshopKart` do `what_if`, `pool.py approve WI-017`, aktualizovat wiki `workshop`; FAIL -> `## Rework 2` v `race_game`/`what_if`.
3. **Po odpovědi uživatele na přebuildění `*_candidate.exe` v `zonio_app`, rozsah interaktivity Unity Reality 1 (D-019/D-043) a `TEMP` v `scripts/_common.ps1`:** založit navazující tickety.
