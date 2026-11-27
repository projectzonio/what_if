# What If — orchestrator handover

Přepisuje se (ne připisuje) na konci každé relace orchestrátora. Nástroj: `python -X utf8 -I tools/review/trim-handover.py` (limit 12 kB).

## Resume here
**2026-11-27 ~13:07 (orchestrátor pod supervizorem): Zapsáno `D-044` (`DECISION_LOG.md`, `USER_DECISIONS.md`, `wiki/entity/workshop.md`), založeny a předány `WI-036` (`sonnet/medium`, `--gpu no`) a `WI-037` (`opus/high`, `--gpu no`) do plné kapacity 2 workerů (`f4d4f23`).**
- **Zapsáno rozhodnutí `D-044` (`decisions/DECISION_LOG.md:74`, `decisions/USER_DECISIONS.md:290-296`):**
  1. Schválen rebuild `*_candidate.exe` v `zonio_app` ze shodného FW schématu a živý A/B běh (lokálně, bez pushe); stálé pravidlo: logické navazující kroky v ose schváleného směru orchestrátor zakládá a pouští sám.
  2. Rozšíření `D-019`/`D-043` pro Realitu 1: Dílna je obousměrná pro sestavování Zonio jednotek (`sim -> hra` i `hra -> sim`), čtecí část Reality 1 a autorita stavu v Zonio sim zůstávají.
- **Předané tickety (čekají na doběhnutí pod supervizorem, kapacita 2/2):**
  - `WI-036` (`Implementation`, `sonnet/medium`, `--gpu no`, job `20261127T120643256028Z_WI-036`, worktree `D:\workspace\what_if-worktrees\claude-WI-036`, prompt `agent_pool/shared/prompts/WI-036.md`, vlastní `experiments/zonio-lab-ab/**`): rebuild `fw_twin_grow_led_v4_candidate.exe` (`build_grow_led_v4.ps1`) a `fw_twin_weather_candidate.exe` (`build.ps1`, s `TEMP` na D:) v `D:/workspace/zonio_app/simulace/fw_twin_cpp/build/`, živý 30s `run-ab` (`ab_wi036_live`) a zápis výsledků do `experiments/zonio-lab-ab/{RESULTS.md,summary.json}`.
  - `WI-037` (`Research`, `opus/high`, `--gpu no`, job `20261127T120645000280Z_WI-037`, worktree `D:\workspace\what_if-worktrees\claude-WI-037`, prompt `agent_pool/shared/prompts/WI-037.md`, vlastní `architecture/workshop/ZONIO-UNIT-ASSEMBLY-CONTRACT.md`, `decisions/ADR/ADR-017-workshop-bidirectional-units.md`, `decisions/ADR/README.md`): návrh obousměrného zápisového kontraktu přes `zonio_app` API/AI Bridge (pojistky z `agent-capabilities.v1.json`, `idempotencyKey`, bez obchvatu pojistek), ADR-017 a rozpad navazujících implementačních ticketů.
- **Stav ostatních ticketů:** `33` `done`, `1` `review` (`WI-017` — čeká na ruční jízdu uživatele v `race_game`, neblokuje), `1` `blocked` (`WI-008` — zrušen uživatelem), `2` `queued` (`WI-036`, `WI-037`).
- **Disk C: (PD-007):** nezapisovat a nemazat. `TEMP`/`TMP`/`TMPDIR` vždy jen pro daný proces na `<worktree>/artifacts/tmp/temp`. Tato relace na C: vědomě nic nezapsala ani nesmazala (kromě systémových logů samotného harnessu).

## Decisions inbox (user)
- **Nezodpovězené otázky z 2026-11-25 (neblokují `WI-036`/`WI-037`):**
  - `TEMP` v `scripts/_common.ps1` přímo (odpověď ano -> malý ticket `sonnet/medium`).
  - Datová páteř (`zonio:261`), CC0 pro data Dílny (doporučení odložit na F4), katalog `PROVISIONAL`/`CALIBRATED` pro Realitu 2, zda `audit/` je jen rejstřík ID.

## Pending manual tests
- **WI-017 jízda v motokárové hale** (neblokuje žádný ticket): v `D:/workspace/race_game-worktrees/claude-WI-017` spustit `powershell -NoProfile -ExecutionPolicy Bypass -File tools/whatif-workshop/run-manual.ps1 -Kart`. Otázky: vyjede auto z boxů a dá se objet kolo? Drží bariéry? Nejsou zatáčky R = 5 m moc ostré? Běží obraz plynule?

## Pending from the user
- Push do `projectzonio/what_if` i `zonio_app`: nepushovat, vše zůstává lokálně (včetně lokálního commitu `61a133b` v `zonio_app/simulace`).

## Next step
1. **Zrevidovat doběhnuté `WI-036` a `WI-037`:**
   - `WI-036`: ověřit `branch-scope.py`, čistý sledovaný strom `zonio_app` (bez pushe), aktualizované `*_candidate.exe` v `zonio_app/simulace/fw_twin_cpp/build/`, `ab_wi036_live` s `observations > 0` bez HTTP 500, `experiments/zonio-lab-ab/{RESULTS.md,summary.json}`, `tools/zonio-lab/test.mjs`, `verify-hygiene.ps1`, `check.ps1`; mergnout, `pool.py approve`, doplnit wiki `workshop.md` + `external-tools-zonio.md`.
   - `WI-037`: ověřit `branch-scope.py`, spot-check >= 5 citovaných `path:řádky` v `what_if` a `zonio_app`, zachování pojistek z `agent-capabilities.v1.json`, označení nezměřených čísel „návrh, nezměřeno“, `ADR-017`, `verify-hygiene.ps1`, `check.ps1`; mergnout, `pool.py approve`, doplnit wiki (`workshop.md`, `planetary-engine-research.md`, `index.md`, `log.md`, RAG eval).
2. **Po schválení `WI-037`:** podle rozpadu v `ZONIO-UNIT-ASSEMBLY-CONTRACT.md` rovnou založit a předat navazující implementační tickety pro obousměrné sestavování jednotek v Dílně (`D-044`).
3. **Po verdiktu jízdy `WI-017`:** OK -> přenést/mergnout `KartTrack.cs` + `WorkshopKart` do `what_if`, `pool.py approve WI-017`, aktualizovat wiki `workshop`; FAIL -> `## Rework 2` v `race_game`/`what_if`.
